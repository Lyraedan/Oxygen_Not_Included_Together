using HarmonyLib;
using Klei.AI;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.Critters
{
	internal static class EggVitalPatches
	{
		[HarmonyPatch(typeof(IncubationMonitor.Def), nameof(IncubationMonitor.Def.Configure))]
		public static class IncubationMonitor_Def_Configure_Patch
		{
			public static void Postfix(GameObject prefab)
			{
				using var _ = Profiler.Scope();

				if (prefab == null)
					return;
				if (prefab.GetComponent<Modifiers>() == null || prefab.GetComponent<PrimaryElement>() == null)
					return;

				prefab.AddOrGet<NetworkIdentity>();
				prefab.AddOrGet<VitalStatsSyncer>();
			}
		}

		// Critter-laid eggs are created inactive and activated in ShowEgg; broadcast the
		// active egg so clients get the entity and can receive its synced vitals.
		[HarmonyPatch(typeof(FertilityMonitor.Instance), nameof(FertilityMonitor.Instance.ShowEgg))]
		public static class FertilityMonitor_ShowEgg_Patch
		{
			public static void Prefix(FertilityMonitor.Instance __instance, out GameObject __state)
			{
				__state = null;
				if (!MultiplayerSession.IsHostInSession || __instance == null)
					return;

				__state = __instance.egg;
			}

			public static void Postfix(GameObject __state)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.IsHostInSession || __state == null)
					return;
				if (Game.Instance == null || !Game.Instance.isSpawned || GameServerHardSync.IsHardSyncInProgress)
					return;

				SpawnUtils.BroadcastSpawn(__state, __state.activeSelf);
			}
		}
	}
}
