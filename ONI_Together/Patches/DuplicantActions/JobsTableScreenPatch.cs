using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.DuplicantActions
{
	[HarmonyPatch(typeof(JobsTableScreen), nameof(JobsTableScreen.OnAdvancedModeToggleClicked))]
	public static class JobsTableScreen_OnAdvancedModeToggleClicked_Patch
	{
		public static bool Prefix()
		{
			using var _ = Profiler.Scope();
			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient || ProximitySyncer.Instance == null)
				return true;
			ProximitySyncer.Instance.RequestToggle();
			return false;
		}
	}
}
