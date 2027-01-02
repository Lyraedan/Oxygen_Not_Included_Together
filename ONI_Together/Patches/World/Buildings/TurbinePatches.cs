using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World.Buildings
{
	internal static class TurbinePatches
	{
		private static bool OnClient => MultiplayerSession.InActiveSession && MultiplayerSession.IsClient;

		[HarmonyPatch(typeof(SteamTurbine), nameof(SteamTurbine.OnSpawn))]
		public static class SteamTurbine_OnSpawn_Patch
		{
			public static void Postfix(SteamTurbine __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<TurbineSyncer>();
			}
		}

		// Takes steam out of the world, that is up to the host. Every client sucked the same steam again,
		// and somehow this crap was fine for everybody until now.
		[HarmonyPatch(typeof(SteamTurbine), nameof(SteamTurbine.Pump))]
		public static class SteamTurbine_Pump_Patch
		{
			public static bool Prefix() => !OnClient;
		}

		[HarmonyPatch(typeof(SteamTurbine), nameof(SteamTurbine.EnergySim200ms))]
		public static class SteamTurbine_EnergySim200ms_Patch
		{
			public static void Postfix(SteamTurbine __instance, float dt)
			{
				if (OnClient && __instance.TryGetComponent<TurbineSyncer>(out var syncer))
					syncer.Show(dt);
			}
		}
	}
}
