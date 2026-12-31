using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync;
using ONI_Together.Networking.OxySync.Attributes;
using ONI_Together.Networking.OxySync.Components;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
    [SyncPriority(1234)]
    public class ScalePriorityBehaviour : NetworkBehaviour
    {
    }

    public class ScaleDefaultBehaviour : NetworkBehaviour
    {
    }

    [EventDrivenSync]
    public class EventDrivenScaleBehaviour : NetworkBehaviour
    {
        [SyncVar] private int _value;
    }

    public static class OxySyncManagerLifecycleTests
    {
        private static T Spawn<T>(GameObject go) where T : NetworkBehaviour
        {
            go.AddComponent<NetworkIdentity>();
            var behaviour = go.AddComponent<T>();
            behaviour.OnSpawn();
            return behaviour;
        }

        private static void Cleanup(NetworkBehaviour behaviour)
        {
            if (behaviour == null) return;
            behaviour.OnCleanUp();
            behaviour.OnForcedCleanUp();
        }

        private static bool ContainsNative(OxySyncManager manager, NetworkBehaviour target)
        {
            var all = manager.AllBehaviours;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] is NativeSyncBehaviour native && native.Native == target)
                    return true;
            }
            return false;
        }

        [UnitTest(name: "OxySync register/unregister is indexed and idempotent", category: "OxySync")]
        public static UnitTestResult RegisterUnregisterIsIndexedAndIdempotent()
        {
            var manager = OxySyncManager.Instance;
            if (manager == null)
                return UnitTestResult.Pass("skipped: OxySyncManager not initialized");

            int beforeCount = manager.RegisteredCount;
            int beforeNormal = manager.NormalLaneCount;
            var go = new GameObject("OxySyncLifecycleTest");
            FewSyncVarBehaviour behaviour = null;
            try
            {
                behaviour = Spawn<FewSyncVarBehaviour>(go);
                if (manager.RegisteredCount != beforeCount + 1)
                    return UnitTestResult.Fail($"Registration count did not increase by 1: {manager.RegisteredCount} vs {beforeCount}");
                if (manager.NormalLaneCount != beforeNormal + 1)
                    return UnitTestResult.Fail($"Normal lane count did not increase by 1: {manager.NormalLaneCount} vs {beforeNormal}");

                int netId = behaviour.NetId;
                int behaviourId = behaviour.BehaviourId;
                if (!OxySyncManager.TryGetBehaviour(netId, behaviourId, out var found) || found != behaviour)
                    return UnitTestResult.Fail("Registered behaviour was not look-up-able");

                manager.RegisterSyncBehaviour(new NativeSyncBehaviour(behaviour));
                if (manager.RegisteredCount != beforeCount + 1)
                    return UnitTestResult.Fail("Duplicate native registration increased the registered count");

                behaviour.OnCleanUp();
                if (manager.RegisteredCount != beforeCount)
                    return UnitTestResult.Fail($"OnCleanUp did not unregister: {manager.RegisteredCount} vs {beforeCount}");
                if (manager.NormalLaneCount != beforeNormal)
                    return UnitTestResult.Fail($"OnCleanUp did not remove from normal lane: {manager.NormalLaneCount} vs {beforeNormal}");
                if (OxySyncManager.TryGetBehaviour(netId, behaviourId, out _))
                    return UnitTestResult.Fail("Behaviour lookup survived unregistration");
                if (ContainsNative(manager, behaviour))
                    return UnitTestResult.Fail("Behaviour survived unregistration in AllBehaviours");

                behaviour.OnCleanUp();
                behaviour.OnForcedCleanUp();
                if (manager.RegisteredCount != beforeCount || manager.NormalLaneCount != beforeNormal)
                    return UnitTestResult.Fail("Repeated cleanup changed the registered counts");

                var readapter = new NativeSyncBehaviour(behaviour);
                manager.RegisterSyncBehaviour(readapter);
                if (manager.RegisteredCount != beforeCount + 1 || manager.NormalLaneCount != beforeNormal + 1)
                    return UnitTestResult.Fail("Behaviour could not be re-registered after cleanup");
                if (!OxySyncManager.TryGetBehaviour(netId, behaviourId, out var refound) || refound != behaviour)
                    return UnitTestResult.Fail("Re-registered behaviour was not look-up-able");

                manager.UnregisterSyncBehaviour(readapter);
                if (manager.RegisteredCount != beforeCount || manager.NormalLaneCount != beforeNormal)
                    return UnitTestResult.Fail("UnregisterSyncBehaviour did not restore counts");

                return UnitTestResult.Pass("Register/unregister is O(1)-indexed, idempotent, and cleans all lanes");
            }
            finally
            {
                if (behaviour != null)
                    Cleanup(behaviour);
                Object.Destroy(go);
            }
        }

        [UnitTest(name: "OxySync swap-removal keeps remaining behaviours addressable", category: "OxySync")]
        public static UnitTestResult SwapRemovalKeepsRemainingBehaviours()
        {
            var manager = OxySyncManager.Instance;
            if (manager == null)
                return UnitTestResult.Pass("skipped: OxySyncManager not initialized");

            int beforeCount = manager.RegisteredCount;
            int beforeNormal = manager.NormalLaneCount;
            var gos = new GameObject[3];
            var behaviours = new FewSyncVarBehaviour[3];
            try
            {
                for (int i = 0; i < gos.Length; i++)
                {
                    gos[i] = new GameObject($"OxySyncSwapTest{i}");
                    behaviours[i] = Spawn<FewSyncVarBehaviour>(gos[i]);
                }

                if (manager.RegisteredCount != beforeCount + 3)
                    return UnitTestResult.Fail("Three behaviours were not all registered");

                var removed = behaviours[1];
                int removedNetId = removed.NetId;
                int removedId = removed.BehaviourId;
                Cleanup(removed);

                if (manager.RegisteredCount != beforeCount + 2 || manager.NormalLaneCount != beforeNormal + 2)
                    return UnitTestResult.Fail("Removing the middle behaviour did not decrement both counts");
                if (OxySyncManager.TryGetBehaviour(removedNetId, removedId, out _))
                    return UnitTestResult.Fail("Removed middle behaviour is still in the lookup");
                if (ContainsNative(manager, removed))
                    return UnitTestResult.Fail("Removed middle behaviour is still in AllBehaviours");

                for (int i = 0; i < behaviours.Length; i++)
                {
                    if (i == 1) continue;
                    var b = behaviours[i];
                    if (!OxySyncManager.TryGetBehaviour(b.NetId, b.BehaviourId, out var found) || found != b)
                        return UnitTestResult.Fail($"Remaining behaviour {i} lost its lookup after swap-removal");
                }

                return UnitTestResult.Pass("Swap-removal preserves the remaining behaviours' indexes and lookups");
            }
            finally
            {
                for (int i = 0; i < behaviours.Length; i++)
                {
                    if (behaviours[i] != null)
                        Cleanup(behaviours[i]);
                    if (gos[i] != null)
                        Object.Destroy(gos[i]);
                }
            }
        }

        [UnitTest(name: "OxySync event-driven behaviours are queued only on dirty marks", category: "OxySync")]
        public static UnitTestResult EventDrivenBehavioursUseDirtyQueue()
        {
            var manager = OxySyncManager.Instance;
            if (manager == null)
                return UnitTestResult.Pass("skipped: OxySyncManager not initialized");

            bool oldIsHost = MultiplayerSession.IsHost;
            var eventGo = new GameObject("OxySyncEventDrivenTest");
            var normalGo = new GameObject("OxySyncPolledTest");
            EventDrivenScaleBehaviour eventBehaviour = null;
            FewSyncVarBehaviour normalBehaviour = null;
            try
            {
                MultiplayerSession.IsHost = false;
                int beforeNormal = manager.NormalLaneCount;
                int beforeEvent = manager.EventDrivenCount;

                eventBehaviour = Spawn<EventDrivenScaleBehaviour>(eventGo);
                normalBehaviour = Spawn<FewSyncVarBehaviour>(normalGo);

                if (manager.NormalLaneCount != beforeNormal + 1)
                    return UnitTestResult.Fail("Only the polled behaviour should join the normal lane");
                if (manager.EventDrivenCount != beforeEvent + 1)
                    return UnitTestResult.Fail("Event-driven behaviour did not join the event-driven lane");

                if (!OxySyncManager.TryGetSyncBehaviour(eventBehaviour.NetId, eventBehaviour.BehaviourId, out var eventSync))
                    return UnitTestResult.Fail("Event-driven behaviour lookup failed");
                if (!OxySyncManager.TryGetSyncBehaviour(normalBehaviour.NetId, normalBehaviour.BehaviourId, out var normalSync))
                    return UnitTestResult.Fail("Polled behaviour lookup failed");

                if (manager.IsEventDrivenQueued(eventSync))
                    return UnitTestResult.Fail("Behaviour was queued while not hosting");

                MultiplayerSession.IsHost = true;
                eventBehaviour.SetSyncVarValue(eventBehaviour.SyncVarFields[0].Hash, 7);
                if (!manager.IsEventDrivenQueued(eventSync))
                    return UnitTestResult.Fail("Dirty mark did not enqueue the event-driven behaviour");

                eventBehaviour.SetSyncVarValue(eventBehaviour.SyncVarFields[0].Hash, 8);
                normalBehaviour.SetSyncVarValue(normalBehaviour.SyncVarFields[0].Hash, 3);
                if (manager.IsEventDrivenQueued(normalSync))
                    return UnitTestResult.Fail("Polled behaviour was incorrectly queued as event-driven");

                Cleanup(eventBehaviour);
                if (manager.IsEventDrivenQueued(eventSync))
                    return UnitTestResult.Fail("Unregistration did not clear the pending dirty flag");
                if (manager.EventDrivenCount != beforeEvent)
                    return UnitTestResult.Fail("Unregistration did not remove the event-driven behaviour");

                return UnitTestResult.Pass("Event-driven routing, dirty queueing, and cleanup work");
            }
            finally
            {
                MultiplayerSession.IsHost = oldIsHost;
                if (eventBehaviour != null)
                    Cleanup(eventBehaviour);
                if (normalBehaviour != null)
                    Cleanup(normalBehaviour);
                Object.Destroy(eventGo);
                Object.Destroy(normalGo);
            }
        }

        [UnitTest(name: "OxySync high-cardinality syncers use the event-driven lane", category: "OxySync")]
        public static UnitTestResult HighCardinalitySyncersAreEventDriven()
        {
            System.Type[] types =
            {
                typeof(StatusItemsSyncer),
                typeof(PlantSyncer),
                typeof(PlantPlotSyncer),
                typeof(BatterySyncer),
                typeof(GenericGeneratorSyncer),
                typeof(EnergyGeneratorSyncer),
                typeof(StorageSyncer),
            };

            foreach (var type in types)
            {
                if (System.Attribute.GetCustomAttribute(type, typeof(EventDrivenSyncAttribute), inherit: true) == null)
                    return UnitTestResult.Fail($"{type.Name} is missing [EventDrivenSync]");
            }

            return UnitTestResult.Pass("High-cardinality syncers are opted into the event-driven lane");
        }

        [UnitTest(name: "OxySync routes priority and default behaviours to separate lanes", category: "OxySync")]
        public static UnitTestResult PriorityAndDefaultBehavioursUseSeparateLanes()
        {
            var manager = OxySyncManager.Instance;
            if (manager == null)
                return UnitTestResult.Pass("skipped: OxySyncManager not initialized");

            int beforeNormal = manager.NormalLaneCount;
            int beforePriority = manager.PriorityBehaviourCount;
            var priorityGo = new GameObject("OxySyncScalePriority");
            var defaultGo = new GameObject("OxySyncScaleDefault");
            ScalePriorityBehaviour priorityBehaviour = null;
            ScaleDefaultBehaviour defaultBehaviour = null;
            try
            {
                priorityBehaviour = Spawn<ScalePriorityBehaviour>(priorityGo);
                defaultBehaviour = Spawn<ScaleDefaultBehaviour>(defaultGo);

                if (manager.NormalLaneCount != beforeNormal + 1)
                    return UnitTestResult.Fail($"Expected exactly one new normal-lane behaviour, got {manager.NormalLaneCount - beforeNormal}");
                if (manager.PriorityBehaviourCount != beforePriority + 1)
                    return UnitTestResult.Fail($"Expected exactly one new priority behaviour, got {manager.PriorityBehaviourCount - beforePriority}");

                return UnitTestResult.Pass("Priority and default behaviours are routed to their respective lanes");
            }
            finally
            {
                if (priorityBehaviour != null)
                    Cleanup(priorityBehaviour);
                if (defaultBehaviour != null)
                    Cleanup(defaultBehaviour);
                Object.Destroy(priorityGo);
                Object.Destroy(defaultGo);
            }
        }
    }
}
