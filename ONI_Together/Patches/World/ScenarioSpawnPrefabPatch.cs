using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Misc;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	[HarmonyPatch(typeof(Scenario), nameof(Scenario.SpawnPrefab), [typeof(int), typeof(int), typeof(int), typeof(string), typeof(Grid.SceneLayer)])]
	public static class ScenarioSpawnPrefabPatch
	{
		public static void Postfix(GameObject __result)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.IsHostInSession || __result == null)
				return;
			// a rocket interior's template: each client stamps its own (ClusterManager_CreateRocketInteriorWorld_Patch)
			if (TemplateLoader_PlaceOtherEntities_Patch.InRocketInterior)
				return;

			// SpawnPrefab returns the object before it is activated: the callers (butcher and death
			// drops, molts, rot piles, meteor resources, lockers, templates) call SetActive(true) right
			// after. Sending activeSelf here left clients with an inactive copy that never initializes.
			SpawnUtils.BroadcastSpawn(__result, isActive: true);
		}
	}

	/// <summary>
	/// The interior door of a rocket comes from the interior's template, through Scenario.SpawnPrefab. A client
	/// stamps its own interior, so the host does not send its door: a client had two, one of them without a
	/// crew group, and the client's next save failed on it.
	/// </summary>
	[HarmonyPatch(typeof(TemplateLoader), nameof(TemplateLoader.PlaceOtherEntities))]
	public static class TemplateLoader_PlaceOtherEntities_Patch
	{
		internal static bool InRocketInterior { get; private set; }

		public static void Prefix(int root_cell)
		{
			if (!MultiplayerSession.IsHostInSession || !Grid.IsValidCell(root_cell))
				return;
			var world = ClusterManager.Instance.GetWorld(Grid.WorldIdx[root_cell]);
			InRocketInterior = world != null && world.IsModuleInterior;
		}

		public static void Finalizer() => InRocketInterior = false;
	}
}
