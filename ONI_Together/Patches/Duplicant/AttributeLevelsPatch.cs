using HarmonyLib;
using Klei.AI;
using ONI_Together.Networking;
using Shared.Profiling;

namespace ONI_Together.Patches.Duplicant
{
	// Clients still move duplicants around, which trains Athletics. Levels come from the host.
	[HarmonyPatch(typeof(AttributeLevels), nameof(AttributeLevels.AddExperience))]
	public static class AttributeLevels_AddExperience_Patch
	{
		public static bool Prefix(ref bool __result)
		{
			using var _ = Profiler.Scope();
			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
				return true;
			__result = false;
			return false;
		}
	}
}
