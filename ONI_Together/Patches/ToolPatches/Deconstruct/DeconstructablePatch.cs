using ONI_Together.Networking.OxySync.Building;
using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.Packets.Tools.Deconstruct;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Deconstruct
{
	[HarmonyPatch(typeof(Deconstructable), "OnCompleteWork")]
	public static class DeconstructablePatch
	{
		public static void Prefix(Deconstructable __instance)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.IsHost || !MultiplayerSession.InActiveSession)
				return;

			if (__instance != null && __instance.GetComponent<Building>() != null)
			{
				BuildingLifecycleSyncer.NotifyObjectChanged(__instance.gameObject);
				return;
			}
			if (__instance == null)
				return;

			int cell = __instance.NaturalBuildingCell();
			int objectLayer = (int)ObjectLayer.Building;
			if (__instance.TryGetComponent<OccupyArea>(out var area) && area.objectLayers != null && area.objectLayers.Length > 0)
				objectLayer = (int)area.objectLayers[0];
			else if (__instance.TryGetComponent<MoverLayerOccupier>(out var occupier) && occupier.objectLayers != null && occupier.objectLayers.Length > 0)
				objectLayer = (int)occupier.objectLayers[0];

			PacketSender.SendToAllClients(new DeconstructCompletePacket { Cell = cell, ObjectLayer = objectLayer });
		}
	}
}
