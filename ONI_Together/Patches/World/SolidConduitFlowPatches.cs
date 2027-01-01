using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;
using System.Collections.Generic;
using UnityEngine;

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

		// Falling items are only announced once they land, so a chute on clients spat out nothing but air.
		[HarmonyPatch(typeof(SolidConduitDropper), nameof(SolidConduitDropper.Update))]
		public static class SolidConduitDropper_Update_Patch
		{
			public static void Prefix(SolidConduitDropper __instance, out List<GameObject> __state)
			{
				__state = GroundItemLifecycleSyncer.CanBroadcastLive && __instance.storage.items.Count > 0
					? new List<GameObject>(__instance.storage.items)
					: null;
			}

			public static void Postfix(List<GameObject> __state)
			{
				if (__state == null)
					return;
				using var _ = Profiler.Scope();
				foreach (var item in __state)
					if (item != null)
						GroundItemLifecycleSyncer.Instance.BroadcastDrop(item);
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
