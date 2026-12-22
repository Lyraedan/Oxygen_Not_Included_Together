using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
	[HarmonyPatch(typeof(Research))]
	public static class ResearchPatch
	{
		[HarmonyPatch(nameof(Research.OnPrefabInit))]
		[HarmonyPostfix]
		public static void OnPrefabInit_Postfix(Research __instance)
		{
			if (__instance == null)
				return;
			if (!__instance.TryGetComponent<ResearchSyncer>(out _))
				__instance.gameObject.AddComponent<ResearchSyncer>();
		}

		[HarmonyPatch(nameof(Research.SetActiveResearch))]
		[HarmonyPostfix]
		public static void SetActiveResearch_Postfix()
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsHost)
				return;

			ResearchSyncer.MarkStateDirty();
		}

		[HarmonyPatch(nameof(Research.AddResearchPoints))]
		[HarmonyPostfix]
		public static void AddResearchPoints_Postfix()
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsHost)
				return;

			ResearchSyncer.MarkProgressDirty();
		}
	}

	[HarmonyPatch(typeof(TechInstance), nameof(TechInstance.UnlockPOITech))]
	public static class ResearchPoiUnlockPatch
	{
		[HarmonyPostfix]
		public static void Postfix()
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsHost)
				return;

			ResearchSyncer.MarkStateDirty();
		}
	}
}
