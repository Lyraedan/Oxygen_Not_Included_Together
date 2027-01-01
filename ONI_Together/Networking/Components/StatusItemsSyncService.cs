using System.Collections.Generic;
using ONI_Together.Misc;
using ONI_Together.Networking.OxySync;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.World;
using Shared.Profiling;
using Shared.Services;
using UnityEngine;

namespace ONI_Together.Networking.Components
{
    /// <summary>
    /// Central host->client replication for status items. Replaces the old per-KSelectable
    /// StatusItemsSyncer component; only groups that currently have status items are tracked.
    /// </summary>
    internal sealed class StatusItemsSyncService : MonoBehaviour
    {
        private const float SYNC_INTERVAL = 0.5f;

        private static StatusItemsSyncService Instance;

        private sealed class TrackedGroup
        {
            public StatusItemGroup Group;
            public GameObject GameObject;
            public NetworkIdentity Identity;
            public int NetId;
            public int InterestGroup;
            public bool ForceSend;
            public bool Removed;
            public readonly List<StatusItemEntry> SentEntries = new();
        }

        private readonly TickService<TrackedGroup> _tickService =
            new TickService<TrackedGroup>(SYNC_INTERVAL, OnGroupTick);
        private readonly Dictionary<StatusItemGroup, TrackedGroup> _tracked = new();
        private readonly Dictionary<int, HashSet<TrackedGroup>> _byInterestGroup = new();
        private readonly List<NetworkIdentity> _identityBuffer = new();
        private readonly List<StatusItemEntry> _scratch = new();
        private sealed class PartialClientSnapshot
        {
            public int PartCount;
            public List<StatusItemEntry>[] Parts;
            public int Received;
            public float LastUpdateTime;
        }

        private readonly Dictionary<int, List<StatusItemEntry>> _pendingClient = new();
        private readonly Dictionary<int, PartialClientSnapshot> _clientPartial = new();
        private readonly List<int> _pendingDone = new();
        private bool _wasHost;

        public static void NotifyStatusGroupChanged(StatusItemGroup group)
        {
            if (Instance == null || group == null)
                return;
            if (!MultiplayerSession.IsHost)
                return;
            Instance.TrackIfNeeded(group);
        }

        public static void QueuePendingClient(int netId, List<StatusItemEntry> entries)
        {
            Instance?.QueuePendingClientInternal(netId, entries);
        }

        public static void ReceiveClientPacket(int netId, List<StatusItemEntry> entries, ushort partIndex, ushort partCount)
        {
            Instance?.ReceiveClientPacketInternal(netId, entries, partIndex, partCount);
        }

        internal static void ClearForTests()
        {
            Instance?.ClearTracking();
            Instance?._pendingClient.Clear();
        }

        internal int TrackedGroupCount => _tracked.Count;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            InterestGroupManager.OnPlayerSubscribed += OnPlayerSubscribed;
        }

        private void OnDestroy()
        {
            InterestGroupManager.OnPlayerSubscribed -= OnPlayerSubscribed;
            if (Instance != this)
                return;
            Instance = null;
            ClearTracking();
            _pendingClient.Clear();
            _clientPartial.Clear();
            _pendingDone.Clear();
        }

        private void Update()
        {
            if (MultiplayerSession.IsHost)
            {
                if (!_wasHost)
                {
                    _wasHost = true;
                    BootstrapFromWorld();
                }

                if (MultiplayerSession.InActiveSession)
                {
                    using var _ = Profiler.Scope();
                    _tickService.Tick(Time.unscaledDeltaTime);
                }
                else
                {
                    _tickService.ResetTimer();
                }
                return;
            }

            _wasHost = false;
            if (_tracked.Count > 0)
                ClearTracking();

            if (MultiplayerSession.InActiveSession)
                FlushClientPending();
            else
            {
                _pendingClient.Clear();
                _clientPartial.Clear();
            }
        }

        private void BootstrapFromWorld()
        {
            ClearTracking();
            NetworkIdentityRegistry.CollectAll(_identityBuffer);
            for (int i = 0; i < _identityBuffer.Count; i++)
            {
                var identity = _identityBuffer[i];
                if (identity == null || identity.gameObject == null)
                    continue;
                if (!identity.TryGetComponent<KSelectable>(out var selectable) || selectable == null)
                    continue;
                var group = selectable.GetStatusItemGroup();
                if (group != null && group.Count > 0)
                    TrackIfNeeded(group);
            }
            _identityBuffer.Clear();
        }

