using System;
using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;

namespace ONI_Together.Patches.World
{
	internal static class PowerGridPatches
	{
		[HarmonyPatch(typeof(CircuitManager), nameof(CircuitManager.Sim200msLast))]
		public static class CircuitManager_Sim200msLast_Patch
		{
			public static void Postfix(CircuitManager __instance)
			{
				if (!MultiplayerSession.IsClient || PowerGridSyncer.Instance == null)
					return;
				try
				{
					PowerGridSyncer.Instance.ApplyTo(__instance);
				}
				catch (Exception ex)
				{
					// This runs inside the sim tick. Wrong numbers are annoying, a dead sim is worse.
					PowerGridSyncer.Instance.Stop();
					DebugConsole.LogError($"[PowerGridSyncer] Turned off: {ex}");
				}
			}
		}

		// The host picks the wire that burns. Until now every client rolled its own and complained about
		// a perfectly fine one. We muppets shipped it like that.
		[HarmonyPatch(typeof(CircuitManager), nameof(CircuitManager.CheckCircuitOverloaded))]
		public static class CircuitManager_CheckCircuitOverloaded_Patch
		{
			public static bool Prefix() => !MultiplayerSession.IsClient;
		}
	}
}
