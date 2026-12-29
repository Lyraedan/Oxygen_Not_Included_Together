using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.OxySync.StateMachines;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
    [HarmonyPatch(typeof(Battery), nameof(Battery.OnSpawn))]
    public static class BatterySpawnPatch
    {
        public static void Postfix(Battery __instance)
        {
            //BatteryStateSyncer syncer = __instance.gameObject.AddOrGet<BatteryStateSyncer>();
            __instance.gameObject.AddOrGet<BatterySyncer>();
        }
    }

    [HarmonyPatch(typeof(Generator), nameof(Generator.OnSpawn))]
    public static class GeneratorSpawnPatch
    {
        public static void Postfix(Generator __instance)
        {
            if (__instance.gameObject.TryGetComponent<EnergyGenerator>(out _))
            {
                //EnergyGeneratorSyncer egenSyncer = __instance.gameObject.AddOrGet<EnergyGeneratorSyncer>();
                __instance.gameObject.AddOrGet<EnergyGeneratorSyncer>();
				// Fuel is real Storage state, not only a visual percentage. Replicating the
				// storage also fixes the amount shown by generator details side screens.
				__instance.gameObject.AddOrGet<StorageSyncer>();
                return;
            }

            //GenericGeneratorSyncer syncer = __instance.gameObject.AddOrGet<GenericGeneratorSyncer>();
            __instance.gameObject.AddOrGet<GenericGeneratorSyncer>();
        }
    }

    [HarmonyPatch]
    public static class StorageBuildingPatches
    {
        [HarmonyPostfix]
        public static void Postfix(object __instance)
        {
            using var _ = Profiler.Scope();
            ((KMonoBehaviour)__instance).gameObject.AddOrGet<StorageSyncer>();
        }

        [HarmonyTargetMethods]
        internal static IEnumerable<MethodBase> TargetMethods()
        {
            const string name = nameof(KMonoBehaviour.OnSpawn);
            yield return AccessTools.Method(typeof(StorageLocker), name);
            yield return AccessTools.Method(typeof(RationBox), name);
			yield return AccessTools.Method(typeof(Refrigerator), name);
            yield return AccessTools.Method(typeof(CargoBay), name);
            yield return AccessTools.Method(typeof(CargoBayCluster), name);
            // No SolidConduitDropper: clients would drop a copy of every item on the floor.
            yield return AccessTools.Method(typeof(SolidConduitInbox), name);
            yield return AccessTools.Method(typeof(SolidConduitOutbox), name);
        }
    }

    /* Not scalable, patch buildings that we want storage syncing on
    [HarmonyPatch(typeof(Storage), nameof(Storage.OnSpawn))]
    public static class StorageLocker_OnSpawn_Patch
    {
        public static void Postfix(Storage __instance)
        {
            using var _ = Profiler.Scope();
            StorageStateSyncer syncer = __instance.gameObject.AddOrGet<StorageStateSyncer>();
        }
    }

    }
    */

    // Gas and liquid reservoirs
    [HarmonyPatch(typeof(Reservoir), nameof(Reservoir.OnSpawn))]
    public static class ReservoirSpawnPatch
    {
        public static void Postfix(Reservoir __instance)
        {
            using var _ = Profiler.Scope();
            __instance.gameObject.AddOrGet<StorageSyncer>();
        }
    }

    [HarmonyPatch(typeof(FlushToilet), nameof(FlushToilet.OnSpawn))]
    public static class FlushToiletSpawnPatch
    {
        public static void Postfix(FlushToilet __instance)
        {
            using var _ = Profiler.Scope();
            __instance.gameObject.AddOrGet<ToiletStructureSyncer>();
        }
    }

    [HarmonyPatch(typeof(Toilet), nameof(Toilet.OnSpawn))]
    public static class ToiletSpawnPatch
    {
        public static void Postfix(Toilet __instance)
        {
            using var _ = Profiler.Scope();
            __instance.gameObject.AddOrGet<ToiletStructureSyncer>();
        }
    }

    // Only the Microbe Musher shows its product in the base game, but modded buildings can do it too.
    [HarmonyPatch(typeof(ComplexFabricator), nameof(ComplexFabricator.OnSpawn))]
    public static class FabricationVisualSpawnPatch
    {
        public static void Postfix(ComplexFabricator __instance)
        {
            using var _ = Profiler.Scope();
            foreach (var recipe in __instance.GetRecipes())
            {
                if (recipe.FabricationVisualizer == null)
                    continue;
                __instance.gameObject.AddOrGet<FabricationVisualSyncer>();
                return;
            }
        }
    }

    [HarmonyPatch(typeof(Reactor), nameof(Reactor.OnSpawn))]
    public static class ReactorSpawnPatch
    {
        public static void Postfix(Reactor __instance)
        {
            using var _ = Profiler.Scope();
            __instance.gameObject.AddOrGet<NuclearReactorSyncer>();
        }
    }

    [HarmonyPatch(typeof(Growing), nameof(Growing.OnSpawn))]
    public static class Growing_OnSpawn_OxySync_Patch
    {
        public static void Postfix(Growing __instance)
        {
            using var _ = Profiler.Scope();

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();
			__instance.gameObject.AddOrGet<AnimStateSyncer>().EnsureRegistered();
            __instance.gameObject.AddOrGet<PlantSyncer>();
        }
    }

    [HarmonyPatch(typeof(Telepad), nameof(Telepad.OnSpawn))]
    public static class TelepadSyncPatch
    {
        public static void Postfix(Telepad __instance)
        {
            using var _ = Profiler.Scope();
            __instance.gameObject.AddOrGet<PrintingPodSyncer>();
        }
    }
}
