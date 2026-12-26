using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Scripts.Creatures;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.Critters
{
	internal class SweepBotPatches
	{
		[HarmonyPatch(typeof(SweepBotConfig), nameof(SweepBotConfig.CreatePrefab))]
		public static class SweepBotConfig_CreatePrefab_Patch
		{
			public static void Postfix(GameObject __result)
			{
				using var _ = Profiler.Scope();

				if (__result == null)
					return;

				__result.AddOrGet<NetworkIdentity>();
				__result.AddOrGet<OxySyncEntityPositionHandler>();
				__result.AddOrGet<AnimStateSyncer>();
				__result.AddOrGet<CreatureMultiplayerInitializer>();
			}
		}

		[HarmonyPatch(typeof(SweepBotStation), nameof(SweepBotStation.OnSpawn))]
		public static class SweepBotStation_OnSpawn_Patch
		{
			public static void Postfix(SweepBotStation __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<SweepBotStationSyncer>();
			}
		}

		[HarmonyPatch(typeof(SweepBotStation), nameof(SweepBotStation.RequestNewSweepBot))]
		public static class SweepBotStation_RequestNewSweepBot_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				// The host creates and announces the SweepBot. A client station creating
				// its own copy would simulate a second bot independently of the host's.
				return !MultiplayerSession.IsClient;
			}
		}
	}
}
