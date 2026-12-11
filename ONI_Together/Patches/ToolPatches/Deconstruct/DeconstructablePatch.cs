using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.Tools.Deconstruct;
using ONI_Together.Networking.Rockets;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.ToolPatches.Deconstruct
{
	[HarmonyPatch(typeof(Deconstructable), "OnCompleteWork")]
	public static class DeconstructablePatch
	{
		// buildings whose removal went out from here; their BuildingComplete.OnCleanUp sends nothing more
		private static readonly HashSet<int> sent = new HashSet<int>();

		public static bool Prefix(Deconstructable __instance)
		{
			using var _ = Profiler.Scope();

			// a rocket module completes the work again from its own cleanup (ReorderableBuilding.RemoveModule):
			// the host has sent it already, and on clients there is nothing left to do
			if (__instance.HasBeenDestroyed)
				return !MultiplayerSession.IsClient;

			if (!MultiplayerSession.IsHost || !MultiplayerSession.InActiveSession)
				return true;

			int cell = __instance.NaturalBuildingCell();
			int objectLayer = (int) ObjectLayer.Building;
			if (__instance.TryGetComponent<Building>(out var building))
			{
				objectLayer = (int) building.Def.ObjectLayer;
			}
            else if (__instance.TryGetComponent<OccupyArea>(out var area) && area.objectLayers.Any())
            {
                objectLayer = (int)area.objectLayers.FirstOrDefault();
            }
            else if (__instance.TryGetComponent<MoverLayerOccupier>(out var occupier) && occupier.objectLayers.Any())
            {
                objectLayer = (int)occupier.objectLayers.FirstOrDefault();
            }

            // a base-game rocket seat's dupe comes out first, while the clients still have the module
            if (__instance.TryGetComponent<RocketSeatSyncer>(out var seat))
                seat.HostDeconstructed();

            var packet = new DeconstructCompletePacket { Cell = cell, ObjectLayer = objectLayer, NetId = __instance.GetNetId() };
            PacketSender.SendToAllClients(packet);
            if (__instance.GetComponent<BuildingComplete>() != null)
                sent.Add(__instance.gameObject.GetInstanceID());

			DebugConsole.Log($"[DeconstructComplete] Host sent DeconstructCompletePacket for cell {cell}");
			return true;
		}

		// true once for a building whose removal this patch has sent
		public static bool ClearSent(GameObject go)
		{
			return sent.Remove(go.GetInstanceID());
		}
	}

	/// <summary>
	/// ReorderableBuilding.ConvertModule drops the old module's materials (ForceDestroyAndGetMaterials). The
	/// host's drops reach the clients as spawns, so a client that replays the change drops none of its own.
	/// </summary>
	[HarmonyPatch(typeof(Deconstructable), nameof(Deconstructable.SpawnItemsFromConstruction), typeof(float), typeof(byte), typeof(int), typeof(WorkerBase))]
	public static class Deconstructable_SpawnItemsFromConstruction_Patch
	{
		public static bool Prefix(ref List<GameObject> __result)
		{
			if (!MultiplayerSession.IsClient || !RocketModuleOps.Replaying)
				return true;
			__result = new List<GameObject>();
			return false;
		}
	}
}
