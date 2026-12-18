using System;
using System.Collections.Generic;
using ONI_Together.Networking;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace Shared.OxySync
{
    public class NetworkTransform : NetworkBehaviour
    {
        [SyncVar(Epsilon = 0.01f, Hook = nameof(OnNetPositionChanged), SendMode = (int)(PacketSendMode.Unreliable | PacketSendMode.Immediate))]
        protected Vector3 _netPosition;

        [SyncVar(Epsilon = 0.01f, SendMode = (int) PacketSendMode.Unreliable)]
        protected Quaternion _netRotation;

        [SyncVar(Epsilon = 0.01f, SendMode = (int) PacketSendMode.Unreliable)]
        protected Vector3 _netScale;

        public bool syncPosition = true;
        public bool syncRotation = false;
        public bool syncScale = false;

        public bool interpolatePosition = true;
        public bool interpolateRotation = true;
        public bool interpolateScale = true;

        public enum CoordinateSpace { Local, World }
        public enum UpdateMethod { Update, FixedUpdate, LateUpdate }

        public Transform target;

        public CoordinateSpace coordinateSpace = CoordinateSpace.World;
        public UpdateMethod updateMethod = UpdateMethod.Update;

        public float snapThreshold = 4.0f;
        public float lerpSpeed = 20f;

        public bool useSnapshotInterpolation;

        // Moves of half a cell or more between two snapshots happen at once instead of gliding: the game moves a
        // duplicant up a step or onto a ladder in whole cells while its animation shows the way.
        public bool holdCellJumps;
        public double bufferTimeMultiplier = 2.5;

        private struct SnapshotEntry
        {
            public long timestamp;
            public Vector3 position;
            public Quaternion rotation;
            public Vector3 scale;
        }

        private List<SnapshotEntry> _snapshots;
        private Vector3 _interpolatedPosition;
        private Quaternion _interpolatedRotation;
        private Vector3 _interpolatedScale;
        private bool _hasClockOffset;
        private double _clockOffsetMs;
        private double _jitterEstimateMs;
        private long _lastHostTimestamp;

        // When the last position snapshot was actually accepted into the buffer.
        // Staleness/resync requests must be based on this, not on "a packet arrived".
        protected float _lastAcceptedSnapshotTime;

        private const long REANCHOR_TOLERANCE_MS = 250L;
        private const float SNAPSHOT_STALE_SECONDS = 0.25f;

        public int NetPositionHash { get; private set; }
        public int NetRotationHash { get; private set; }
        public int NetScaleHash { get; private set; }

        protected float _lastRequestTime;
        protected const float REQUEST_COOLDOWN = 0.5f;
        private const float POSITION_EPSILON_SQR = 1e-8f;

        public override void OnSpawn()
        {
            base.OnSpawn();
            if (target == null) target = transform;
            _netPosition = target.position;
            _netRotation = target.rotation;
            _netScale = target.localScale;
            SyncInterval = 0.05f;
            _snapshots = new List<SnapshotEntry>(16);
            NetPositionHash = nameof(_netPosition).GetHashCode();
            NetRotationHash = nameof(_netRotation).GetHashCode();
            NetScaleHash = nameof(_netScale).GetHashCode();
            _lastAcceptedSnapshotTime = Time.unscaledTime;
        }

        public override void ApplySyncVar(int fieldHash, object value, long timestamp)
        {
            base.ApplySyncVar(fieldHash, value, timestamp);

            if (!useSnapshotInterpolation || timestamp == 0) return;

            if (fieldHash == NetPositionHash || fieldHash == NetRotationHash || fieldHash == NetScaleHash)
            {
                if (AddSnapshot(timestamp))
                    _lastAcceptedSnapshotTime = Time.unscaledTime;
            }
        }

        private static readonly double StopwatchTicksToMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        private static long GetLocalTimeMs() => (long)(System.Diagnostics.Stopwatch.GetTimestamp() * StopwatchTicksToMs);

        public static double NowMs => GetLocalTimeMs();

        // The moment of the host's timeline the client shows right now
        protected long PlaybackTimeMs => GetLocalTimeMs() - CurrentBufferMs;

        // A host timestamp on that timeline, so other changes play at the same moment as the position. Unknown: at once.
        protected long ToLocalTimeline(long hostTimestamp) => _hasClockOffset && hostTimestamp > 0 ? hostTimestamp + (long)_clockOffsetMs : long.MinValue;

        // Minimum 150ms buffer + adaptive jitter margin (up to 280ms) prevents buffer underruns
        // at 30 Hz (0.033s) when Steam P2P relay jitter spikes.
        private long CurrentBufferMs => Math.Max(150L, (long)(SyncInterval * bufferTimeMultiplier * 1000)) + (long)_jitterEstimateMs;

        // When something the host stamped at hostTimestamp shows here, in step with this transform's position. Now if not known yet.
        public double LocalPlayTimeMs(long hostTimestamp) => _hasClockOffset && hostTimestamp > 0 ? hostTimestamp + _clockOffsetMs + CurrentBufferMs : GetLocalTimeMs();

        // The same for objects without a transform of their own, like doors, taken from the last duplicant that moved
        private static bool _hasSharedClock;
        private static double _sharedOffsetMs, _sharedBufferMs;

        public static double SharedPlayTimeMs(long hostTimestamp) => _hasSharedClock && hostTimestamp > 0 ? hostTimestamp + _sharedOffsetMs + _sharedBufferMs : GetLocalTimeMs();

        /// <summary>
        /// Called on a client after <see cref="_netPosition"/> has been written for a received
        /// packet, before the value is appended to the interpolation buffer.
        /// </summary>
        protected virtual void OnNetPositionChanged(Vector3 previousPosition, Vector3 newPosition)
        {
        }

        protected void ResetSnapshots(Vector3 position, Quaternion rotation, Vector3 scale)
        {
            _snapshots?.Clear();
            _interpolatedPosition = position;
            _interpolatedRotation = rotation;
            _interpolatedScale = scale;
            _lastHostTimestamp = 0;

            // Playback uses the local Stopwatch while snapshots are stamped with the
            // host's wall clock. A resync / re-anchor has to rebuild that mapping.
            _hasClockOffset = false;
            _clockOffsetMs = 0.0;
            _jitterEstimateMs = 0.0;
        }

        private bool AddSnapshot(long hostTimestamp)
        {
            // hostTimestamp is DateTimeOffset.UtcNow on the host - a wall clock, not a
            // monotonic clock. A backwards step must re-anchor on this packet; returning
            // here would reject every later packet until the host clock caught up again.
            if (hostTimestamp < _lastHostTimestamp)
            {
                if (_lastHostTimestamp - hostTimestamp < REANCHOR_TOLERANCE_MS)
                    return false; // ordinary clock jitter: skip only this packet

                ResetSnapshots(_netPosition, _netRotation, _netScale);
            }

            long localNow = GetLocalTimeMs();
            double measuredOffset = localNow - hostTimestamp;
            if (!_hasClockOffset || Math.Abs(measuredOffset - _clockOffsetMs) > 1000.0)
            {
                _clockOffsetMs = measuredOffset;
                _jitterEstimateMs = 0.0;
                _hasClockOffset = true;
            }
            else
            {
                // Minimum-envelope clock tracking: fast drop when a packet arrives with lower RTT,
                // very slow upward drift so Steam P2P latency spikes never shift the playback clock.
                double delta = measuredOffset - _clockOffsetMs;
                if (delta < 0.0)
                {
                    _clockOffsetMs += delta * 0.25;
                }
                else
                {
                    _clockOffsetMs += delta * 0.002;
                    // Track positive arrival jitter to adaptively expand the interpolation buffer.
                    _jitterEstimateMs = Math.Min(130.0, _jitterEstimateMs + (delta - _jitterEstimateMs) * 0.15);
                }
                _jitterEstimateMs *= 0.995;
            }

            long adjustedTimestamp = hostTimestamp + (long)_clockOffsetMs;
            _hasSharedClock = true;
            _sharedOffsetMs = _clockOffsetMs;
            _sharedBufferMs = CurrentBufferMs;

            if (_snapshots.Count > 0)
            {
                long prevTs = _snapshots[_snapshots.Count - 1].timestamp;
                if (hostTimestamp == _lastHostTimestamp)
                {
                    _snapshots[_snapshots.Count - 1] = new SnapshotEntry
                    {
                        timestamp = prevTs,
                        position = _netPosition,
                        rotation = _netRotation,
                        scale = _netScale,
                    };
                    return true;
                }
                if (adjustedTimestamp <= prevTs)
                    adjustedTimestamp = prevTs + 1;
            }

            _lastHostTimestamp = hostTimestamp;

            // The host only sends while something moves. After a pause the old position held until just before this one;
            // without it the pause is spread over the next move, like a duplicant drifting up a step while it climbs it.
            if (_snapshots.Count > 0)
            {
                var held = _snapshots[_snapshots.Count - 1];
                long stepMs = Math.Max(1L, (long)(SyncInterval * 1000));
                long until = holdCellJumps && (_netPosition - held.position).sqrMagnitude >= 0.25f ? adjustedTimestamp - 1
                    : adjustedTimestamp - held.timestamp > stepMs * 2 ? adjustedTimestamp - stepMs
                    : long.MinValue;
                if (until > held.timestamp)
                {
                    held.timestamp = until;
                    _snapshots.Add(held);
                }
            }

            _snapshots.Add(new SnapshotEntry
            {
                timestamp = adjustedTimestamp,
                position = _netPosition,
                rotation = _netRotation,
                scale = _netScale,
            });

            while (_snapshots.Count > 16)
                _snapshots.RemoveAt(0);

            return true;
        }

        private void Update()
        {
            if (updateMethod == UpdateMethod.Update)
                Poll();
        }

        private void FixedUpdate()
        {
            if (updateMethod == UpdateMethod.FixedUpdate)
                Poll();
        }

        private void LateUpdate()
        {
            if (updateMethod == UpdateMethod.LateUpdate)
                Poll();
        }

        private void Poll()
        {
            if (NetId == 0 || !inSession) return;

            if (isServer)
                ServerUpdate();
            else
                ClientUpdate();
        }

        [Server]
        protected virtual void ServerUpdate()
        {
            if (syncPosition)
            {
                _netPosition = coordinateSpace == CoordinateSpace.Local
                    ? target.localPosition
                    : target.position;
            }
            if (syncRotation)
            {
                _netRotation = coordinateSpace == CoordinateSpace.Local
                    ? target.localRotation
                    : target.rotation;
            }
            if (syncScale)
            {
                _netScale = coordinateSpace == CoordinateSpace.Local
                    ? target.localScale
                    : target.lossyScale;
            }
        }

        [Client]
        protected virtual void ClientUpdate()
        {
            if (useSnapshotInterpolation)
            {
                UpdateInterpolation();
            }

            if (syncPosition)
            {
                if (useSnapshotInterpolation)
                    RecoverStaleSnapshotBuffer();

                Vector3 desired = useSnapshotInterpolation ? _interpolatedPosition : _netPosition;
                Vector3 currentPos = coordinateSpace == CoordinateSpace.Local
                    ? target.localPosition
                    : target.position;

                float dist = Vector3.Distance(currentPos, desired);

                if (dist > snapThreshold)
                {
                    ApplyTargetPosition(desired);
                }
                else if (interpolatePosition && !useSnapshotInterpolation)
                {
                    // Frame-rate independent exponential smoothing eliminates micro-stutter
                    // when unreliable position snapshots arrive with jitter or a dropped packet.
                    float alpha = 1f - Mathf.Exp(-lerpSpeed * Time.unscaledDeltaTime);
                    ApplyTargetPosition(Vector3.Lerp(currentPos, desired, alpha));
                }
                else
                {
                    ApplyTargetPosition(desired);
                }
            }

            if (syncRotation)
            {
                Quaternion desired = useSnapshotInterpolation ? _interpolatedRotation : _netRotation;
                if (interpolateRotation && !useSnapshotInterpolation)
                {
                    Quaternion currentRot = coordinateSpace == CoordinateSpace.Local
                        ? target.localRotation
                        : target.rotation;
                    Quaternion slerped = Quaternion.Slerp(currentRot, desired, Mathf.Clamp01(lerpSpeed * Time.unscaledDeltaTime));
                    if (coordinateSpace == CoordinateSpace.Local)
                        target.localRotation = slerped;
                    else
                        target.rotation = slerped;
                }
                else if (coordinateSpace == CoordinateSpace.Local)
                {
                    target.localRotation = desired;
                }
                else
                {
                    target.rotation = desired;
                }
            }

            if (syncScale)
            {
                Vector3 desired = useSnapshotInterpolation ? _interpolatedScale : _netScale;
                if (interpolateScale && !useSnapshotInterpolation)
                {
                    Vector3 currentScale = coordinateSpace == CoordinateSpace.Local
                        ? target.localScale
                        : target.lossyScale;
                    Vector3 lerped = Vector3.Lerp(currentScale, desired, Mathf.Clamp01(lerpSpeed * Time.unscaledDeltaTime));
                    if (coordinateSpace == CoordinateSpace.Local)
                        target.localScale = lerped;
                }
                else if (coordinateSpace == CoordinateSpace.Local)
                {
                    target.localScale = desired;
                }
            }

            TryRequestPosition();
        }

        /// <summary>
        /// Moves the target through ONI's transform extensions so CellChangeMonitor is notified.
        /// A plain <c>Transform.position</c> assignment leaves KCollider2D partition entries
        /// (used by SelectTool) and other cell-dependent systems at the stale cell, making
        /// client-side duplicants unselectable where they are actually drawn.
        /// </summary>
        private void ApplyTargetPosition(Vector3 position)
        {
            Vector3 current = coordinateSpace == CoordinateSpace.Local
                ? target.localPosition
                : target.position;

            if ((current - position).sqrMagnitude <= POSITION_EPSILON_SQR)
                return;

            if (coordinateSpace == CoordinateSpace.Local)
                target.SetLocalPosition(position);
            else
                target.SetPosition(position);
        }

        [Client]
        private void UpdateInterpolation()
        {
            long now = GetLocalTimeMs();
            PruneSnapshots(now);

            if (_snapshots.Count == 0)
            {
                _interpolatedPosition = _netPosition;
                _interpolatedRotation = _netRotation;
                _interpolatedScale = _netScale;
                return;
            }

            long playbackTime = now - CurrentBufferMs;

            int index = -1;
            for (int i = 0; i < _snapshots.Count - 1; i++)
            {
                if (_snapshots[i].timestamp <= playbackTime && _snapshots[i + 1].timestamp > playbackTime)
                {
                    index = i;
                    break;
                }
            }

            if (index == -1)
            {
                if (playbackTime < _snapshots[0].timestamp)
                {
                    _interpolatedPosition = _snapshots[0].position;
                    _interpolatedRotation = _snapshots[0].rotation;
                    _interpolatedScale = _snapshots[0].scale;
                }
                else
                {
                    var last = _snapshots[_snapshots.Count - 1];
                    _interpolatedPosition = last.position;
                    _interpolatedRotation = last.rotation;
                    _interpolatedScale = last.scale;

                    // Short bounded velocity extrapolation (up to 100ms) bridges a late or dropped
                    // unreliable packet without stopping dead and lurching forward on the next one.
                    if (!holdCellJumps && _snapshots.Count >= 2)
                    {
                        var prev = _snapshots[_snapshots.Count - 2];
                        long dtMs = last.timestamp - prev.timestamp;
                        long extraMs = playbackTime - last.timestamp;
                        if (dtMs > 5 && dtMs <= 250 && extraMs > 0 && extraMs <= 100)
                        {
                            float ratio = (float)extraMs / dtMs;
                            Vector3 delta = last.position - prev.position;
                            if (delta.sqrMagnitude < 4f)
                                _interpolatedPosition = last.position + delta * ratio;
                        }
                    }
                }
            }
            else
            {
                var from = _snapshots[index];
                var to = _snapshots[index + 1];
                double span = to.timestamp - from.timestamp;
                double t = span > 0.0 ? (double)(playbackTime - from.timestamp) / span : 1.0;
                t = Math.Clamp(t, 0.0, 1.0);
                float ft = (float)t;

                _interpolatedPosition = Vector3.Lerp(from.position, to.position, ft);
                _interpolatedRotation = Quaternion.Slerp(from.rotation, to.rotation, ft);
                _interpolatedScale = Vector3.Lerp(from.scale, to.scale, ft);
            }
        }

        /// <summary>
        /// Safety net for a poisoned snapshot buffer: the host keeps sending positions,
        /// but AddSnapshot may have rejected them (for example after a wall-clock step).
        /// _netPosition is still updated for every received packet, so fall back to it
        /// instead of playing back a frozen snapshot forever.
        /// </summary>
        private void RecoverStaleSnapshotBuffer()
        {
            if (_snapshots == null || _snapshots.Count == 0)
                return;

            var last = _snapshots[_snapshots.Count - 1];
            if (GetLocalTimeMs() - last.timestamp <= (long)(SNAPSHOT_STALE_SECONDS * 1000f))
                return;

            // No newer authoritative value either: the stream is genuinely quiet
            // (idle dupe or packet loss). Keep interpolating what we already have.
            if ((_netPosition - last.position).sqrMagnitude <= POSITION_EPSILON_SQR)
                return;

            ResetSnapshots(_netPosition, _netRotation, _netScale);
            _lastAcceptedSnapshotTime = Time.unscaledTime;
        }

        private void PruneSnapshots(long now)
        {
            long cutoff = now - Math.Max(500L, (long)(SyncInterval * bufferTimeMultiplier * 4 * 1000));

            while (_snapshots.Count > 1 && _snapshots[0].timestamp < cutoff)
                _snapshots.RemoveAt(0);
        }

        [Client]
        private void TryRequestPosition()
        {
            if (!ShouldRequestPosition()) return;

            if (Time.unscaledTime - _lastRequestTime < REQUEST_COOLDOWN)
                return;

            _lastRequestTime = Time.unscaledTime;
            CallCommand(nameof(CmdRequestPositionSync), LocalUserIdQuery?.Invoke() ?? 0);
        }

        protected virtual bool ShouldRequestPosition()
        {
            return false;
        }

        [Command]
        protected void CmdRequestPositionSync(ulong requesterId)
        {
            OnServerPositionRequest(requesterId);
        }

        protected virtual void OnServerPositionRequest(ulong requesterId)
        {
            CallTargetRpc(requesterId, nameof(TargetReceivePosition),
                target.position, target.rotation, target.localScale);
        }

        [TargetRpc]
        protected void TargetReceivePosition(Vector3 position, Quaternion rotation, Vector3 scale)
        {
            _netPosition = position;
            _netRotation = rotation;
            _netScale = scale;
            OnPositionReceived(position, rotation, scale);
        }

        protected virtual void OnPositionReceived(Vector3 position, Quaternion rotation, Vector3 scale)
        {
            if (syncPosition)
            {
                ApplyTargetPosition(position);
            }
            if (syncRotation)
            {
                if (coordinateSpace == CoordinateSpace.Local)
                    target.localRotation = rotation;
                else
                    target.rotation = rotation;
            }
            if (syncScale)
            {
                if (coordinateSpace == CoordinateSpace.Local)
                    target.localScale = scale;
            }
            _lastRequestTime = Time.unscaledTime;
        }
    }
}