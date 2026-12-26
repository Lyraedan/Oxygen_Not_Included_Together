using HarmonyLib;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World.Entities
{
	[HarmonyPatch]
	internal static class EntityLifecyclePatches
	{
		[HarmonyPatch(typeof(KPrefabID), nameof(KPrefabID.OnSpawn))]
		private static class KPrefabID_OnSpawn_Patch
		{
			private static void Postfix(KPrefabID __instance)
			{
				using var _ = Profiler.Scope();
				if (__instance == null || EntityLifecycleSyncer.Instance == null)
					return;
				EntityLifecycleSyncer.Instance.NotifyEntitySpawned(__instance.gameObject);
			}
		}

		[HarmonyPatch(typeof(KPrefabID), nameof(KPrefabID.OnCleanUp))]
		private static class KPrefabID_OnCleanUp_Patch
		{
			private static void Prefix(KPrefabID __instance)
			{
				using var _ = Profiler.Scope();
				if (__instance == null || EntityLifecycleSyncer.Instance == null)
					return;
				EntityLifecycleSyncer.Instance.NotifyEntityRemoved(__instance.gameObject);
			}
		}

		// Stored pickupables are not saved independently and are owned by their container
		// (Pickupable.OnStore sets SaveLoadRoot.SetRegistered(false)); keep them out of
		// world entity reconciliation while stored.
		[HarmonyPatch(typeof(Pickupable), nameof(Pickupable.OnStore))]
		private static class Pickupable_OnStore_Patch
		{
			private static void Postfix(Pickupable __instance)
			{
				using var _ = Profiler.Scope();
				if (__instance == null || EntityLifecycleSyncer.Instance == null)
					return;
				EntityLifecycleSyncer.Instance.NotifyEntityStorageChanged(__instance.gameObject);
			}
		}

		// MinionStartingStats.Deliver activates the dupe before Apply runs, so the initial
		// OnSpawn capture still has the prefab's default identity. Refresh the record once
		// personality/model/name/voice have been applied.
		[HarmonyPatch(typeof(MinionStartingStats), nameof(MinionStartingStats.Apply))]
		private static class MinionStartingStats_Apply_Patch
		{
			private static void Postfix(GameObject go)
			{
				using var _ = Profiler.Scope();
				if (go == null || EntityLifecycleSyncer.Instance == null)
					return;
				EntityLifecycleSyncer.Instance.NotifyEntityChanged(go);
			}
		}

		[HarmonyPatch(typeof(MinionIdentity), nameof(MinionIdentity.SetName))]
		private static class MinionIdentity_SetName_Patch
		{
			private static void Postfix(MinionIdentity __instance)
			{
				using var _ = Profiler.Scope();
				if (__instance == null || EntityLifecycleSyncer.Instance == null)
					return;
				EntityLifecycleSyncer.Instance.NotifyEntityChanged(__instance.gameObject);
			}
		}

		[HarmonyPatch(typeof(NetworkIdentity), nameof(NetworkIdentity.OverrideNetId))]
		private static class NetworkIdentity_OverrideNetId_Patch
		{
			private static void Postfix(NetworkIdentity __instance)
			{
				using var _ = Profiler.Scope();
				if (__instance == null || EntityLifecycleSyncer.Instance == null)
					return;
				EntityLifecycleSyncer.Instance.NotifyEntityChanged(__instance.gameObject);
			}
		}
	}
}
