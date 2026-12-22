using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Scripts.Creatures;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.Critters
{
	internal static class CreatureRemovalPatches
	{
		// Host removal of any networked critter must mirror to clients: death, morphing, hive-making,
		// sandbox removal, and other DeleteObject calls.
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
				if (go == null || __instance.HasTag(GameTags.BaseMinion))
					return;

				if (!CritterSpawnGuard.IsCritter(go) && !__instance.HasTag(GameTags.Egg))
					return;

				SpawnUtils.BroadcastRemoval(go);
			}
		}
	}
}
