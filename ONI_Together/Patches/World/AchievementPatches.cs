using HarmonyLib;
using ONI_Together.Networking;

namespace ONI_Together.Patches.World
{
	// Clients judged the colony by their own half-empty statistics. Pure bullshit numbers,
	// and we all just lived with that crap instead of fixing it ages ago.
	[HarmonyPatch(typeof(ColonyAchievementStatus), nameof(ColonyAchievementStatus.UpdateAchievement))]
	public static class ColonyAchievementStatus_UpdateAchievement_Patch
	{
		public static bool Prefix() => !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient;
	}
}
