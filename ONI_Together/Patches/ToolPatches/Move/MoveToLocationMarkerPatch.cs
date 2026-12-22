using HarmonyLib;
using ONI_Together.Misc;
using ONI_Together.Networking;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Move
{
	internal static class MoveToLocationMarkerPatch
	{
		// The move-to placer is created independently on every peer. When the host's
		// placer is destroyed (move completed or cancelled), mirror that removal.
		[HarmonyPatch(typeof(CancellableMove), nameof(CancellableMove.OnCleanUp))]
		public static class CancellableMove_OnCleanUp_Patch
		{
			public static void Prefix(CancellableMove __instance)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.IsHostInSession || __instance == null)
					return;

				if (Game.Instance == null || !Game.Instance.isSpawned || GameServerHardSync.IsHardSyncInProgress)
					return;

				SpawnUtils.BroadcastRemoval(__instance.gameObject);
			}
		}
	}
}
