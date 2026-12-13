using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components.Tools;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Move
{
	[HarmonyPatch(typeof(MoveToLocationTool), nameof(MoveToLocationTool.SetMoveToLocation))]
	public static class MoveToLocationToolPatch
	{
		public static bool Prefix(MoveToLocationTool __instance, int target_cell)
		{
			using var _ = Profiler.Scope();

			if (__instance == null || __instance.gameObject == null || __instance.gameObject.IsNullOrDestroyed())
			{
				DebugConsole.LogWarning("[MoveToLocationToolPatch] MoveToLocationTool instance is null or destroyed.");
				return true;
			}

			if (!MoveToLocationToolSyncer.GetTargetNetIdFromMoveToLocationTool(__instance, out int target_NetId) || target_NetId == 0)
			{
				DebugConsole.LogWarning("[MoveToLocationToolPatch] Cannot find a valid target NetId.");
				return true; // Nothing to address: let the game handle it locally.
			}

			if (MultiplayerSession.IsHostInSession)
			{
				MoveToLocationToolSyncer.BroadcastMoveToLocation(target_NetId, target_cell);
				return true; // The host applies it through the game method below.
			}

			if (MultiplayerSession.IsClient)
			{
				DebugConsole.Log($"[MoveToLocationToolPatch] Sent MoveToLocation Request to host for NetId {target_NetId} to move to {target_cell}");
				MoveToLocationToolSyncer.RequestMoveToLocationHost(target_NetId, target_cell);
				return false; // Applied on every client when the host's ClientRpc arrives.
			}

			return true;
		}
	}
}
