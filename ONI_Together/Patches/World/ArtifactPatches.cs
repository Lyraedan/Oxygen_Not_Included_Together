using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
	internal static class ArtifactPatches
	{
		private static bool IsClient => MultiplayerSession.InActiveSession && MultiplayerSession.IsClient;

		[HarmonyPatch(typeof(SpaceArtifact), nameof(SpaceArtifact.OnSpawn))]
		public static class SpaceArtifact_OnSpawn_Patch
		{
			public static void Postfix(SpaceArtifact __instance)
			{
				using var _ = Profiler.Scope();
				// The ones on pedestals in ruins are no items and never change.
				if (__instance.TryGetComponent<Pickupable>(out Pickupable pickupable))
					__instance.gameObject.AddOrGet<ArtifactCharmSyncer>();
			}
		}

		[HarmonyPatch(typeof(ArtifactAnalysisStationWorkable), nameof(ArtifactAnalysisStationWorkable.OnSpawn))]
		public static class ArtifactAnalysisStationWorkable_OnSpawn_Patch
		{
			public static void Postfix(ArtifactAnalysisStationWorkable __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<StorageSyncer>();
			}
		}

		// These three take the first item without looking, and on clients there may be none.
		[HarmonyPatch(typeof(ArtifactAnalysisStationWorkable), nameof(ArtifactAnalysisStationWorkable.InitialDisplayStoredArtifact))]
		public static class ArtifactAnalysisStationWorkable_InitialDisplay_Patch
		{
			public static bool Prefix(ArtifactAnalysisStationWorkable __instance) => HasArtifact(__instance);
		}

		[HarmonyPatch(typeof(ArtifactAnalysisStationWorkable), nameof(ArtifactAnalysisStationWorkable.PositionArtifact))]
		public static class ArtifactAnalysisStationWorkable_PositionArtifact_Patch
		{
			public static bool Prefix(ArtifactAnalysisStationWorkable __instance) => HasArtifact(__instance);
		}

		[HarmonyPatch(typeof(ArtifactAnalysisStationWorkable), nameof(ArtifactAnalysisStationWorkable.ReleaseStoredArtifact))]
		public static class ArtifactAnalysisStationWorkable_ReleaseStoredArtifact_Patch
		{
			// The host drops it and sends it as an item.
			public static bool Prefix() => !IsClient;
		}

		[HarmonyPatch(typeof(ArtifactAnalysisStationWorkable), nameof(ArtifactAnalysisStationWorkable.ConsumeCharm))]
		public static class ArtifactAnalysisStationWorkable_ConsumeCharm_Patch
		{
			// Rolls the loot.
			public static bool Prefix() => !IsClient;
		}

		private static bool HasArtifact(ArtifactAnalysisStationWorkable station)
			=> !IsClient || (station.storage.Count > 0 && station.storage.items[0] != null);
	}
}
