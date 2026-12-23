using ONI_Together.Networking.OxySync.Building;
using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.Packets.Tools;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Deconstruct
{
	[HarmonyPatch(typeof(Deconstructable), nameof(Deconstructable.CancelDeconstruction))]
	public static class DeconstructableCancelPatch
	{
		public static void Postfix(Deconstructable __instance)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || BuildingLifecycleSyncer.IsApplyingLifecycle)
				return;
			if (__instance == null || __instance.gameObject == null)
				return;

			BuildingLifecycleSyncer.NotifyObjectChanged(__instance.gameObject);

			if (!MultiplayerSession.IsClient || DragToolPacket.ProcessingIncoming)
				return;
			if (BuildingLifecycleApplier.TryGetKey(__instance.gameObject, out var key))
				BuildingLifecycleSyncer.RequestCancelDeconstruct(key);
		}
	}
}
