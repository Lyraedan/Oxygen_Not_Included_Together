using ONI_Together.Networking.OxySync.Building;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Cancel
{
	// The client cancel command is issued from the Cancellable.OnCancel guard so the local
	// object is not deleted before host confirmation. On the host, mark the lifecycle dirty.
	[HarmonyPatch(typeof(Constructable), "OnCancel")]
	public static class ConstructableCancelPatch
	{
		public static void Postfix(Constructable __instance)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsHost)
				return;
			if (__instance != null)
				BuildingLifecycleSyncer.NotifyObjectChanged(__instance.gameObject);
		}
	}
}
