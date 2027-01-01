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
        private readonly Dictionary<ISyncBehaviour, int> _behaviourIndices = new();
        private readonly HashSet<ISyncBehaviour> _behaviourSet = new();
        private readonly Dictionary<NetworkBehaviour, NativeSyncBehaviour> _nativeWrappers = new();
        private readonly List<ISyncBehaviour> _normalBehaviours = new();
        private readonly Dictionary<ISyncBehaviour, int> _normalIndices = new();
        private readonly HashSet<ISyncBehaviour> _eventDrivenBehaviours = new();
        private readonly Queue<ISyncBehaviour> _dirtyQueue = new();
        private readonly HashSet<ISyncBehaviour> _dirtySet = new();
        private readonly List<ISyncBehaviour> _pendingRemovals = new();
        private readonly HashSet<ISyncBehaviour> _pendingRemovalSet = new();
        private readonly Dictionary<(int Group, PacketSendMode Mode), List<(int Hash, Variant Value)>> _changedByGroup = new();
        private readonly List<(int Group, PacketSendMode Mode)> _activeChangeKeys = new();
        private readonly HashSet<Type> _explicitGroupTypes = new();
        private readonly Dictionary<int, HashSet<ISyncBehaviour>> _behavioursByGroup = new();
        private readonly Dictionary<Type, int> _typePriorityCache = new();
        private readonly Dictionary<Type, bool> _typeEventDrivenCache = new();
        private readonly Dictionary<ISyncBehaviour, int> _behaviourPriorities = new();
        private readonly SortedDictionary<int, List<ISyncBehaviour>> _priorityBuckets =
            new SortedDictionary<int, List<ISyncBehaviour>>(Comparer<int>.Create((a, b) => b.CompareTo(a)));

        private readonly Dictionary<(int, int), ISyncBehaviour> _behaviourLookup = new();
        private readonly Dictionary<(int NetId, int TypeHash), int> _typeOrdinals = new();
        private readonly Stopwatch _statsStopwatch = new();
        private readonly Stopwatch _normalBudgetStopwatch = new();
        private readonly Stopwatch _priorityLaneStopwatch = new();

        private float _tickAccumulator;
        private int _nonTransformCursor;
        private bool _isProcessing;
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
            NetworkBehaviour.OnSyncVarDirty += NotifyDirty;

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
            NetworkBehaviour.OnSyncVarDirty -= NotifyDirty;

            if (Instance == this)
                Instance = null;
        }

		private void Register(NetworkBehaviour behaviour)
		{
            if (behaviour == null) return;
            if (_nativeWrappers.ContainsKey(behaviour)) return;
            RegisterSyncBehaviour(new NativeSyncBehaviour(behaviour));
		}

        /// <summary>
        /// Registers an already-adapted behaviour. Used by the native path (via <see cref="Register"/>)
        /// and by <c>OxySync_API_Helper</c> for behaviours loaded from the ONI Together API assembly.
        /// </summary>
        public void RegisterSyncBehaviour(ISyncBehaviour behaviour)
        {
            if (behaviour == null) return;
            if (_behaviourSet.Contains(behaviour)) return;
            if (behaviour is NativeSyncBehaviour duplicateNative &&
                _nativeWrappers.ContainsKey(duplicateNative.Native))
                return;

            EnsureIdentityRegistered(behaviour);

            behaviour.RefreshSyncVars();
            IndexSyncPriority(behaviour);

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

            _behaviourSet.Add(behaviour);
            _behaviourIndices[behaviour] = _behaviours.Count;
            _behaviours.Add(behaviour);

            if (behaviour is NativeSyncBehaviour native)
                _nativeWrappers[native.Native] = native;
        }

        private void Unregister(NetworkBehaviour behaviour)
        {
            if (behaviour == null) return;
            if (Instance == null) return;

            if (_nativeWrappers.TryGetValue(behaviour, out var native))
                UnregisterSyncBehaviour(native);
        }

        /// <summary>
        /// Unregisters an adapted behaviour. Used by the native path and the API bridge.
        /// </summary>
        public void UnregisterSyncBehaviour(ISyncBehaviour behaviour)
        {
            if (behaviour == null) return;

            if (_isProcessing)
            {
                QueueRemoval(behaviour);
                return;
            }

            RemoveSyncBehaviourNow(behaviour);
        }

        private void QueueRemoval(ISyncBehaviour behaviour)
        {
            if (behaviour == null) return;
            if (_pendingRemovalSet.Add(behaviour))
                _pendingRemovals.Add(behaviour);
        }

        private void FlushPendingRemovals()
        {
            if (_pendingRemovals.Count == 0) return;

            for (int i = 0; i < _pendingRemovals.Count; i++)
                RemoveSyncBehaviourNow(_pendingRemovals[i]);

            _pendingRemovals.Clear();
            _pendingRemovalSet.Clear();
        }

        private void RemoveSyncBehaviourNow(ISyncBehaviour behaviour)
        {
            if (behaviour == null) return;
            if (!_behaviourSet.Remove(behaviour)) return;

            RemoveFromBehaviourList(behaviour);
            RemoveSyncPriority(behaviour);
            _behaviourLookup.Remove((behaviour.NetId, behaviour.BehaviourId));

            if (behaviour is NativeSyncBehaviour native)
                _nativeWrappers.Remove(native.Native);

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

        private void RemoveFromBehaviourList(ISyncBehaviour behaviour)
        {
            if (!_behaviourIndices.TryGetValue(behaviour, out int idx))
                return;

            int last = _behaviours.Count - 1;
            if (idx != last)
            {
                var moved = _behaviours[last];
                _behaviours[idx] = moved;
                _behaviourIndices[moved] = idx;
            }
            _behaviours.RemoveAt(last);
            _behaviourIndices.Remove(behaviour);
        }

        private void IndexSyncPriority(ISyncBehaviour behaviour)
        {
            if (behaviour == null) return;
            RemoveSyncPriority(behaviour);
            int priority = ResolveSyncPriority(behaviour);
            _behaviourPriorities[behaviour] = priority;
            if (priority <= 0)
            {
                if (IsEventDriven(behaviour))
                {
                    _eventDrivenBehaviours.Add(behaviour);
                    // Catch state changed during OnSpawn (after DiscoverSyncVars took its
                    // initial snapshot) without polling the behaviour every frame.
                    MarkEventDrivenDirty(behaviour);
                    return;
                }

                _normalIndices[behaviour] = _normalBehaviours.Count;
                _normalBehaviours.Add(behaviour);
                return;
            }

            if (!_priorityBuckets.TryGetValue(priority, out var bucket))
            {
                bucket = new List<ISyncBehaviour>();
                _priorityBuckets[priority] = bucket;
            }
            bucket.Add(behaviour);
        }

        private void RemoveSyncPriority(ISyncBehaviour behaviour)
        {
            if (behaviour == null) return;
            if (!_behaviourPriorities.TryGetValue(behaviour, out int priority))
                return;
            _behaviourPriorities.Remove(behaviour);
            if (priority <= 0)
            {
                if (_eventDrivenBehaviours.Remove(behaviour))
                    _dirtySet.Remove(behaviour);
                else
                    RemoveFromNormalLane(behaviour);
                return;
            }
            if (_priorityBuckets.TryGetValue(priority, out var bucket))
            {
                bucket.Remove(behaviour);
                if (bucket.Count == 0)
                    _priorityBuckets.Remove(priority);
            }
        }

        private bool IsEventDriven(ISyncBehaviour behaviour)
        {
            var type = behaviour.UnderlyingType;
            if (_typeEventDrivenCache.TryGetValue(type, out bool cached))
                return cached;

            bool eventDriven = type.GetCustomAttribute<EventDrivenSyncAttribute>(inherit: true) != null;
            _typeEventDrivenCache[type] = eventDriven;
            return eventDriven;
        }

        private void NotifyDirty(NetworkBehaviour behaviour)
        {
            if (behaviour == null) return;
            if (!_nativeWrappers.TryGetValue(behaviour, out var native)) return;
            MarkEventDrivenDirty(native);
        }

        private void MarkEventDrivenDirty(ISyncBehaviour behaviour)
        {
            if (behaviour == null) return;
            if (!MultiplayerSession.IsHost) return;
            if (!_eventDrivenBehaviours.Contains(behaviour)) return;
            if (_dirtySet.Add(behaviour))
                _dirtyQueue.Enqueue(behaviour);
        }

        internal bool IsEventDrivenQueued(ISyncBehaviour behaviour)
        {
            return behaviour != null && _dirtySet.Contains(behaviour);
        }

        private void RemoveFromNormalLane(ISyncBehaviour behaviour)
        {
            if (!_normalIndices.TryGetValue(behaviour, out int idx))
                return;

            int last = _normalBehaviours.Count - 1;
            if (idx != last)
            {
                var moved = _normalBehaviours[last];
                _normalBehaviours[idx] = moved;
                _normalIndices[moved] = idx;
            }
            _normalBehaviours.RemoveAt(last);
            _normalIndices.Remove(behaviour);

            if (idx < _nonTransformCursor)
                _nonTransformCursor--;
            if (_nonTransformCursor < 0)
                _nonTransformCursor = 0;
        }

        private int ResolveSyncPriority(ISyncBehaviour behaviour)
        {
            var type = behaviour.UnderlyingType;
            if (_typePriorityCache.TryGetValue(type, out int cached))
                return cached;

            int priority = 0;
            var attr = type.GetCustomAttribute<SyncPriorityAttribute>(inherit: true);
            if (attr != null)
            {
                priority = Math.Max(0, attr.Priority);
            }
            else if (behaviour is NativeSyncBehaviour native && native.Native is NetworkTransform)
            {
                // Legacy behavior: native NetworkTransform syncers ran ahead of the budget pass.
                priority = 100;
            }
            _typePriorityCache[type] = priority;
            return priority;
        }

        internal int PriorityBehaviourCount
        {
            get
            {
                int count = 0;
                foreach (var bucket in _priorityBuckets.Values)
                    count += bucket.Count;
                return count;
            }
        }

        internal IEnumerable<KeyValuePair<int, List<ISyncBehaviour>>> PriorityBuckets => _priorityBuckets;
        internal int LastTicksProcessed { get; private set; }
        internal float TickAccumulatorSeconds => _tickAccumulator;
        internal int NormalLaneCount => _normalBehaviours.Count;
        internal int EventDrivenCount => _eventDrivenBehaviours.Count;
        internal int DirtyQueueCount => _dirtyQueue.Count;
        internal int LastFrameNormalVisited { get; private set; }
        internal int LastFrameNormalProcessed { get; private set; }
        internal int LastFrameNormalSkipped { get; private set; }
        internal int LastFrameDirtyProcessed { get; private set; }
        internal bool LastFrameNormalBudgetHit { get; private set; }
        internal int LastFramePriorityProcessed { get; private set; }
        internal double LastFrameNormalLaneMs { get; private set; }
        internal double LastFramePriorityLaneMs { get; private set; }

        private void ResetFrameMetrics()
        {
            LastTicksProcessed = 0;
            LastFrameNormalVisited = 0;
            LastFrameNormalProcessed = 0;
            LastFrameNormalSkipped = 0;
            LastFrameDirtyProcessed = 0;
            LastFrameNormalBudgetHit = false;
            LastFramePriorityProcessed = 0;
            LastFrameNormalLaneMs = 0;
            LastFramePriorityLaneMs = 0;
        }

        private void Update()
        {
            ResetFrameMetrics();
            if (!MultiplayerSession.IsHost)
                return;
            if (_behaviours.Count == 0)
                return;

            _tickAccumulator += Time.unscaledDeltaTime;
            float maxAccumulator = GameServer.TickInterval * GameServer.MaxMissedTicks;
            if (_tickAccumulator > maxAccumulator)
                _tickAccumulator = maxAccumulator;
            if (_tickAccumulator < GameServer.TickInterval)
                return;

            int ticksToRun = (int)(_tickAccumulator / GameServer.TickInterval);
            if (ticksToRun < 1)
                ticksToRun = 1;
            if (ticksToRun > (int)GameServer.MaxMissedTicks)
                ticksToRun = (int)GameServer.MaxMissedTicks;
            _tickAccumulator -= ticksToRun * GameServer.TickInterval;
            LastTicksProcessed = ticksToRun;

            _statsStopwatch.Restart();
            int totalChanges = 0;
            float frameNow = Time.unscaledTime;

            // Catch up missed OxySync ticks after low-FPS frames. The priority lane runs each
            // logical tick; the budgeted normal lane runs once per frame against the latest tick.
            _isProcessing = true;
            try
            {
                for (int tick = 0; tick < ticksToRun; tick++)
                {
                    float tickNow = frameNow - (ticksToRun - 1 - tick) * GameServer.TickInterval;
                    ProcessPriorityLane(tickNow, ref totalChanges);
                    if (tick == ticksToRun - 1)
                        ProcessNormalLane(tickNow, ref totalChanges);
                }
            }
            finally
            {
                _isProcessing = false;
                FlushPendingRemovals();
            }

            if (totalChanges > 0)
            {
                _statsStopwatch.Stop();
                SyncStats.RecordSync(SyncStats.OxySync, totalChanges, totalChanges * 16, _statsStopwatch.ElapsedMilliseconds);
            }
        }

        private void ProcessPriorityLane(float now, ref int totalChanges)
        {
            // Priority lane: [SyncPriority(n)] (n > 0) runs every tick, highest first.
            // Prevents critical state (navigator/game clock/etc.) from stalling behind
            // large numbers of building/plant/status syncers in mid/late-game colonies.
            _priorityLaneStopwatch.Restart();
            foreach (var bucket in _priorityBuckets.Values)
            {
                for (int i = bucket.Count - 1; i >= 0; i--)
                {
                    var behaviour = bucket[i];
                    if (behaviour == null)
                    {
                        bucket.RemoveAt(i);
                        continue;
                    }
                    if (behaviour.IsDestroyed)
                    {
                        QueueRemoval(behaviour);
                        continue;
                    }
                    LastFramePriorityProcessed++;
                    totalChanges += ProcessBehaviourTick(behaviour, now);
                }
            }
            _priorityLaneStopwatch.Stop();
            LastFramePriorityLaneMs += _priorityLaneStopwatch.Elapsed.TotalMilliseconds;
        }

        private void ProcessNormalLane(float now, ref int totalChanges)
        {
            // Normal lane: dirty event-driven behaviours first, then the polled rotation,
            // sharing one per-frame time budget.
            _normalBudgetStopwatch.Restart();
            bool budgetHit = ProcessDirtyEventLane(now, ref totalChanges);
            if (!budgetHit)
                ProcessPolledNormalLane(now, ref totalChanges);
            _normalBudgetStopwatch.Stop();
            LastFrameNormalLaneMs += _normalBudgetStopwatch.Elapsed.TotalMilliseconds;
        }

        private bool ProcessDirtyEventLane(float now, ref int totalChanges)
        {
            int batch = _dirtyQueue.Count;
            for (int i = 0; i < batch; i++)
            {
                if ((i & 7) == 0 && i > 0 &&
                    _normalBudgetStopwatch.Elapsed.TotalMilliseconds >= NON_TRANSFORM_BUDGET_MS)
                {
                    LastFrameNormalBudgetHit = true;
                    return true;
                }

                var behaviour = _dirtyQueue.Dequeue();
                if (behaviour == null)
                    continue;

                if (!_eventDrivenBehaviours.Contains(behaviour))
                {
                    _dirtySet.Remove(behaviour);
                    continue;
                }
                if (behaviour.IsDestroyed)
                {
                    _dirtySet.Remove(behaviour);
                    QueueRemoval(behaviour);
                    continue;
                }

                if (now - behaviour.LastSyncTime < behaviour.SyncInterval)
                {
                    // Still inside its sync interval: keep it queued without losing
                    // the dirty bit until the next eligible tick.
                    _dirtyQueue.Enqueue(behaviour);
                    continue;
                }

                _dirtySet.Remove(behaviour);
                LastFrameDirtyProcessed++;
                totalChanges += ProcessBehaviourTick(behaviour, now);

                if (_normalBudgetStopwatch.Elapsed.TotalMilliseconds >= NON_TRANSFORM_BUDGET_MS)
                {
                    LastFrameNormalBudgetHit = true;
                    return true;
                }
            }
            return false;
        }

        private void ProcessPolledNormalLane(float now, ref int totalChanges)
        {
            // Normal lane: fair rotating cursor and per-frame time budget.
            int count = _normalBehaviours.Count;
            if (count <= 0)
            {
                _nonTransformCursor = 0;
                return;
            }
            if (_nonTransformCursor >= count)
                _nonTransformCursor = 0;

            int visited = 0;
            while (visited < count)
            {
                if ((visited & 7) == 0 && visited > 0 &&
                    _normalBudgetStopwatch.Elapsed.TotalMilliseconds >= NON_TRANSFORM_BUDGET_MS)
                {
                    LastFrameNormalBudgetHit = true;
                    break;
                }

                int idx = _nonTransformCursor;
                _nonTransformCursor = (_nonTransformCursor + 1) % count;
                visited++;
                LastFrameNormalVisited++;

                var behaviour = _normalBehaviours[idx];
                if (behaviour == null)
                {
                    LastFrameNormalSkipped++;
                    continue;
                }
                if (behaviour.IsDestroyed)
                {
                    LastFrameNormalSkipped++;
                    QueueRemoval(behaviour);
                    continue;
                }

                LastFrameNormalProcessed++;
                totalChanges += ProcessBehaviourTick(behaviour, now);

                if (_normalBudgetStopwatch.Elapsed.TotalMilliseconds >= NON_TRANSFORM_BUDGET_MS)
                {
                    LastFrameNormalBudgetHit = true;
                    break;
                }
            }
        }

        private int ProcessBehaviourTick(ISyncBehaviour behaviour, float now)
        {
            if (now - behaviour.LastSyncTime < behaviour.SyncInterval)
                return 0;

            behaviour.LastSyncTime = now;
            behaviour.RefreshSyncVars();

            ulong manualDirty = behaviour.GetAndClearDirtyBits();

            try
            {
                CollectChangesToBuffer(behaviour, manualDirty);

                if (_activeChangeKeys.Count == 0)
                    return 0;

                int netId = behaviour.NetId;
                if (netId == 0)
                    return 0;

                int behaviourId = behaviour.BehaviourId;
                long timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                int changesCount = 0;

                for (int i = 0; i < _activeChangeKeys.Count; i++)
                {
                    var key = _activeChangeKeys[i];
                    int groupId = key.Group;
                    var sendMode = key.Mode;
                    var updates = _changedByGroup[key];
                    changesCount += updates.Count;

                    if (updates.Count == 1)
                    {
                        var update = updates[0];
                        PacketSender.SendToGroup(groupId, new SyncVarPacket
                        {
                            NetId = netId,
                            BehaviourId = behaviourId,
                            FieldHash = update.Hash,
                            Value = update.Value,
                            Timestamp = timestamp,
                        }, sendMode);
                    }
                    else
                    {
                        var batch = new SyncVarBatchPacket(netId, behaviourId, updates)
                        {
                            Timestamp = timestamp,
                        };
                        PacketSender.SendToGroup(groupId, batch, sendMode);
                    }
                }

                bool hasSubscribers = false;
                for (int i = 0; i < _activeChangeKeys.Count; i++)
                {
                    if (InterestGroupManager.HasPlayersInGroup(_activeChangeKeys[i].Group))
                    {
                        hasSubscribers = true;
                        break;
                    }
                }

                if (hasSubscribers)
                    behaviour.LastActiveSyncTime = now;

                behaviour.SyncLastSentValues();
                RefreshInterestGroup(behaviour);

                return changesCount;
            }
            finally
            {
                ClearChangeBuffer();
            }
        }

        internal static void RefreshInterestGroup(NetworkBehaviour behaviour)
        {
            if (behaviour == null || Instance == null) return;
            if (!Instance._nativeWrappers.TryGetValue(behaviour, out var wrapper)) return;
            Instance.RefreshInterestGroup(wrapper);
        }

        private void RefreshInterestGroup(ISyncBehaviour behaviour)
        {
            if (behaviour.InterestGroup == -1 || _explicitGroupTypes.Contains(behaviour.UnderlyingType))
                return;

            int currentWorld = behaviour.GetMyWorldId();
            if (currentWorld < 0 || behaviour.GameObject == null)
                return;

            int newGroup = WorldChunkHelper.GetGroupId(currentWorld, Grid.PosToCell(behaviour.GameObject.transform.position));
            if (newGroup == behaviour.InterestGroup)
                return;

            RemoveBehaviourFromGroupIndex(behaviour, behaviour.InterestGroup);
            behaviour.InterestGroup = newGroup;
            AddBehaviourToGroupIndex(behaviour, newGroup);
            behaviour.MarkAllDirty();
        }

        private void ClearChangeBuffer()
        {
            for (int i = 0; i < _activeChangeKeys.Count; i++)
            {
                if (_changedByGroup.TryGetValue(_activeChangeKeys[i], out var list))
                    list.Clear();
            }
            _activeChangeKeys.Clear();
        }

        private void CollectChangesToBuffer(ISyncBehaviour behaviour, ulong manualDirty)
        {
            CollectChangesCore(behaviour, manualDirty, _changedByGroup, _activeChangeKeys);
        }

        internal static void CollectChanges(NetworkBehaviour behaviour, ulong manualDirty, Dictionary<(int Group, PacketSendMode Mode), List<(int Hash, Variant Value)>> changes)
        {
            CollectChanges(new NativeSyncBehaviour(behaviour), manualDirty, changes);
        }

        internal static void CollectChanges(ISyncBehaviour behaviour, ulong manualDirty, Dictionary<(int Group, PacketSendMode Mode), List<(int Hash, Variant Value)>> changes)
        {
            CollectChangesCore(behaviour, manualDirty, changes, activeKeys: null);
        }

        private static void CollectChangesCore(
            ISyncBehaviour behaviour,
            ulong manualDirty,
            Dictionary<(int Group, PacketSendMode Mode), List<(int Hash, Variant Value)>> changes,
            List<(int Group, PacketSendMode Mode)> activeKeys)
        {
            int fieldCount = behaviour.SyncVarCount;

            ulong remaining = manualDirty;
            while (remaining != 0)
            {
                int index = BitUtils.TrailingZeroCount(remaining);
                remaining &= remaining - 1;

                if (index >= fieldCount) continue;

                var field = behaviour.GetSyncVar(index);
                AddChange(changes, behaviour, field, field.GetVariant(), activeKeys);
            }

            for (int j = 0; j < fieldCount; j++)
            {
                if ((manualDirty & (1UL << j)) != 0) continue;

                var field = behaviour.GetSyncVar(j);
                var currentVariant = field.GetVariant();
                if (!VariantHelper.ValuesDiffer(currentVariant, field.LastSentVariant, field.Epsilon))
                    continue;

                AddChange(changes, behaviour, field, currentVariant, activeKeys);
            }
        }

        private static void AddChange(
            Dictionary<(int Group, PacketSendMode Mode), List<(int Hash, Variant Value)>> changes,
            ISyncBehaviour behaviour,
            SyncVarDescriptor field,
            Variant value,
            List<(int Group, PacketSendMode Mode)> activeKeys)
        {
            int group = field.InterestGroup;
            if (group == -1) group = behaviour.InterestGroup;
            var key = (group, (PacketSendMode)field.SendMode);
            if (!changes.TryGetValue(key, out var list))
            {
                list = new List<(int Hash, Variant Value)>();
                changes[key] = list;
                activeKeys?.Add(key);
            }
            else if (activeKeys != null && list.Count == 0)
            {
                activeKeys.Add(key);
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
                PacketSender.SendToPlayer(playerId, batch, PacketSendMode.Reliable);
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
                    PacketSender.SendToPlayer(playerId, new SyncVarPacket
                    {
                        NetId = netId,
                        BehaviourId = behaviourId,
                        FieldHash = update.Hash,
                        Value = update.Value,
                        Timestamp = timestamp,
                    }, PacketSendMode.Reliable);
                }
                else
                {
					PacketSender.SendToPlayer(playerId, new SyncVarBatchPacket(netId, behaviourId, updates)
                    {
                        Timestamp = timestamp,
                    }, PacketSendMode.Reliable);
                }
            }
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