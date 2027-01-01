using HarmonyLib;
using Klei.AI;
using ONI_Together.Networking;
using Shared.Profiling;

namespace ONI_Together.Patches.Duplicant
{
	// AttributeLevels.AddExperience (Klei.AI/AttributeLevels.cs) is called by client movement and work.
	// Attribute totals are host-authoritative via VitalStatsSyncer, so clients must not train locally.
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
