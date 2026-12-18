using HarmonyLib;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Rockets;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	internal class RocketPatches
	{
		/// <summary>
		/// The rocket (Clustercraft) gets its NetworkIdentity in the prefab, so its NetId is saved and
		/// loaded with it and a joining client has the host's. Before, an identity was added on demand,
		/// with a random id on each peer, so packets about a rocket (its name, for one) did not find it on
		/// the other side. Its flight counters (<see cref="RocketCounters"/>) are saved the same way.
		/// </summary>
		[HarmonyPatch(typeof(ClustercraftConfig), nameof(ClustercraftConfig.CreatePrefab))]
		public static class ClustercraftConfig_CreatePrefab_Patch
		{
			public static void Postfix(GameObject __result)
			{
				if (__result == null)
					return;
				__result.AddOrGet<NetworkIdentity>();
				__result.AddOrGet<RocketCounters>();
				__result.AddOrGet<RocketSyncer>();
			}
		}

		[HarmonyPatch(typeof(LaunchableRocketCluster.StatesInstance), nameof(LaunchableRocketCluster.StatesInstance.IsNotGroundBound))]
		public static class LaunchableRocketCluster_IsNotGroundBound_Patch
		{
			public static bool Prefix(LaunchableRocketCluster.StatesInstance __instance, ref bool __result)
			{
				using var _ = Profiler.Scope();

				var module = __instance?.GetComponent<RocketModuleCluster>();
				var craftInterface = module?.CraftInterface;
				var craft = craftInterface?.GetComponent<Clustercraft>();
				if (module != null && craftInterface != null && craft != null)
					return true;

				__result = false;
				return false;
			}
		}
	}
}
