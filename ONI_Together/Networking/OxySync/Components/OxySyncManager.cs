using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Packets;
using Shared.Helpers;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
    public class OxySyncManager : MonoBehaviour
    {
        public static OxySyncManager? Instance { get; private set; }

        private readonly List<ISyncBehaviour> _behaviours = new();
        private readonly Dictionary<(int Group, PacketSendMode Mode), List<(int Hash, Variant Value)>> _changedByGroup = new();
        private readonly HashSet<Type> _explicitGroupTypes = new();
        private readonly Dictionary<int, HashSet<ISyncBehaviour>> _behavioursByGroup = new();

        private readonly Dictionary<(int, int), ISyncBehaviour> _behaviourLookup = new();
        private readonly Dictionary<(int NetId, int TypeHash), int> _typeOrdinals = new();
        private readonly Dictionary<(int NetId, int BehaviourId), SyncRevisionTracker> _hostRevisions = new();
        private readonly Dictionary<(int NetId, int BehaviourId), SyncRevisionTracker> _clientRevisions = new();
        private readonly SyncDeliveryTracker _delivery = new SyncDeliveryTracker();
        private readonly SyncOutbox _outbox = new SyncOutbox();
        private readonly List<SyncOutbox.Entry> _drained = new List<SyncOutbox.Entry>();
        private readonly List<ulong> _outboxPlayers = new List<ulong>();
        private readonly Dictionary<(int NetId, int BehaviourId, int SendMode), List<(int Hash, Variant Value)>> _outboxBatches =
            new Dictionary<(int, int, int), List<(int Hash, Variant Value)>>();
        private readonly List<(int NetId, int BehaviourId, int SendMode)> _outboxBatchKeys =
            new List<(int, int, int)>();
        private readonly Dictionary<(int NetId, int BehaviourId, int FieldHash), uint> _pendingAcks = new();
        private readonly List<SyncDeliveryTracker.PendingRepair> _repairs = new List<SyncDeliveryTracker.PendingRepair>();
        private readonly List<(int NetId, int BehaviourId, int FieldHash)> _ackKeys = new List<(int, int, int)>();
        private readonly HashSet<ulong> _activePlayers = new HashSet<ulong>();
        private const float AckIntervalSeconds = 0.5f;
        private const float RepairBaseTimeoutSeconds = 1.5f;
        private const float RepairMaxTimeoutSeconds = 12f;
        private const float RepairIntervalSeconds = 0.25f;
        private const float PruneIntervalSeconds = 5f;
        private const int MaxRepairsPerTick = 64;
        private const int MaxRepairsPerPlayerPerTick = 8;
        private const int MaxAcksPerPacket = 256;
        private const float OutboxUpdatesPerSecond = 256f;
        private const float OutboxMaxBurst = 128f;
        private const int MaxOutboxDrainPerFrame = 64;
        private float _nextAckTime;
        private float _nextRepairTime;
        private float _nextPruneTime;

        public static long StaleUpdatesRejected { get; private set; }
        public static long RepairsSent { get; private set; }
        public static long RepairsSkippedOutOfGroup { get; private set; }

        private float _tickAccumulator;
        private int _nonTransformCursor;
        private const double NON_TRANSFORM_BUDGET_MS = 2.5;

        public int RegisteredCount => _behaviours.Count;
        public IReadOnlyList<ISyncBehaviour> AllBehaviours => _behaviours;

        /// <summary>
        /// Native (ONI Together) behaviours only, for tooling that needs the typed
        /// <see cref="Shared.OxySync.NetworkBehaviour"/> surface (e.g. the debug inspector).
        /// </summary>
        public IReadOnlyList<NetworkBehaviour> NativeBehaviours
        {
            get
            {
                var result = new List<NetworkBehaviour>(_behaviours.Count);
                for (int i = 0; i < _behaviours.Count; i++)
                {
                    if (_behaviours[i] is NativeSyncBehaviour native && !native.IsDestroyed)
                        result.Add(native.Native);
                }
                return result;
            }
        }

        /// <summary>
        /// Behaviours that came from the ONI_Together_API assembly, exposed for the debug inspector.
        /// </summary>
        public IReadOnlyList<ForeignSyncBehaviour> ForeignBehaviours
        {
            get
            {
                var result = new List<ForeignSyncBehaviour>(_behaviours.Count);
                for (int i = 0; i < _behaviours.Count; i++)
                {
                    if (_behaviours[i] is ForeignSyncBehaviour foreign && !foreign.IsDestroyed)
                        result.Add(foreign);
                }
                return result;
            }
        }

        /// <summary>
        /// Adds or fetches a <see cref="NetworkIdentity"/> on a GameObject and resolves its NetId,
        /// preferring a supplied override. Shared by the native OxySync path and the API bridge.
        /// </summary>
        public static int SetOrGetIdentity(GameObject go, int netId)
        {
            var identity = go.AddOrGet<NetworkIdentity>();
            if (netId != 0)
                identity.OverrideNetId(netId);
            else if (identity.NetId == 0)
                identity.RegisterIdentity();
            return identity.NetId;
        }

        /// <summary>
        /// Adds a <see cref="NetworkIdentity"/> to a GameObject and registers it if it has no NetId,
        /// returning the resolved NetId. Equivalent to <see cref="SetOrGetIdentity"/> with no override.
        /// </summary>
        public static int AddIdentity(GameObject go)
        {
            var identity = go.AddOrGet<NetworkIdentity>();
            if (identity.NetId == 0)
                identity.RegisterIdentity();
            return identity.NetId;
        }

        /// <summary>
        /// Reads the NetId of an existing <see cref="NetworkIdentity"/> on a GameObject without
        /// creating or registering one. Returns 0 when none exists.
        /// </summary>
        public static int GetIdentity(GameObject go)
        {
            if (go == null)
                return 0;

            return go.TryGetComponent<NetworkIdentity>(out var identity) && identity != null
                ? identity.NetId
                : 0;
        }

        /// <summary>
        /// Forces a <see cref="NetworkIdentity"/> on a GameObject to a specific NetId.
        /// </summary>
        public static int OverrideIdentity(GameObject go, int netId)
        {
            var identity = go.AddOrGet<NetworkIdentity>();
            identity.OverrideNetId(netId);
            return identity.NetId;
        }

        public static bool TryGetBehaviour(int NetId, int BehaviourId, out NetworkBehaviour behaviour)
        {
            behaviour = null;
            if (Instance == null)
                return false;

            if (Instance._behaviourLookup.TryGetValue((NetId, BehaviourId), out var syncBehaviour)
                && syncBehaviour is NativeSyncBehaviour native)
            {
                behaviour = native.Native;
                return true;
            }
            return false;
        }

        public static bool TryGetSyncBehaviour(int NetId, int BehaviourId, out ISyncBehaviour behaviour)
        {
            if (Instance == null)
            {
                behaviour = null;
                return false;
            }

            return Instance._behaviourLookup.TryGetValue((NetId, BehaviourId), out behaviour);
        }

        private void Awake()
        {
            Instance = this;

            NetworkBehaviour.OnSpawned += Register;
            NetworkBehaviour.OnBehaviourCleanUp += Unregister;

            NetworkBehaviour.NetIdQuery = (behaviour) => behaviour.GetComponent<NetworkIdentity>()?.NetId ?? 0;

            NetworkBehaviour.NetIdSetter = (behaviour, newNetId) => behaviour.gameObject.AddOrGet<NetworkIdentity>().OverrideNetId(newNetId);

            NetIdentityHelper.SetIdentity = SetOrGetIdentity;
            NetIdentityHelper.AddIdentity = AddIdentity;
            NetIdentityHelper.GetIdentity = GetIdentity;
            NetIdentityHelper.OverrideIdentity = OverrideIdentity;

            NetworkBehaviour.LogWarning = (msg) => DebugConsole.LogWarning(msg);

            NetworkBehaviour.IsHostQuery = () => MultiplayerSession.IsHost;
            NetworkBehaviour.IsClientQuery = () => MultiplayerSession.IsClient;
            NetworkBehaviour.InSessionQuery = () => MultiplayerSession.InActiveSession;

            NetworkBehaviour.SendCommandToHost = (netId, behaviourId, methodHash, args, sendType) =>
            {
                PacketSender.SendToHost(new CommandPacket
                {
                    NetId = netId,
                    BehaviourId = behaviourId,
                    MethodHash = methodHash,
                    Args = args,
                }, (PacketSendMode)sendType);
                return true;
            };

            NetworkBehaviour.SendClientRpcToAll = (netId, behaviourId, methodHash, args, sendType) =>
            {
                PacketSender.SendToAllClients(new ClientRpcPacket
                {
                    NetId = netId,
                    BehaviourId = behaviourId,
                    MethodHash = methodHash,
                    Args = args,
                    TargetPlayerId = ulong.MaxValue,
                }, (PacketSendMode)sendType);
                return true;
            };

            NetworkBehaviour.SendClientRpcToGroup = (group, netId, behaviourId, methodHash, args, sendType) =>
            {
                PacketSender.SendToGroup(group, new ClientRpcPacket
                {
                    NetId = netId,
                    BehaviourId = behaviourId,
                    MethodHash = methodHash,
                    Args = args,
                    TargetPlayerId = ulong.MaxValue,
                }, (PacketSendMode)sendType);
                return true;
            };

            NetworkBehaviour.LocalUserIdQuery = () => MultiplayerSession.LocalUserID;

            NetworkBehaviour.SendTargetRpcToPlayer = (targetPlayer, netId, behaviourId, methodHash, args, sendType) =>
            {
                PacketSender.SendToPlayer(targetPlayer, new ClientRpcPacket
                {
                    NetId = netId,
                    BehaviourId = behaviourId,
                    MethodHash = methodHash,
                    Args = args,
                    TargetPlayerId = targetPlayer,
                }, (PacketSendMode)sendType);
                return true;
            };
        }

        private void OnDestroy()
        {
            NetworkBehaviour.OnSpawned -= Register;
            NetworkBehaviour.OnBehaviourCleanUp -= Unregister;

            if (Instance == this)
                Instance = null;
        }

		private void Register(NetworkBehaviour behaviour)
		{
            if (behaviour == null) return;
            RegisterSyncBehaviour(new NativeSyncBehaviour(behaviour));
		}

        /// <summary>
        /// Registers an already-adapted behaviour. Used by the native path (via <see cref="Register"/>)
        /// and by <c>OxySync_API_Helper</c> for behaviours loaded from the ONI Together API assembly.
        /// </summary>
        public void RegisterSyncBehaviour(ISyncBehaviour behaviour)
        {
            if (behaviour == null) return;

            EnsureIdentityRegistered(behaviour);

            if (!_behaviours.Contains(behaviour))
                _behaviours.Add(behaviour);

            behaviour.RefreshSyncVars();

            ResolveBehaviourId(behaviour);
            _behaviourLookup[(behaviour.NetId, behaviour.BehaviourId)] = behaviour;

            var behaviourType = behaviour.UnderlyingType;
            if (behaviourType.GetCustomAttribute<FixedInterestGroupAttribute>() != null)
                _explicitGroupTypes.Add(behaviourType);

            if (behaviour.InterestGroup == -1 && !_explicitGroupTypes.Contains(behaviourType))
            {
                bool isMinionTransform = behaviour.GameObject != null
                    && behaviour is NativeSyncBehaviour nat && nat.Native is NetworkTransform
                    && behaviour.GameObject.TryGetComponent<MinionIdentity>(out _);

                if (!isMinionTransform)
                {
                    int worldId = behaviour.GetMyWorldId();
                    if (worldId >= 0 && behaviour.GameObject != null)
                        behaviour.InterestGroup = WorldChunkHelper.GetGroupId(worldId,
                            Grid.PosToCell(behaviour.GameObject.transform.position));
                }
            }

            IndexBehaviour(behaviour);
        }

        private void Unregister(NetworkBehaviour behaviour)
        {
            if (behaviour == null) return;
            if (Instance == null) return;

            for (int i = 0; i < _behaviours.Count; i++)
            {
                if (_behaviours[i] is NativeSyncBehaviour native && native.Native == behaviour)
                {
                    UnregisterSyncBehaviour(_behaviours[i]);
                    return;
                }
            }
        }

        /// <summary>
        /// Unregisters an adapted behaviour. Used by the native path and the API bridge.
        /// </summary>
        public void UnregisterSyncBehaviour(ISyncBehaviour behaviour)
        {
            if (behaviour == null) return;

            _behaviours.Remove(behaviour);

            var revisionKey = (behaviour.NetId, behaviour.BehaviourId);
            _hostRevisions.Remove(revisionKey);
            _clientRevisions.Remove(revisionKey);
            _delivery.RemoveBehaviour(behaviour.NetId, behaviour.BehaviourId);
            _outbox.RemoveBehaviour(behaviour.NetId, behaviour.BehaviourId);
            if (_pendingAcks.Count > 0)
            {
                _ackKeys.Clear();
                foreach (var key in _pendingAcks.Keys)
                {
                    if (key.NetId == behaviour.NetId && key.BehaviourId == behaviour.BehaviourId)
                        _ackKeys.Add(key);
                }
                for (int i = 0; i < _ackKeys.Count; i++)
                    _pendingAcks.Remove(_ackKeys[i]);
            }
            _behaviourLookup.Remove(revisionKey);

            RemoveBehaviourFromGroupIndex(behaviour, behaviour.InterestGroup);
            behaviour.RefreshSyncVars();
            int fieldCount = behaviour.SyncVarCount;
            for (int i = 0; i < fieldCount; i++)
            {
                int g = behaviour.GetSyncVar(i).InterestGroup;
                if (g != -1)
                    RemoveBehaviourFromGroupIndex(behaviour, g);
            }
        }

        private void Update()
        {
            if (!MultiplayerSession.InActiveSession)
            {
                if (_pendingAcks.Count > 0)
                    _pendingAcks.Clear();
                return;
            }

            if (MultiplayerSession.IsClient)
            {
                UpdateClientAcks();
                return;
            }

            if (!MultiplayerSession.IsHost) return;

            UpdateRepairs();
            FlushOutboxes();

            if (_behaviours.Count == 0) return;

            _tickAccumulator += Time.unscaledDeltaTime;
            _tickAccumulator = Mathf.Min(_tickAccumulator, GameServer.TickInterval * GameServer.MaxMissedTicks);
            if (_tickAccumulator < GameServer.TickInterval)
                return;
            _tickAccumulator -= GameServer.TickInterval;

            var sw = Stopwatch.StartNew();
            int totalChanges = 0;
            float now = Time.unscaledTime;

            // Pass 1: Always process NetworkTransform behaviours first so duplicants and critters
            // never stall behind large numbers of building/plant syncers in mid/late-game colonies.
            for (int i = _behaviours.Count - 1; i >= 0; i--)
            {
                var behaviour = _behaviours[i];
                if (behaviour.IsDestroyed)
                {
                    _behaviours.RemoveAt(i);
                    continue;
                }

                if (behaviour is NativeSyncBehaviour native && native.Native is NetworkTransform)
                {
                    totalChanges += ProcessBehaviourTick(behaviour, now);
                }
            }

            // Pass 2: Process remaining behaviours with a fair rotating cursor and per-tick time budget.
            int count = _behaviours.Count;
            if (count > 0)
            {
                if (_nonTransformCursor >= count)
                    _nonTransformCursor = 0;

                int visited = 0;
                while (visited < count)
                {
                    int idx = _nonTransformCursor;
                    _nonTransformCursor = (_nonTransformCursor + 1) % count;
                    visited++;

                    var behaviour = _behaviours[idx];
                    if (behaviour.IsDestroyed)
                        continue;

                    if (behaviour is NativeSyncBehaviour native && native.Native is NetworkTransform)
                        continue;

                    totalChanges += ProcessBehaviourTick(behaviour, now);

                    if (sw.Elapsed.TotalMilliseconds >= NON_TRANSFORM_BUDGET_MS)
                        break;
                }
            }

            if (totalChanges > 0)
            {
                sw.Stop();
                SyncStats.RecordSync(SyncStats.OxySync, totalChanges, totalChanges * 16, sw.ElapsedMilliseconds);
            }
        }

        private int ProcessBehaviourTick(ISyncBehaviour behaviour, float now)
        {
            if (now - behaviour.LastSyncTime < behaviour.SyncInterval)
                return 0;

            behaviour.LastSyncTime = now;
            behaviour.RefreshSyncVars();

            ulong manualDirty = behaviour.GetAndClearDirtyBits();

            _changedByGroup.Clear();
            CollectChanges(behaviour, manualDirty, _changedByGroup);

            if (_changedByGroup.Count == 0)
                return 0;

            int netId = behaviour.NetId;
            if (netId == 0)
                return 0;

            int behaviourId = behaviour.BehaviourId;
            long timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            int changesCount = 0;

            foreach (var kvp in _changedByGroup)
            {
                int groupId = kvp.Key.Group;
                var sendMode = kvp.Key.Mode;
                var updates = kvp.Value;
                changesCount += updates.Count;

                if (BypassesOutbox(sendMode))
                {
                    if (updates.Count == 1)
                    {
                        var update = updates[0];
                        uint revision = AllocateRevision(netId, behaviourId, update.Hash);
                        PacketSender.SendToGroup(groupId, new SyncVarPacket
                        {
                            NetId = netId,
                            BehaviourId = behaviourId,
                            FieldHash = update.Hash,
                            Value = update.Value,
                            Timestamp = timestamp,
                            Revision = revision,
                        }, sendMode);
                        RecordSentToGroup(groupId, netId, behaviourId, update.Hash, revision, now);
                        RemoveQueuedForGroup(groupId, netId, behaviourId, update.Hash);
                    }
                    else
                    {
                        var batch = new SyncVarBatchPacket(netId, behaviourId, updates)
                        {
                            Timestamp = timestamp,
                        };
                        StampRevisions(batch);
                        PacketSender.SendToGroup(groupId, batch, sendMode);
                        RecordSentToGroup(groupId, batch, now);
                        for (int i = 0; i < updates.Count; i++)
                            RemoveQueuedForGroup(groupId, netId, behaviourId, updates[i].Hash);
                    }
                }
                else
                {
                    EnqueueToGroup(groupId, netId, behaviourId, updates, (int)sendMode, now);
                }
            }

            bool hasSubscribers = false;
            foreach (var key in _changedByGroup.Keys)
            {
                if (InterestGroupManager.GetPlayersInGroup(key.Group).Count > 0)
                {
                    hasSubscribers = true;
                    break;
                }
            }

            if (hasSubscribers)
                behaviour.LastActiveSyncTime = now;

            behaviour.SyncLastSentValues();

            if (behaviour.InterestGroup != -1 && !_explicitGroupTypes.Contains(behaviour.UnderlyingType))
            {
                int currentWorld = behaviour.GetMyWorldId();
                if (currentWorld >= 0 && behaviour.GameObject != null)
                {
                    int newGroup = WorldChunkHelper.GetGroupId(currentWorld, Grid.PosToCell(behaviour.GameObject.transform.position));
                    if (newGroup != behaviour.InterestGroup)
                    {
                        RemoveBehaviourFromGroupIndex(behaviour, behaviour.InterestGroup);
                        behaviour.InterestGroup = newGroup;
                        AddBehaviourToGroupIndex(behaviour, newGroup);
                        behaviour.MarkAllDirty();
                    }
                }
            }

            return changesCount;
        }

        internal static void CollectChanges(NetworkBehaviour behaviour, ulong manualDirty, Dictionary<(int Group, PacketSendMode Mode), List<(int Hash, Variant Value)>> changes)
        {
            CollectChanges(new NativeSyncBehaviour(behaviour), manualDirty, changes);
        }

        internal static void CollectChanges(ISyncBehaviour behaviour, ulong manualDirty, Dictionary<(int Group, PacketSendMode Mode), List<(int Hash, Variant Value)>> changes)
        {
            int fieldCount = behaviour.SyncVarCount;

            ulong remaining = manualDirty;
            while (remaining != 0)
            {
                int index = BitUtils.TrailingZeroCount(remaining);
                remaining &= remaining - 1;

                if (index >= fieldCount) continue;

                var field = behaviour.GetSyncVar(index);
                AddChange(changes, behaviour, field, VariantHelper.ObjectToVariant(field.GetValue()));
            }

            for (int j = 0; j < fieldCount; j++)
            {
                if ((manualDirty & (1UL << j)) != 0) continue;

                var field = behaviour.GetSyncVar(j);
                var currentValue = field.GetValue();
                var currentVariant = VariantHelper.ObjectToVariant(currentValue);
                var lastVariant = VariantHelper.ObjectToVariant(field.LastSentValue);
                if (!VariantHelper.ValuesDiffer(currentVariant, lastVariant, field.Epsilon))
                    continue;

                AddChange(changes, behaviour, field, currentVariant);
            }
        }

        private static void AddChange(Dictionary<(int Group, PacketSendMode Mode), List<(int Hash, Variant Value)>> changes, ISyncBehaviour behaviour, SyncVarDescriptor field, Variant value)
        {
            int group = field.InterestGroup;
            if (group == -1) group = behaviour.InterestGroup;
            var key = (group, (PacketSendMode)field.SendMode);
            if (!changes.TryGetValue(key, out var list))
            {
                list = new List<(int Hash, Variant Value)>();
                changes[key] = list;
            }
            list.Add((field.Hash, value));
        }

        private void IndexBehaviour(ISyncBehaviour behaviour)
        {
            var grouped = new HashSet<int>();

            int primaryGroup = behaviour.InterestGroup;
            if (primaryGroup != -1 && grouped.Add(primaryGroup))
                AddBehaviourToGroupIndex(behaviour, primaryGroup);

            int fieldCount = behaviour.SyncVarCount;
            for (int i = 0; i < fieldCount; i++)
            {
                int g = behaviour.GetSyncVar(i).InterestGroup;
                if (g == -1) continue;
                if (grouped.Add(g))
                    AddBehaviourToGroupIndex(behaviour, g);
            }
        }

        private void AddBehaviourToGroupIndex(ISyncBehaviour behaviour, int groupId)
        {
            if (!_behavioursByGroup.TryGetValue(groupId, out var set))
            {
                set = new HashSet<ISyncBehaviour>();
                _behavioursByGroup[groupId] = set;
            }
            set.Add(behaviour);
        }

        private void RemoveBehaviourFromGroupIndex(ISyncBehaviour behaviour, int groupId)
        {
            if (_behavioursByGroup.TryGetValue(groupId, out var set))
            {
                set.Remove(behaviour);
                if (set.Count == 0)
                    _behavioursByGroup.Remove(groupId);
            }
        }

        public static void SendFullStateForEntityToPlayer(ulong playerId, int netId)
        {
            if (Instance == null || netId == 0)
                return;
            if (!MultiplayerSession.IsHost)
                return;

            for (int i = 0; i < Instance._behaviours.Count; i++)
            {
                var behaviour = Instance._behaviours[i];
                if (behaviour == null || behaviour.IsDestroyed || behaviour.NetId != netId)
                    continue;

                behaviour.RefreshSyncVars();
                int fieldCount = behaviour.SyncVarCount;
                if (fieldCount == 0)
                    continue;

                var updates = new List<(int Hash, Variant Value)>(fieldCount);
                for (int j = 0; j < fieldCount; j++)
                {
                    var field = behaviour.GetSyncVar(j);
                    updates.Add((field.Hash, VariantHelper.ObjectToVariant(field.GetValue())));
                }

                if (updates.Count == 0)
                    continue;

                long timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var batch = new SyncVarBatchPacket(behaviour.NetId, behaviour.BehaviourId, updates)
                {
                    Timestamp = timestamp,
                };
                Instance.StampRevisions(batch);
                if (PacketSender.SendToPlayer(playerId, batch, PacketSendMode.Reliable))
                    Instance.RecordSentToPlayer(playerId, batch, Time.unscaledTime);
                Instance._outbox.RemoveBehaviour(playerId, behaviour.NetId, behaviour.BehaviourId);
            }
        }

        public static void SendFullStateToPlayerForGroup(ulong playerId, int groupId)
        {
            if (Instance == null) return;
            if (!MultiplayerSession.IsHost) return;

            if (!Instance._behavioursByGroup.TryGetValue(groupId, out var behavioursInGroup))
                return;

            foreach (var behaviour in behavioursInGroup)
            {
                if (behaviour.IsDestroyed) continue;

                int netId = behaviour.NetId;
                if (netId == 0) continue;
                int behaviourId = behaviour.BehaviourId;

                behaviour.RefreshSyncVars();
                int fieldCount = behaviour.SyncVarCount;
                if (fieldCount == 0) continue;

                var updates = new List<(int Hash, Variant Value)>();
                for (int i = 0; i < fieldCount; i++)
                {
                    var field = behaviour.GetSyncVar(i);
                    int fieldGroup = field.InterestGroup;
                    if (fieldGroup == -1) fieldGroup = behaviour.InterestGroup;
                    if (fieldGroup != groupId) continue;

                    updates.Add((field.Hash, VariantHelper.ObjectToVariant(field.GetValue())));
                }

                if (updates.Count == 0) continue;

                long timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

                if (updates.Count == 1)
                {
                    var update = updates[0];
                    uint revision = Instance.AllocateRevision(netId, behaviourId, update.Hash);
                    if (PacketSender.SendToPlayer(playerId, new SyncVarPacket
                    {
                        NetId = netId,
                        BehaviourId = behaviourId,
                        FieldHash = update.Hash,
                        Value = update.Value,
                        Timestamp = timestamp,
                        Revision = revision,
                    }, PacketSendMode.Reliable))
                    {
                        Instance._delivery.RecordSent(playerId, netId, behaviourId, update.Hash, revision, Time.unscaledTime);
                        Instance._outbox.Remove(playerId, netId, behaviourId, update.Hash);
                    }
                }
                else
                {
                    var batch = new SyncVarBatchPacket(netId, behaviourId, updates)
                    {
                        Timestamp = timestamp,
                    };
                    Instance.StampRevisions(batch);
                    if (PacketSender.SendToPlayer(playerId, batch, PacketSendMode.Reliable))
                    {
                        Instance.RecordSentToPlayer(playerId, batch, Time.unscaledTime);
                        Instance._outbox.RemoveBehaviour(playerId, netId, behaviourId);
                    }
                }
            }
        }

        private void RecordSentToGroup(int groupId, int netId, int behaviourId, int fieldHash, uint revision, float now)
        {
            foreach (var playerId in InterestGroupManager.GetGroupMemberIds(groupId))
            {
                if (playerId == MultiplayerSession.HostUserID) continue;
                if (!MultiplayerSession.ConnectedPlayers.ContainsKey(playerId)) continue;
                _delivery.RecordSent(playerId, netId, behaviourId, fieldHash, revision, now);
            }
        }

        private void RecordSentToGroup(int groupId, SyncVarBatchPacket batch, float now)
        {
            foreach (var playerId in InterestGroupManager.GetGroupMemberIds(groupId))
            {
                if (playerId == MultiplayerSession.HostUserID) continue;
                if (!MultiplayerSession.ConnectedPlayers.ContainsKey(playerId)) continue;
                for (int i = 0; i < batch.Count; i++)
                    _delivery.RecordSent(playerId, batch.NetId, batch.BehaviourId, batch.FieldHashes[i], batch.Revisions[i], now);
            }
        }

        private void RecordSentToPlayer(ulong playerId, SyncVarBatchPacket batch, float now)
        {
            for (int i = 0; i < batch.Count; i++)
                _delivery.RecordSent(playerId, batch.NetId, batch.BehaviourId, batch.FieldHashes[i], batch.Revisions[i], now);
        }

        private static bool BypassesOutbox(PacketSendMode mode)
        {
            int flags = (int)mode;
            return (flags & ((int)PacketSendMode.Immediate | (int)PacketSendMode.Priority | (int)PacketSendMode.NoDelay)) != 0;
        }

        private void EnqueueToGroup(int groupId, int netId, int behaviourId, List<(int Hash, Variant Value)> updates, int sendMode, float now)
        {
            foreach (var playerId in InterestGroupManager.GetGroupMemberIds(groupId))
            {
                if (playerId == MultiplayerSession.HostUserID) continue;
                if (!MultiplayerSession.ConnectedPlayers.ContainsKey(playerId)) continue;
                for (int i = 0; i < updates.Count; i++)
                    _outbox.Enqueue(playerId, netId, behaviourId, updates[i].Hash, updates[i].Value, sendMode, now, OutboxMaxBurst);
            }
        }

        private void RemoveQueuedForGroup(int groupId, int netId, int behaviourId, int fieldHash)
        {
            foreach (var playerId in InterestGroupManager.GetGroupMemberIds(groupId))
            {
                if (playerId == MultiplayerSession.HostUserID) continue;
                _outbox.Remove(playerId, netId, behaviourId, fieldHash);
            }
        }

        private void FlushOutboxes()
        {
            _outboxPlayers.Clear();
            foreach (var playerId in _outbox.PlayerIds)
                _outboxPlayers.Add(playerId);
            if (_outboxPlayers.Count == 0)
                return;

            float now = Time.unscaledTime;
            long timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            for (int p = 0; p < _outboxPlayers.Count; p++)
            {
                ulong playerId = _outboxPlayers[p];
                if (playerId == MultiplayerSession.HostUserID) continue;
                if (!MultiplayerSession.ConnectedPlayers.ContainsKey(playerId)) continue;

                _drained.Clear();
                int drained = _outbox.Drain(playerId, now, OutboxUpdatesPerSecond, OutboxMaxBurst, MaxOutboxDrainPerFrame, _drained);
                if (drained == 0)
                    continue;

                for (int i = 0; i < _outboxBatchKeys.Count; i++)
                    _outboxBatches[_outboxBatchKeys[i]].Clear();
                _outboxBatchKeys.Clear();

                for (int i = 0; i < _drained.Count; i++)
                {
                    var entry = _drained[i];
                    var key = (entry.NetId, entry.BehaviourId, entry.SendMode);
                    if (!_outboxBatches.TryGetValue(key, out var list))
                    {
                        list = new List<(int Hash, Variant Value)>();
                        _outboxBatches[key] = list;
                        _outboxBatchKeys.Add(key);
                    }
                    list.Add((entry.FieldHash, entry.Value));
                }

                for (int k = 0; k < _outboxBatchKeys.Count; k++)
                {
                    var key = _outboxBatchKeys[k];
                    var updates = _outboxBatches[key];
                    if (updates.Count == 0)
                        continue;

                    if (updates.Count == 1)
                    {
                        var update = updates[0];
                        uint revision = AllocateRevision(key.NetId, key.BehaviourId, update.Hash);
                        if (PacketSender.SendToPlayer(playerId, new SyncVarPacket
                        {
                            NetId = key.NetId,
                            BehaviourId = key.BehaviourId,
                            FieldHash = update.Hash,
                            Value = update.Value,
                            Timestamp = timestamp,
                            Revision = revision,
                        }, (PacketSendMode)key.SendMode))
                            _delivery.RecordSent(playerId, key.NetId, key.BehaviourId, update.Hash, revision, now);
                    }
                    else
                    {
                        var batch = new SyncVarBatchPacket(key.NetId, key.BehaviourId, updates)
                        {
                            Timestamp = timestamp,
                        };
                        StampRevisions(batch);
                        if (PacketSender.SendToPlayer(playerId, batch, (PacketSendMode)key.SendMode))
                            RecordSentToPlayer(playerId, batch, now);
                    }
                }
            }
        }

        private void UpdateRepairs()
        {
            float now = Time.unscaledTime;
            if (now >= _nextPruneTime)
            {
                _nextPruneTime = now + PruneIntervalSeconds;
                _activePlayers.Clear();
                foreach (var playerId in MultiplayerSession.ConnectedPlayers.Keys)
                    _activePlayers.Add(playerId);
                _delivery.RetainPlayers(_activePlayers);
                _outbox.RetainPlayers(_activePlayers);
            }

            if (now < _nextRepairTime)
                return;

            _nextRepairTime = now + RepairIntervalSeconds;
            _repairs.Clear();
            _delivery.CollectDueRepairs(now, RepairBaseTimeoutSeconds, RepairMaxTimeoutSeconds, _repairs, MaxRepairsPerTick, MaxRepairsPerPlayerPerTick);
            if (_repairs.Count == 0)
                return;

            long timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            for (int i = 0; i < _repairs.Count; i++)
            {
                var repair = _repairs[i];
                if (repair.PlayerId == MultiplayerSession.HostUserID || !MultiplayerSession.ConnectedPlayers.ContainsKey(repair.PlayerId))
                    continue;
                if (!SyncBehaviourResolver.TryResolve(repair.NetId, repair.BehaviourId, out var behaviour) || behaviour == null || behaviour.IsDestroyed)
                    continue;

                behaviour.RefreshSyncVars();
                int fieldCount = behaviour.SyncVarCount;
                for (int j = 0; j < fieldCount; j++)
                {
                    var field = behaviour.GetSyncVar(j);
                    if (field.Hash != repair.FieldHash)
                        continue;

                    int groupId = field.InterestGroup;
                    if (groupId == -1) groupId = behaviour.InterestGroup;
                    if (groupId != -1 && !InterestGroupManager.IsPlayerInGroup(repair.PlayerId, groupId))
                    {
                        _delivery.ClearPending(repair.PlayerId, repair.NetId, repair.BehaviourId, repair.FieldHash);
                        RepairsSkippedOutOfGroup++;
                        break;
                    }

                    uint revision = AllocateRevision(repair.NetId, repair.BehaviourId, repair.FieldHash);
                    var packet = new SyncVarPacket
                    {
                        NetId = repair.NetId,
                        BehaviourId = repair.BehaviourId,
                        FieldHash = repair.FieldHash,
                        Value = VariantHelper.ObjectToVariant(field.GetValue()),
                        Timestamp = timestamp,
                        Revision = revision,
                    };

                    if (PacketSender.SendToPlayer(repair.PlayerId, packet, PacketSendMode.Reliable))
                    {
                        _delivery.RecordRepairSent(repair.PlayerId, repair.NetId, repair.BehaviourId, repair.FieldHash, revision, now);
                        _outbox.Remove(repair.PlayerId, repair.NetId, repair.BehaviourId, repair.FieldHash);
                        RepairsSent++;
                    }
                    break;
                }
            }
        }

        private void UpdateClientAcks()
        {
            if (_pendingAcks.Count == 0)
                return;

            float now = Time.unscaledTime;
            if (now < _nextAckTime)
                return;
            _nextAckTime = now + AckIntervalSeconds;

            _ackKeys.Clear();
            foreach (var key in _pendingAcks.Keys)
            {
                _ackKeys.Add(key);
                if (_ackKeys.Count >= MaxAcksPerPacket)
                    break;
            }

            if (_ackKeys.Count == 0)
                return;

            int count = _ackKeys.Count;
            var packet = new SyncAckPacket
            {
                SenderId = MultiplayerSession.LocalUserID,
                Count = count,
                NetIds = new int[count],
                BehaviourIds = new int[count],
                FieldHashes = new int[count],
                Revisions = new uint[count],
            };

            for (int i = 0; i < count; i++)
            {
                var key = _ackKeys[i];
                _pendingAcks.TryGetValue(key, out uint revision);
                packet.NetIds[i] = key.NetId;
                packet.BehaviourIds[i] = key.BehaviourId;
                packet.FieldHashes[i] = key.FieldHash;
                packet.Revisions[i] = revision;
                _pendingAcks.Remove(key);
            }

            PacketSender.SendToHost(packet, PacketSendMode.Reliable);
        }

        public static void RecordAcks(ulong senderId, SyncAckPacket packet)
        {
            if (Instance == null || packet == null)
                return;

            int count = packet.Count;
            if (packet.NetIds == null || packet.BehaviourIds == null || packet.FieldHashes == null || packet.Revisions == null)
                return;

            count = Math.Min(count, Math.Min(packet.NetIds.Length,
                Math.Min(packet.BehaviourIds.Length, Math.Min(packet.FieldHashes.Length, packet.Revisions.Length))));

            for (int i = 0; i < count; i++)
                Instance._delivery.RecordAck(senderId, packet.NetIds[i], packet.BehaviourIds[i], packet.FieldHashes[i], packet.Revisions[i]);
        }

        private uint AllocateRevision(int netId, int behaviourId, int fieldHash)
        {
            var key = (netId, behaviourId);
            if (!_hostRevisions.TryGetValue(key, out var tracker))
            {
                tracker = new SyncRevisionTracker();
                _hostRevisions[key] = tracker;
            }

            return tracker.Allocate(fieldHash);
        }

        private void StampRevisions(SyncVarBatchPacket batch)
        {
            for (int i = 0; i < batch.Count; i++)
                batch.Revisions[i] = AllocateRevision(batch.NetId, batch.BehaviourId, batch.FieldHashes[i]);
        }

        private bool TryAcceptRevision(int netId, int behaviourId, int fieldHash, uint revision)
        {
            var key = (netId, behaviourId);
            if (!_clientRevisions.TryGetValue(key, out var tracker))
            {
                tracker = new SyncRevisionTracker();
                _clientRevisions[key] = tracker;
            }

            if (tracker.TryAccept(fieldHash, revision))
            {
                if (revision != 0 && MultiplayerSession.IsClient)
                    _pendingAcks[(netId, behaviourId, fieldHash)] = revision;
                return true;
            }

            StaleUpdatesRejected++;
            return false;
        }

        public static bool TryAcceptSyncVar(int netId, int behaviourId, int fieldHash, uint revision)
        {
            return Instance == null || Instance.TryAcceptRevision(netId, behaviourId, fieldHash, revision);
        }

        private static void EnsureIdentityRegistered(ISyncBehaviour behaviour)
        {
            if (behaviour.NetId != 0 || behaviour.GameObject == null) return;
            if (behaviour.GameObject.TryGetComponent<NetworkIdentity>(out var identity))
                identity.RegisterIdentity();
        }

        private static bool SameGameObject(ISyncBehaviour a, ISyncBehaviour b)
        {
            return a.GameObject != null && b.GameObject != null && a.GameObject == b.GameObject;
        }

        internal static void OnIdentityNetIdChanged(NetworkIdentity identity, int oldNetId, int newNetId)
        {
            if (Instance == null || identity == null || identity.gameObject == null || newNetId == 0) return;
            Instance.ReindexIdentityBehaviours(identity, oldNetId, newNetId);
        }

        private void ReindexIdentityBehaviours(NetworkIdentity identity, int oldNetId, int newNetId)
        {
            for (int i = _behaviours.Count - 1; i >= 0; i--)
            {
                var behaviour = _behaviours[i];
                if (behaviour == null || behaviour.IsDestroyed || behaviour.GameObject != identity.gameObject)
                    continue;

                int id = behaviour.BehaviourId;
                if (id == -1) continue;

                if (_behaviourLookup.TryGetValue((oldNetId, id), out var existing) && ReferenceEquals(existing, behaviour))
                    _behaviourLookup.Remove((oldNetId, id));

                _behaviourLookup[(newNetId, id)] = behaviour;
            }
        }

        private void ResolveBehaviourId(ISyncBehaviour behaviour)
        {
            int netId = behaviour.NetId;
            int id = behaviour.BehaviourId;

            // A destroyed behaviour's entry is evicted, not stepped over: the reloaded object
            // must keep the id the other side addresses. Only a live collision moves it.
            while (_behaviourLookup.TryGetValue((netId, id), out var existing))
            {
                if (existing == null || existing.IsDestroyed || ReferenceEquals(existing, behaviour)
                    || (existing is NativeSyncBehaviour a && behaviour is NativeSyncBehaviour b && a.Native == b.Native))
                {
                    _behaviourLookup.Remove((netId, id));
                    break;
                }

                // A zero NetId only means this entity has not registered its identity yet.
                // Different entities must not shift each other's type-hash behaviour ids.
                if (netId == 0 && !SameGameObject(existing, behaviour))
                    break;

                id++;
            }

            behaviour.BehaviourId = id;
        }
    }
}