        private void ClearTracking()
        {
            _tickService.Clear();
            foreach (var kvp in _tracked)
                kvp.Value.Removed = true;
            _tracked.Clear();
            _byInterestGroup.Clear();
            _scratch.Clear();
        }

        private void TrackIfNeeded(StatusItemGroup group)
        {
            if (group == null || _tracked.ContainsKey(group))
                return;
            var go = group.gameObject;
            if (go == null)
                return;
            if (!go.TryGetComponent<NetworkIdentity>(out var identity) || identity == null)
                return;
            if (!go.TryGetComponent<KSelectable>(out var selectable) || selectable == null)
                return;

            var tracked = new TrackedGroup
            {
                Group = group,
                GameObject = go,
                Identity = identity,
                NetId = identity.NetId,
                InterestGroup = ComputeInterestGroup(go),
            };
            _tracked[group] = tracked;
            AddToInterestGroupIndex(tracked);
            _tickService.Register(tracked);
        }

        private static int ComputeInterestGroup(GameObject go)
        {
            if (go == null)
                return -1;
            int worldId = go.GetMyWorldId();
            if (worldId < 0)
                return -1;
            return WorldChunkHelper.GetGroupId(worldId, Grid.PosToCell(go.transform.position));
        }

        private void AddToInterestGroupIndex(TrackedGroup tracked)
        {
            if (!_byInterestGroup.TryGetValue(tracked.InterestGroup, out var set))
            {
                set = new HashSet<TrackedGroup>();
                _byInterestGroup[tracked.InterestGroup] = set;
            }
            set.Add(tracked);
        }

        private void RemoveFromInterestGroupIndex(TrackedGroup tracked)
        {
            if (_byInterestGroup.TryGetValue(tracked.InterestGroup, out var set))
            {
                set.Remove(tracked);
                if (set.Count == 0)
                    _byInterestGroup.Remove(tracked.InterestGroup);
            }
        }

        private void RemoveTracked(TrackedGroup tracked)
        {
            if (tracked == null || tracked.Removed)
                return;
            tracked.Removed = true;
            _tickService.Unregister(tracked);
            if (tracked.Group != null && _tracked.TryGetValue(tracked.Group, out var current) && ReferenceEquals(current, tracked))
                _tracked.Remove(tracked.Group);
            RemoveFromInterestGroupIndex(tracked);
        }

        private static void OnGroupTick(TrackedGroup tracked)
        {
            Instance?.ProcessTrackedGroup(tracked);
        }

        private void ProcessTrackedGroup(TrackedGroup tracked)
        {
            if (tracked == null || tracked.Removed)
                return;
            if (tracked.Group == null || tracked.GameObject == null)
            {
                RemoveTracked(tracked);
                return;
            }

            if (tracked.Identity == null)
                tracked.Identity = tracked.GameObject.GetComponent<NetworkIdentity>();
            if (tracked.Identity == null)
            {
                RemoveTracked(tracked);
                return;
            }

            int netId = tracked.Identity.NetId;
            if (netId == 0)
            {
                // NetworkIdentity hasn't assigned its NetId yet; keep it registered and retry next tick.
                return;
            }
            tracked.NetId = netId;

            int newGroup = ComputeInterestGroup(tracked.GameObject);
            if (newGroup != tracked.InterestGroup)
            {
                RemoveFromInterestGroupIndex(tracked);
                tracked.InterestGroup = newGroup;
                AddToInterestGroupIndex(tracked);
                tracked.ForceSend = true;
            }

            StatusItemSyncUtility.CollectEntries(tracked.Group, _scratch);
            bool changed = tracked.ForceSend || !StatusItemSyncUtility.EntriesEqual(_scratch, tracked.SentEntries);
            if (changed)
            {
                if (tracked.InterestGroup == -1 || InterestGroupManager.HasPlayersInGroup(tracked.InterestGroup))
                {
                    var packets = StatusItemsPacket.BuildPackets(tracked.NetId, _scratch);
                    for (int i = 0; i < packets.Count; i++)
                        PacketSender.SendToGroup(tracked.InterestGroup, packets[i], PacketSendMode.ReliableImmediate);
                }
                StatusItemSyncUtility.CopyEntries(_scratch, tracked.SentEntries);
                tracked.ForceSend = false;
            }

            if (tracked.Group.Count == 0)
                RemoveTracked(tracked);
        }

