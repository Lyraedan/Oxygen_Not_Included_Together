using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
	/// <summary>
	/// Patch to detect when research completes and mark the OxySync state dirty.
	/// Patches TechInstance.Purchased which is called when a tech is completed.
	/// </summary>
	[HarmonyPatch(typeof(TechInstance), nameof(TechInstance.Purchased))]
	public static class ResearchCompletePatch
	{
		[HarmonyPostfix]
		public static void Postfix()
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsHost)
				return;

			ResearchSyncer.MarkStateDirty();
			ResearchSyncer.MarkProgressDirty();
		}
	}
}
