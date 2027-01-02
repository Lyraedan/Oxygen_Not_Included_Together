using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	internal static class TemporalTearPatches
	{
		private static bool OnClient => MultiplayerSession.InActiveSession && MultiplayerSession.IsClient;

		[HarmonyPatch(typeof(TemporalTearOpenerConfig), nameof(TemporalTearOpenerConfig.DoPostConfigureComplete))]
		public static class TemporalTearOpenerConfig_DoPostConfigureComplete_Patch
		{
			public static void Postfix(GameObject go)
			{
				using var _ = Profiler.Scope();
				go.AddOrGet<TemporalTearSyncer>();
			}
		}

		// Runs after the player confirmed the popup.
		[HarmonyPatch(typeof(TemporalTearOpener.Instance), nameof(TemporalTearOpener.Instance.FireTemporalTearOpener))]
		public static class TemporalTearOpener_Fire_Patch
		{
			public static bool Prefix(TemporalTearOpener.Instance __instance)
			{
				if (!OnClient || !__instance.gameObject.TryGetComponent<TemporalTearSyncer>(out var syncer))
					return true;
				syncer.RequestFire();
				return false;
			}
		}

		// Only the host uses up radbolts and decides when there were enough.
		[HarmonyPatch(typeof(TemporalTearOpener.Instance), nameof(TemporalTearOpener.Instance.ConsumeParticlesAndCheckComplete))]
		public static class TemporalTearOpener_Consume_Patch
		{
			public static bool Prefix(ref bool __result)
			{
				if (!OnClient)
					return true;
				__result = false;
				return false;
			}
		}
	}
}
