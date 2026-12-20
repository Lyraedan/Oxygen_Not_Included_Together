using System.IO;
using System.Text;
using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
    [SkipSaveFileSerialization]
    [FixedInterestGroup]
    public class WorkerToolEffectSyncer : NetworkBehaviour
    {
        private const byte BlobVersion = 1;
        private const float HeartbeatInterval = 1f;
        private const float TargetEpsilonSqr = 0.0001f;

        private static readonly int EffectBlobHash = nameof(_effectBlob).GetHashCode();

        internal static bool IsApplyingSyncedEffect { get; private set; }

        // SyncVars stay on the priority lane so beam state and aim are not queued
        // behind the ordered world stream.
        [SyncVar(Hook = nameof(OnEffectChanged), SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
        private byte[] _effectBlob = new byte[] { BlobVersion, 0 };

        [MyCmpGet]
        private AnimEventHandler _animEventHandler;

        private KBatchedAnimEventToggler _laserToggler;
        private float _heartbeatTimer;

        private bool _active;
        private int _contextHash;
        private Vector3 _target;

        private bool _hasAppliedState;
        private bool _appliedActive;
        private int _appliedContextHash;
        private Vector3 _appliedTarget;

        private bool _pendingApply;
        private bool _pendingActive;
        private int _pendingContextHash;
        private Vector3 _pendingTarget;

        public bool IsActive => _active;

        public override void OnSpawn()
        {
            using var _ = Profiler.Scope();

            base.OnSpawn();
            InterestGroup = -1;
            SyncInterval = 0.05f;
        }

        private void Update()
        {
            using var _ = Profiler.Scope();

            if (!isServer)
            {
                if (inSession && _pendingApply)
                    TryApplyPending();
                return;
            }

            if (!inSession)
                return;

            _heartbeatTimer += Time.unscaledDeltaTime;
            if (_heartbeatTimer >= HeartbeatInterval)
            {
                _heartbeatTimer = 0f;
                // Re-send the current state so late joins and missed initial updates recover.
                MarkSyncVarAsDirty(EffectBlobHash);
            }
        }

        public void PublishActive(HashedString context, Vector3 target)
        {
            using var _ = Profiler.Scope();

            if (!CanPublish() || !context.IsValid)
                return;

            int contextHash = context.HashValue;
            if (_active && _contextHash == contextHash && TargetsClose(_target, target))
                return;

            _active = true;
            _contextHash = contextHash;
            _target = target;
            _effectBlob = EncodeState(true, contextHash, target);
        }

        public void PublishTarget(Vector3 target)
        {
            using var _ = Profiler.Scope();

            if (!CanPublish() || !_active || TargetsClose(_target, target))
                return;

            _target = target;
            _effectBlob = EncodeState(true, _contextHash, target);
        }

        public void PublishInactive()
        {
            using var _ = Profiler.Scope();

            if (!CanPublish() || !_active)
                return;

            _active = false;
            _contextHash = 0;
            _target = default;
            _effectBlob = EncodeState(false, 0, default);
        }

        private bool CanPublish()
        {
            // Keep the host's local state current even before a session starts, so joining
            // clients receive an already-active beam from the initial sync/heartbeat.
            return isServer;
        }

        private void OnEffectChanged(byte[] oldValue, byte[] newValue)
        {
            using var _ = Profiler.Scope();

            if (isServer)
                return;

            if (!TryDecodeState(newValue, out bool active, out int contextHash, out Vector3 target))
                return;

            _pendingApply = true;
            _pendingActive = active;
            _pendingContextHash = contextHash;
            _pendingTarget = target;
            TryApplyPending();
        }

        private void TryApplyPending()
        {
            using var _ = Profiler.Scope();

            if (TryApplyState(_pendingActive, _pendingContextHash, _pendingTarget))
                _pendingApply = false;
        }

        private bool TryApplyState(bool active, int contextHash, Vector3 target)
        {
            using var _ = Profiler.Scope();

            if (!TryGetLaserToggler(out var toggler))
                return false;

            if (!active)
            {
                if (!_hasAppliedState || _appliedActive)
                {
                    ApplyToggle(toggler, false);
                    _hasAppliedState = true;
                }

                _appliedActive = false;
                _appliedContextHash = 0;
                _appliedTarget = default;
                return true;
            }

            if (_animEventHandler == null)
            {
                TryGetComponent(out _animEventHandler);
                if (_animEventHandler == null)
                    return false;
            }

            bool sameState = _hasAppliedState
                && _appliedActive
                && _appliedContextHash == contextHash
                && TargetsClose(_appliedTarget, target);
            if (sameState)
                return true;

            _animEventHandler.SetContext(new HashedString(contextHash));
            _animEventHandler.SetTargetPos(target);
            _animEventHandler.UpdateWorkTarget(target);

            if (!_hasAppliedState || !_appliedActive || _appliedContextHash != contextHash)
                ApplyToggle(toggler, true);

            _hasAppliedState = true;
            _appliedActive = true;
            _appliedContextHash = contextHash;
            _appliedTarget = target;
            return true;
        }

        private bool TryGetLaserToggler(out KBatchedAnimEventToggler toggler)
        {
            if (_laserToggler != null)
            {
                toggler = _laserToggler;
                return true;
            }

            var togglers = GetComponentsInChildren<KBatchedAnimEventToggler>(includeInactive: true);
            for (int i = 0; i < togglers.Length; i++)
            {
                var candidate = togglers[i];
                if (candidate == null)
                    continue;
                if (candidate.enableEvent != nameof(GameHashes.LaserOn)
                    || candidate.disableEvent != nameof(GameHashes.LaserOff))
                    continue;

                _laserToggler = candidate;
                toggler = candidate;
                return true;
            }

            toggler = null;
            return false;
        }

        private static void ApplyToggle(KBatchedAnimEventToggler toggler, bool enable)
        {
            IsApplyingSyncedEffect = true;
            try
            {
                if (enable)
                    toggler.Enable(null);
                else
                    toggler.Disable(null);
            }
            finally
            {
                IsApplyingSyncedEffect = false;
            }
        }

        private static bool TargetsClose(Vector3 a, Vector3 b)
        {
            return (a - b).sqrMagnitude <= TargetEpsilonSqr;
        }

        internal static byte[] EncodeState(bool active, int contextHash, Vector3 target)
        {
            using var _ = Profiler.Scope();

            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

            writer.Write(BlobVersion);
            writer.Write(active);
            if (active)
            {
                writer.Write(contextHash);
                writer.Write(target);
            }

            return stream.ToArray();
        }

        internal static bool TryDecodeState(byte[] blob, out bool active, out int contextHash, out Vector3 target)
        {
            using var _ = Profiler.Scope();

            active = false;
            contextHash = 0;
            target = default;

            if (blob == null || blob.Length < 2)
                return false;

            try
            {
                using var stream = new MemoryStream(blob, writable: false);
                using var reader = new BinaryReader(stream, Encoding.UTF8, true);

                if (reader.ReadByte() != BlobVersion)
                    return false;

                active = reader.ReadBoolean();
                if (!active)
                    return true;

                contextHash = reader.ReadInt32();
                target = reader.ReadVector3();
                return true;
            }
            catch (EndOfStreamException)
            {
                active = false;
                contextHash = 0;
                target = default;
                return false;
            }
        }
    }
}