        private void OnPlayerSubscribed(ulong playerId, int groupId)
        {
            if (!MultiplayerSession.IsHost)
                return;
            if (playerId == MultiplayerSession.HostUserID)
                return;
            if (!MultiplayerSession.ConnectedPlayers.TryGetValue(playerId, out var player) || player.Connection == null)
                return;
            if (!_byInterestGroup.TryGetValue(groupId, out var groups))
                return;

            foreach (var tracked in groups)
            {
                if (tracked == null || tracked.Removed || tracked.Group == null || tracked.GameObject == null)
                    continue;
                if (tracked.Identity == null)
                    tracked.Identity = tracked.GameObject.GetComponent<NetworkIdentity>();
                if (tracked.Identity == null || tracked.Identity.NetId == 0)
                    continue;

                StatusItemSyncUtility.CollectEntries(tracked.Group, _scratch);
                if (_scratch.Count == 0)
                    continue;

                // Do not mark these as globally sent: existing subscribers may still have
                // an older snapshot, and the next tick needs to broadcast any difference.
                var packets = StatusItemsPacket.BuildPackets(tracked.Identity.NetId, _scratch);
                for (int i = 0; i < packets.Count; i++)
                    PacketSender.SendToPlayer(playerId, packets[i], PacketSendMode.Reliable);
            }
        }

        private void ReceiveClientPacketInternal(int netId, List<StatusItemEntry> entries, ushort partIndex, ushort partCount)
        {
            if (partCount <= 1)
            {
                ApplyOrQueueClient(netId, entries);
                return;
            }
            if (partCount > StatusItemsPacket.MaxEntries || partIndex >= partCount)
                return;

            if (!_clientPartial.TryGetValue(netId, out var partial) || partial.PartCount != partCount)
            {
                partial = new PartialClientSnapshot
                {
                    PartCount = partCount,
                    Parts = new List<StatusItemEntry>[partCount],
                    Received = 0,
                    LastUpdateTime = Time.unscaledTime,
                };
                _clientPartial[netId] = partial;
            }

            partial.LastUpdateTime = Time.unscaledTime;
            if (partial.Parts[partIndex] == null)
            {
                partial.Parts[partIndex] = entries != null
                    ? new List<StatusItemEntry>(entries)
                    : new List<StatusItemEntry>();
                partial.Received++;
            }

            if (partial.Received < partCount)
                return;

            var combined = new List<StatusItemEntry>();
            for (int i = 0; i < partial.Parts.Length; i++)
            {
                if (partial.Parts[i] != null)
                    combined.AddRange(partial.Parts[i]);
            }
            _clientPartial.Remove(netId);
            ApplyOrQueueClient(netId, combined);
        }

        private void ApplyOrQueueClient(int netId, List<StatusItemEntry> entries)
        {
            if (NetworkIdentityRegistry.Exists(netId))
            {
                if (NetworkIdentityRegistry.TryGetComponent<KSelectable>(netId, out var selectable) && selectable != null)
                    StatusItemSyncUtility.Apply(selectable, entries);
                return;
            }
            QueuePendingClientInternal(netId, entries);
        }

        private void QueuePendingClientInternal(int netId, List<StatusItemEntry> entries)
        {
            _pendingClient[netId] = entries != null
                ? new List<StatusItemEntry>(entries)
                : new List<StatusItemEntry>();
        }

        private void FlushClientPending()
        {
            if (_clientPartial.Count > 0)
            {
                _pendingDone.Clear();
                foreach (var kvp in _clientPartial)
                {
                    if (Time.unscaledTime - kvp.Value.LastUpdateTime > 5f)
                        _pendingDone.Add(kvp.Key);
                }
                for (int i = 0; i < _pendingDone.Count; i++)
                    _clientPartial.Remove(_pendingDone[i]);
                _pendingDone.Clear();
            }

            if (_pendingClient.Count == 0)
                return;

            using var _ = Profiler.Scope();
            foreach (var kvp in _pendingClient)
            {
                if (!NetworkIdentityRegistry.Exists(kvp.Key))
                    continue;
                if (NetworkIdentityRegistry.TryGetComponent<KSelectable>(kvp.Key, out var selectable) && selectable != null)
                    StatusItemSyncUtility.Apply(selectable, kvp.Value);
                _pendingDone.Add(kvp.Key);
            }
            for (int i = 0; i < _pendingDone.Count; i++)
                _pendingClient.Remove(_pendingDone[i]);
            _pendingDone.Clear();
        }
    }
}
