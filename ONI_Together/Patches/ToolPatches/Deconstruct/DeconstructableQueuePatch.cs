using ONI_Together.Networking.OxySync.Building;
using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.Packets.Tools;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Deconstruct
{
	[HarmonyPatch(typeof(Deconstructable), nameof(Deconstructable.QueueDeconstruction), new System.Type[] { typeof(bool) })]
	public static class DeconstructableQueuePatch
	{
		public static void Postfix(Deconstructable __instance, bool userTriggered)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || BuildingLifecycleSyncer.IsApplyingLifecycle)
				return;
			if (__instance == null || __instance.gameObject == null)
				return;

			BuildingLifecycleSyncer.NotifyObjectChanged(__instance.gameObject);

			if (!MultiplayerSession.IsClient || !userTriggered || DragToolPacket.ProcessingIncoming)
				return;
			if (BuildingLifecycleApplier.TryGetKey(__instance.gameObject, out var key))
				BuildingLifecycleSyncer.RequestQueueDeconstruct(key);
		}
	}
}
