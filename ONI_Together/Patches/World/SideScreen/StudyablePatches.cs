using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	[HarmonyPatch(typeof(Studyable), nameof(Studyable.OnSpawn))]
	public static class Studyable_OnSpawn_Patch
	{
		public static void Postfix(Studyable __instance)
		{
			using var _ = Profiler.Scope();
			__instance.gameObject.AddOrGet<StudyableSyncer>();
		}
	}

	[HarmonyPatch(typeof(Studyable), nameof(Studyable.OnSidescreenButtonPressed))]
	public static class Studyable_OnSidescreenButtonPressed_Patch
	{
		public static bool Prefix(Studyable __instance)
		{
			using var _ = Profiler.Scope();
			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
				return true;
			if (__instance.TryGetComponent<StudyableSyncer>(out var syncer))
				syncer.RequestToggle();
			return false;
		}
	}
}
