using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
	internal static class SolidConduitFlowPatches
	{
		// Loaders, receptacles, bridges and filters run inside this too, so they also stop on clients.
		[HarmonyPatch(typeof(SolidConduitFlow), nameof(SolidConduitFlow.Sim200ms))]
		public static class SolidConduitFlow_Sim200ms_Patch
		{
			public static bool Prefix(SolidConduitFlow __instance, out float __state)
			{
				using var _ = Profiler.Scope();
				__state = __instance.lastUpdateTime;
				return !MultiplayerSession.IsClient;
			}

			public static void Postfix(SolidConduitFlow __instance, float __state)
			{
				// only every fifth call is a real flow tick
				if (MultiplayerSession.IsHost && __instance.lastUpdateTime != __state && RailSyncer.Instance != null)
					RailSyncer.Instance.NotifyFlowTick();
			}
		}

		[HarmonyPatch(typeof(SolidConduitFlow), nameof(SolidConduitFlow.EmptyConduit))]
		public static class SolidConduitFlow_EmptyConduit_Patch
		{
			public static bool Prefix(SolidConduitFlow __instance, int cell)
			{
				using var _ = Profiler.Scope();
				if (!MultiplayerSession.IsClient || RailSyncer.Instance == null || __instance.replacements.Contains(cell))
					return true;
				RailSyncer.Instance.OnClientRailRemoved(cell);
				return false;
			}
		}
	}
}
