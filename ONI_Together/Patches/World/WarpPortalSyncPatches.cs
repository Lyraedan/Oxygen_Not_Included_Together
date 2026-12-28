using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
	internal static class WarpPortalSyncPatches
	{
		private static bool TryGetClientPhase(WarpPortal portal, out int phase)
		{
			phase = 0;
			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient || !portal.TryGetComponent<WarpPortalSyncer>(out var syncer))
				return false;
			phase = syncer.Phase;
			return true;
		}

		[HarmonyPatch(typeof(WarpPortal), nameof(WarpPortal.OnSpawn))]
		public static class WarpPortal_OnSpawn_Patch
		{
			public static void Postfix(WarpPortal __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<WarpPortalSyncer>();
			}
		}

		[HarmonyPatch(typeof(WarpPortal), nameof(WarpPortal.ReadyToWarp), MethodType.Getter)]
		public static class WarpPortal_ReadyToWarp_Patch
		{
			public static void Postfix(WarpPortal __instance, ref bool __result)
			{
				if (TryGetClientPhase(__instance, out int phase))
					__result = phase == WarpPortalSyncer.Ready;
			}
		}

		[HarmonyPatch(typeof(WarpPortal), nameof(WarpPortal.IsWorking), MethodType.Getter)]
		public static class WarpPortal_IsWorking_Patch
		{
			public static void Postfix(WarpPortal __instance, ref bool __result)
			{
				if (TryGetClientPhase(__instance, out int phase))
					__result = phase == WarpPortalSyncer.GettingOn || phase == WarpPortalSyncer.Ready || phase == WarpPortalSyncer.Warping;
			}
		}

		[HarmonyPatch(typeof(WarpPortal), nameof(WarpPortal.StartWarpSequence))]
		public static class WarpPortal_StartWarpSequence_Patch
		{
			public static bool Prefix(WarpPortal __instance)
			{
				using var _ = Profiler.Scope();
				return !__instance.TryGetComponent<WarpPortalSyncer>(out var syncer) || !syncer.TryRequest(start: true);
			}
		}

		[HarmonyPatch(typeof(WarpPortal), nameof(WarpPortal.CancelAssignment))]
		public static class WarpPortal_CancelAssignment_Patch
		{
			public static bool Prefix(WarpPortal __instance)
			{
				using var _ = Profiler.Scope();
				return !__instance.TryGetComponent<WarpPortalSyncer>(out var syncer) || !syncer.TryRequest(start: false);
			}
		}

		// Moves the duplicant to the other asteroid.
		[HarmonyPatch(typeof(WarpPortal), nameof(WarpPortal.Warp))]
		public static class WarpPortal_Warp_Patch
		{
			public static bool Prefix() => !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient;
		}
	}
}
