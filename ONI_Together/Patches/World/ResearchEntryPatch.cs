using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
	[HarmonyPatch(typeof(ResearchEntry), nameof(ResearchEntry.OnResearchClicked))]
	public static class ResearchEntryPatch
	{
		public static bool Prefix(ResearchEntry __instance)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession) return true; // Offline, operate normally
			if (MultiplayerSession.IsHost) return true; // Host operates normally

			var targetTech = __instance.targetTech;
			if (targetTech != null)
			{
				ResearchSyncer.RequestSelectResearch(targetTech.Id);
				ONI_Together.DebugTools.DebugConsole.Log($"[Client] Requested research: {targetTech.Id}");
			}

			return false;
		}
	}

	[HarmonyPatch(typeof(ResearchEntry), nameof(ResearchEntry.OnResearchCanceled))]
	public static class ResearchCancelEntryPatch
	{
		public static bool Prefix(ResearchEntry __instance)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession) return true;
			if (MultiplayerSession.IsHost) return true;

			var targetTech = __instance.targetTech;
			if (targetTech != null)
			{
				ResearchSyncer.RequestCancelResearch(targetTech.Id);
				ONI_Together.DebugTools.DebugConsole.Log($"[Client] Requested research cancel: {targetTech.Id}");
			}

			return false;
		}
	}
}
