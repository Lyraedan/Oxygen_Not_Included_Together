using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
	[HarmonyPatch(typeof(SimMessages), nameof(SimMessages.Dig))]
	public static class SimMessagesDigPatch
	{
		[HarmonyPrefix]
		public static void Prefix(int gameCell)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.IsHost || !Grid.IsValidCell(gameCell))
				return;

			WorldTileLifecycleSyncer.NotifyCellMutation(gameCell);
		}
	}
}
