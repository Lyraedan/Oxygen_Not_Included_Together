using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.Duplicant
{
	[HarmonyPatch(typeof(FallMonitor.Instance), nameof(FallMonitor.Instance.UpdateFalling))]
	public static class FallMonitor_UpdateFalling_Patch
	{
		public static bool Prefix(FallMonitor.Instance __instance)
		{
			using var profiler = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || MultiplayerSession.IsHost)
				return true;

			// Client FallMonitor checks the delayed snapshot position with the synced nav type
			// and can enter falling/recover states whose enter callbacks call SetPosition
			// (FallMonitor.MountLadder/MountPole/Swim/LandFloor), fighting position sync.
			return !__instance.gameObject.TryGetComponent<NetworkIdentity>(out _);
		}
	}
}
