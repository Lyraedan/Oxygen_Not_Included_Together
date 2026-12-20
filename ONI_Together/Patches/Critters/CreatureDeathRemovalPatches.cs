using HarmonyLib;
using ONI_Together.Misc;
using ONI_Together.Networking;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.Critters
{
	internal static class CreatureDeathRemovalPatches
	{
		[HarmonyPatch(typeof(KPrefabID), nameof(KPrefabID.OnCleanUp))]
		public static class KPrefabID_OnCleanUp_Patch
		{
			public static void Prefix(KPrefabID __instance)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.IsHostInSession || __instance == null)
					return;

				if (Game.Instance == null || !Game.Instance.isSpawned || GameServerHardSync.IsHardSyncInProgress)
					return;

				var go = __instance.gameObject;
				if (go == null || !__instance.HasTag(GameTags.Dead))
					return;

				// DeathStates tags the creature Dead immediately before DeleteObject (DeathStates.cs:80-81).
				// Duplicant corpses stay in the world and are not removed through this path.
				if (__instance.HasTag(GameTags.BaseMinion))
					return;

				if (!__instance.HasTag(GameTags.Creature) &&
					go.GetComponent<CreatureBrain>() == null &&
					go.GetComponent<RoverModifiers>() == null)
					return;

				SpawnUtils.BroadcastRemoval(go);
			}
		}
	}
}
