using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World.Buildings
{
	internal static class TuningPatches
	{
		private static bool RunsHere => !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient;

		[HarmonyPatch(typeof(Tinkerable), nameof(Tinkerable.OnSpawn))]
		public static class Tinkerable_OnSpawn_Patch
		{
			public static void Postfix(Tinkerable __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<TinkerSyncer>();
			}
		}

		[HarmonyPatch(typeof(Geyser), nameof(Geyser.OnSpawn))]
		public static class Geyser_OnSpawn_Patch
		{
			public static void Postfix(Geyser __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<GeyserTuningSyncer>();
			}
		}

		// The whole list comes from the host. A geotuner that also adds its own here would count twice.
		[HarmonyPatch(typeof(GeoTuner), nameof(GeoTuner.ApplyTuning))]
		public static class GeoTuner_ApplyTuning_Patch
		{
			public static bool Prefix() => RunsHere;
		}

		[HarmonyPatch(typeof(GeoTuner), nameof(GeoTuner.RemoveTuning))]
		public static class GeoTuner_RemoveTuning_Patch
		{
			public static bool Prefix() => RunsHere;
		}
	}
}
