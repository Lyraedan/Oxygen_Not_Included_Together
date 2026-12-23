using ONI_Together.Networking.OxySync.Building;
using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World.Buildings
{
	internal class BuildingComplete_Patches
	{
		[HarmonyPatch(typeof(BuildingComplete), nameof(BuildingComplete.OnPrefabInit))]
		public class BuildingComplete_OnPrefabInit_Patch
		{
			public static void Postfix(BuildingComplete __instance)
			{
				using var _ = Profiler.Scope();
				try
				{
					__instance.gameObject.AddOrGet<NetworkIdentity>();

					if (AnimSyncEligibility.IsAnimatedBuilding(__instance.gameObject))
						__instance.gameObject.AddOrGet<AnimStateSyncer>();
				}
				catch (System.Exception ex)
				{
					DebugConsole.LogError($"[BuildingComplete_OnPrefabInit_Patch] {ex}");
				}
			}
		}

		[HarmonyPatch(typeof(BuildingComplete), nameof(BuildingComplete.OnSpawn))]
		public class BuildingComplete_OnSpawn_Patch
		{
			public static void Postfix(BuildingComplete __instance)
			{
				using var _ = Profiler.Scope();
				if (__instance != null)
					BuildingLifecycleApplier.RegisterBuilding(__instance.gameObject);
			}
		}

		// Host removals (deconstruction, overheat, melting, sandbox delete, replacement)
		// are picked up by the lifecycle syncer. Marking dirty here guarantees the removal
		// is captured even when no specific removal hook ran first.
		[HarmonyPatch(typeof(BuildingComplete), nameof(BuildingComplete.OnCleanUp))]
		public class BuildingComplete_OnCleanUp_Patch
		{
			public static void Prefix(BuildingComplete __instance)
			{
				using var _ = Profiler.Scope();
				try
				{
					if (__instance != null)
						BuildingLifecycleApplier.UnregisterBuilding(__instance.gameObject);
				}
				catch (System.Exception ex)
				{
					DebugConsole.LogError($"[BuildingComplete_OnCleanUp_Patch] {ex}");
				}
			}
		}
	}
}
