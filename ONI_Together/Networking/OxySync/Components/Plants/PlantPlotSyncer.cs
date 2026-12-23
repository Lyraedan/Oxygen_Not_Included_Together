using System;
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
    [FixedInterestGroup]
    public class PlantPlotSyncer : NetworkBehaviour
    {
        private const float PollInterval = 0.2f;
        private const float HeartbeatInterval = 2f;

        private static readonly int OrderBlobHash = nameof(_orderBlob).GetHashCode();

        public static bool IsApplyingRemoteState;

        private PlantablePlot _plot;

        [SyncVar(Hook = nameof(OnOrderBlobChanged), SendMode = (int)PacketSendMode.ReliableImmediate)]
        private byte[] _orderBlob = Array.Empty<byte>();

        private byte[] _lastPublishedBlob = Array.Empty<byte>();
        private float _pollTimer;
        private float _heartbeatTimer;

        public override void OnSpawn()
        {
            using var _ = Profiler.Scope();
            base.OnSpawn();
            _plot = GetComponent<PlantablePlot>();
            InterestGroup = -1;
            SyncInterval = 0.1f;

            if (isServer)
                RefreshPublishedState(force: true);
            else if (isClient && inSession)
                CallCommand(nameof(CmdRequestOrderState));
        }

        private void Update()
        {
            using var _ = Profiler.Scope();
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
                MarkSyncVarAsDirty(OrderBlobHash);
            }
        }

        public void NotifyHostOrderChanged()
        {
            using var _ = Profiler.Scope();
            if (!MultiplayerSession.IsHostInSession)
                return;
            RefreshPublishedState(force: true);
        }

        private void RefreshPublishedState(bool force = false)
        {
            if (_plot == null)
                _plot = GetComponent<PlantablePlot>();
            if (_plot == null)
                return;

            var order = new PlantOrderData
            {
                EntityTag = _plot.requestedEntityTag.IsValid ? _plot.requestedEntityTag.Name : string.Empty,
                AdditionalFilterTag = _plot.requestedEntityAdditionalFilterTag.IsValid
                    ? _plot.requestedEntityAdditionalFilterTag.Name
                    : string.Empty,
            };
            byte[] next = PlantOrderCodec.Instance.Encode(order);
            if (!force && Utils.ByteArraysEqual(next, _lastPublishedBlob))
                return;

            _lastPublishedBlob = next;
            _orderBlob = next;
            if (force)
                MarkSyncVarAsDirty(OrderBlobHash);
        }

        private void OnOrderBlobChanged(byte[] oldValue, byte[] newValue)
        {
            using var _ = Profiler.Scope();
            if (isServer || !MultiplayerSession.InActiveSession)
                return;
            _plot ??= GetComponent<PlantablePlot>();
            if (!PlantOrderCodec.Instance.TryDecode(newValue, out var order))
            {
                DebugConsole.LogWarning("[PlantPlotSyncer] Ignoring malformed receptacle order blob");
                return;
            }

            Tag entityTag = string.IsNullOrEmpty(order.EntityTag) ? Tag.Invalid : new Tag(order.EntityTag);
            Tag filterTag = string.IsNullOrEmpty(order.AdditionalFilterTag) ? Tag.Invalid : new Tag(order.AdditionalFilterTag);
            ApplyOrder(entityTag, filterTag);
        }

        private void ApplyOrder(Tag entityTag, Tag filterTag)
        {
            _plot ??= GetComponent<PlantablePlot>();
            if (_plot == null)
                return;

            bool previousApplying = IsApplyingRemoteState;
            IsApplyingRemoteState = true;
            try
            {
                if (!entityTag.IsValid || entityTag == GameTags.Empty)
                {
                    _plot.requestedEntityTag = Tag.Invalid;
                    _plot.requestedEntityAdditionalFilterTag = Tag.Invalid;
                    _plot.SetPreview(Tag.Invalid);
                }
                else
                {
                    _plot.requestedEntityTag = entityTag;
                    _plot.requestedEntityAdditionalFilterTag = filterTag;
                    _plot.SetPreview(entityTag, solid: true);
                }
            }
            finally
            {
                IsApplyingRemoteState = previousApplying;
            }
        }

        public void RequestOrder(Tag entityTag, Tag additionalFilterTag)
        {
            using var _ = Profiler.Scope();
            if (!inSession || !isClient)
                return;

            bool previousApplying = IsApplyingRemoteState;
            IsApplyingRemoteState = true;
            try
            {
                if (!entityTag.IsValid || entityTag == GameTags.Empty)
                {
                    _plot.requestedEntityTag = Tag.Invalid;
                    _plot.requestedEntityAdditionalFilterTag = Tag.Invalid;
                    _plot.SetPreview(Tag.Invalid);
                }
                else
                {
                    _plot.SetPreview(entityTag);
                    if (_plot.ValidPlant)
                    {
                        _plot.requestedEntityTag = entityTag;
                        _plot.requestedEntityAdditionalFilterTag = additionalFilterTag;
                        _plot.SetPreview(entityTag, solid: true);
                    }
                    else
                    {
                        _plot.requestedEntityTag = Tag.Invalid;
                        _plot.requestedEntityAdditionalFilterTag = Tag.Invalid;
                        _plot.SetPreview(Tag.Invalid);
                    }
                }
            }
            finally
            {
                IsApplyingRemoteState = previousApplying;
            }

            CallCommand(nameof(CmdCreateOrder),
                entityTag.IsValid ? entityTag.Name ?? string.Empty : string.Empty,
                additionalFilterTag.IsValid ? additionalFilterTag.Name ?? string.Empty : string.Empty);
        }

        public void RequestCancel()
        {
            using var _ = Profiler.Scope();
            if (!inSession || !isClient)
                return;

            bool previousApplying = IsApplyingRemoteState;
            IsApplyingRemoteState = true;
            try
            {
                _plot.CancelActiveRequest();
            }
            finally
            {
                IsApplyingRemoteState = previousApplying;
            }

            CallCommand(nameof(CmdCancelOrder));
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private void CmdRequestOrderState()
        {
            using var _ = Profiler.Scope();
            if (!isServer || _plot == null)
                return;
            RefreshPublishedState(force: true);
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private void CmdCreateOrder(string entityName, string additionalFilterName)
        {
            using var _ = Profiler.Scope();
            if (!isServer || _plot == null)
                return;

            Tag entityTag = string.IsNullOrEmpty(entityName) ? Tag.Invalid : new Tag(entityName);
            Tag filterTag = string.IsNullOrEmpty(additionalFilterName) ? Tag.Invalid : new Tag(additionalFilterName);
            if (!entityTag.IsValid || entityTag == GameTags.Empty)
            {
                _plot.CancelActiveRequest();
            }
            else
            {
                _plot.CreateOrder(entityTag, filterTag);
            }
            RefreshPublishedState(force: true);
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private void CmdCancelOrder()
        {
            using var _ = Profiler.Scope();
            if (!isServer || _plot == null)
                return;

            _plot.CancelActiveRequest();
            RefreshPublishedState(force: true);
        }
    }
}
