using System;
using Klei.AI;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Codecs.Plants;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
    [SkipSaveFileSerialization]
    public class PlantSyncer : NetworkBehaviour
    {
        private const float PollInterval = 0.5f;
        private const float HeartbeatInterval = 2f;

        private static readonly int StateBlobHash = nameof(_stateBlob).GetHashCode();

        public static bool IsApplyingState;

        private Growing _growing;
        private AmountInstance _maturity;
        private AmountInstance _oldAge;
        private WiltCondition _wilt;
        private HarvestDesignatable _harvest;
        private Harvestable _harvestable;
        private Uprootable _uprootable;
        private KBatchedAnimController _kbac;

        [SyncVar(Hook = nameof(OnStateBlobChanged), SendMode = (int)PacketSendMode.ReliableImmediate)]
        private byte[] _stateBlob = Array.Empty<byte>();

        private byte[] _lastPublishedBlob = Array.Empty<byte>();
        private float _pollTimer;
        private float _heartbeatTimer;
        private bool _clientSimulationFrozen;
        private PlantStateData _pendingState;
        private bool _hasPendingState;
        private bool _pendingForce;

        public override void OnSpawn()
        {
            using var _ = Profiler.Scope();
            base.OnSpawn();
            SyncInterval = 0.1f;
            ResolveComponents();

            if (isServer)
            {
                RefreshPublishedState();
            }
            else if (inSession)
                FreezeClientSimulation();
        }

        private void ResolveComponents()
        {
            _growing ??= GetComponent<Growing>();
            _wilt ??= GetComponent<WiltCondition>();
            _harvest ??= GetComponent<HarvestDesignatable>();
            _harvestable ??= GetComponent<Harvestable>();
            _uprootable ??= GetComponent<Uprootable>();
            _kbac ??= GetComponent<KBatchedAnimController>();
            if (_growing != null)
            {
                _maturity ??= _growing.maturity;
                _oldAge ??= _growing.oldAge;
            }
        }

        private void Update()
        {
            using var _ = Profiler.Scope();
            ResolveComponents();

            if (isClient)
            {
                if (inSession)
                {
                    if (_hasPendingState)
                    {
                        _hasPendingState = false;
                        bool pendingForce = _pendingForce;
                        _pendingForce = false;
                        ApplyStateResolved(_pendingState, pendingForce);
                    }
                    FreezeClientSimulation();
                }
                return;
            }

            if (!isServer || !inSession)
                return;

            float dt = Time.unscaledDeltaTime;
            _pollTimer += dt;
            if (_pollTimer >= PollInterval)
            {
                _pollTimer = 0f;
                RefreshPublishedState();
            }

            _heartbeatTimer += dt;
            if (_heartbeatTimer >= HeartbeatInterval)
            {
                _heartbeatTimer = 0f;
                MarkSyncVarAsDirty(StateBlobHash);
            }
        }

        public void NotifyStateChanged()
        {
            using var _ = Profiler.Scope();
            if (!MultiplayerSession.IsHostInSession)
                return;
            ResolveComponents();
            RefreshPublishedState(force: true);
        }

        private void RefreshPublishedState(bool force = false)
        {
            if (_growing == null)
                return;

            PlantStateData state = CaptureState(_growing);
            byte[] next = PlantStateCodec.Instance.Encode(state);
            if (!force && Utils.ByteArraysEqual(next, _lastPublishedBlob))
                return;

            _lastPublishedBlob = next;
            _stateBlob = next;
            if (force)
                MarkSyncVarAsDirty(StateBlobHash);
        }

        internal static PlantStateData CaptureState(Growing growing)
        {
            if (growing == null)
                return default;

            var wilt = growing.GetComponent<WiltCondition>();
            var harvest = growing.GetComponent<HarvestDesignatable>();
            var harvestable = growing.GetComponent<Harvestable>();
            var uprootable = growing.GetComponent<Uprootable>();
            bool canBeHarvested = harvestable != null
                ? harvestable.CanBeHarvested
                : harvest != null && harvest.CanBeHarvested();
            return new PlantStateData
            {
                Maturity = growing.PercentGrown(),
                OldAge = growing.PercentOldAge(),
                IsWilting = wilt != null && wilt.IsWilting(),
                HarvestWhenReady = harvest != null && harvest.HarvestWhenReady,
                MarkedForHarvest = harvest != null && harvest.MarkedForHarvest,
                CanBeHarvested = canBeHarvested,
                IsMarkedForUproot = uprootable != null && uprootable.IsMarkedForUproot
            };
        }

        private void OnStateBlobChanged(byte[] oldValue, byte[] newValue)
        {
            using var _ = Profiler.Scope();
            if (isServer || !MultiplayerSession.InActiveSession)
                return;
            if (!PlantStateCodec.Instance.TryDecode(newValue, out var state))
            {
                DebugConsole.LogWarning("[PlantSyncer] Ignoring malformed plant state blob");
                return;
            }
            ApplyState(state, force: false);
        }

        internal void ApplyState(PlantStateData state, bool force)
        {
            using var _ = Profiler.Scope();
            ResolveComponents();
            if (_growing == null)
                return;

            if (!_growing.isSpawned
                || (_harvest != null && !_harvest.isSpawned)
                || (_harvestable != null && !_harvestable.isSpawned)
                || (_uprootable != null && !_uprootable.isSpawned)
                || (_wilt != null && !_wilt.isSpawned))
            {
                _pendingState = state;
                _pendingForce = _pendingForce || force;
                _hasPendingState = true;
                return;
            }

            ApplyStateResolved(state, force);
        }

        private void ApplyStateResolved(PlantStateData state, bool force)
        {
            using var _ = Profiler.Scope();
            ResolveComponents();
            if (_growing == null)
                return;

            bool previousApplying = IsApplyingState;
            bool changed = force;
            IsApplyingState = true;
            try
            {
                if (_maturity != null)
                {
                    float max = _maturity.GetMax();
                    float target = max > 0f ? Mathf.Clamp01(state.Maturity) * max : 0f;
                    if (force || Mathf.Abs(_maturity.value - target) > 0.0001f)
                    {
                        _maturity.SetValue(target);
                        changed = true;
                    }
                }

                if (_oldAge != null)
                {
                    float max = _oldAge.GetMax();
                    float target = max > 0f ? Mathf.Clamp01(state.OldAge) * max : 0f;
                    if (force || Mathf.Abs(_oldAge.value - target) > 0.0001f)
                    {
                        _oldAge.SetValue(target);
                        changed = true;
                    }
                }

                if (_wilt != null)
                {
                    bool wilting = _wilt.IsWilting();
                    if (state.IsWilting && !wilting)
                    {
                        _wilt.DoWilt();
                        changed = true;
                    }
                    else if (!state.IsWilting && wilting)
                    {
                        _wilt.DoRecover();
                        changed = true;
                    }
                }

                if (_harvestable != null && _harvestable.CanBeHarvested != state.CanBeHarvested)
                {
                    _harvestable.SetCanBeHarvested(state.CanBeHarvested);
                    changed = true;
                }

                if (_uprootable != null && _uprootable.IsMarkedForUproot != state.IsMarkedForUproot)
                {
                    if (state.IsMarkedForUproot)
                    {
                        _uprootable.MarkForUproot();
                    }
                    else
                    {
                        _uprootable.ForceCancelUproot();
                    }
                    changed = true;
                }

                if (_harvest != null)
                {
                    if (_harvest.HarvestWhenReady != state.HarvestWhenReady)
                    {
                        _harvest.SetHarvestWhenReady(state.HarvestWhenReady);
                        changed = true;
                    }

                    if (_harvest.MarkedForHarvest != state.MarkedForHarvest)
                    {
                        if (state.MarkedForHarvest)
                        {
                            _harvest.MarkForHarvest();
                            if (!_harvest.MarkedForHarvest)
                                _harvest.MarkedForHarvest = true;
                        }
                        else
                        {
                            _harvest.MarkedForHarvest = false;
                        }
                        changed = true;
                    }
                }
            }
            finally
            {
                IsApplyingState = previousApplying;
            }

            if (changed && _kbac != null)
            {
                _kbac.SetVisiblity(true);
                _kbac.forceRebuild = true;
            }
        }

        private void FreezeClientSimulation()
        {
            if (_clientSimulationFrozen || isServer)
                return;

            ResolveComponents();
            if (_maturity != null)
                _maturity.Deactivate();
            if (_oldAge != null)
                _oldAge.Deactivate();

            _clientSimulationFrozen = true;
        }

        public void RequestSetHarvestWhenReady(bool state)
        {
            using var _ = Profiler.Scope();
            if (!inSession || !isClient)
                return;
            CallCommand(nameof(CmdSetHarvestWhenReady), state);
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private void CmdSetHarvestWhenReady(bool state)
        {
            using var _ = Profiler.Scope();
            if (!isServer)
                return;
            ResolveComponents();
            if (_harvest == null)
                return;

            _harvest.SetHarvestWhenReady(state);
            RefreshPublishedState(force: true);
        }

        public void RequestMarkForUproot()
        {
            using var _ = Profiler.Scope();
            if (!inSession || !isClient)
                return;
            CallCommand(nameof(CmdMarkForUproot));
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private void CmdMarkForUproot()
        {
            using var _ = Profiler.Scope();
            if (!isServer)
                return;
            if (TryGetComponent<Uprootable>(out var uprootable) && uprootable != null)
                uprootable.MarkForUproot();
            RefreshPublishedState(force: true);
        }

        public void RequestCancelUproot()
        {
            using var _ = Profiler.Scope();
            if (!inSession || !isClient)
                return;
            CallCommand(nameof(CmdCancelUproot));
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private void CmdCancelUproot()
        {
            using var _ = Profiler.Scope();
            if (!isServer)
                return;
            if (TryGetComponent<Uprootable>(out var uprootable) && uprootable != null)
                uprootable.ForceCancelUproot();
            RefreshPublishedState(force: true);
        }
    }
}
