using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	internal static class BuildingSettingPatches
	{
		[HarmonyPatch(typeof(StorageTile.Instance), nameof(StorageTile.Instance.StartSM))]
		public static class StorageTile_StartSM_Patch
		{
			public static void Postfix(StorageTile.Instance __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<StorageTileSyncer>();
				__instance.gameObject.AddOrGet<StorageSyncer>();
			}
		}

		[HarmonyPatch(typeof(FoodRehydrator.DehydratedManager), nameof(FoodRehydrator.DehydratedManager.OnSpawn))]
		public static class DehydratedManager_OnSpawn_Patch
		{
			public static void Postfix(FoodRehydrator.DehydratedManager __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<RehydratorSyncer>();
			}
		}

		// Choosing something else throws out the wrong food. Only the host's food is real, so clients delete theirs.
		[HarmonyPatch(typeof(FoodRehydrator.DehydratedManager), nameof(FoodRehydrator.DehydratedManager.ChosenContent), MethodType.Setter)]
		public static class DehydratedManager_ChosenContent_Patch
		{
			public static void Prefix(FoodRehydrator.DehydratedManager __instance, Tag value)
			{
				using var _ = Profiler.Scope();
				if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
					return;
				var packages = __instance.packages;
				for (int i = packages.items.Count - 1; i >= 0; i--)
				{
					var item = packages.items[i];
					if (item != null && !item.HasTag(value))
						packages.ConsumeIgnoringDisease(item);
				}
			}
		}

		[HarmonyPatch(typeof(SpaceHeater), nameof(SpaceHeater.OnSpawn))]
		public static class SpaceHeater_OnSpawn_Patch
		{
			public static void Postfix(SpaceHeater __instance)
			{
				using var _ = Profiler.Scope();
				// The other heaters have a slider, that one is synced already.
				if (__instance.IsTurboModeAvailable)
					__instance.gameObject.AddOrGet<TurboModeSyncer>();
			}
		}

		// Runs once when the building starts, there is no OnSpawn to patch.
		[HarmonyPatch(typeof(AstronautTrainingCenter.Instance), nameof(AstronautTrainingCenter.Instance.RefreshTurboMode))]
		public static class AstronautTrainingCenter_RefreshTurboMode_Patch
		{
			public static void Postfix(AstronautTrainingCenter.Instance __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<TurboModeSyncer>();
			}
		}
	}
}
