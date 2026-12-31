using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.Tools;
using ONI_Together.Networking.Rockets;
using System.Collections.Generic;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	/// <summary>
	/// Rocket modules leave the building reconciliation alone (BuildingLifecycleApplier.TryGetKey): it names a
	/// building by its cell, and modules move. What happens to one goes through its rocket's syncer by NetId.
	/// </summary>
	internal static class RocketModuleLifecyclePatches
	{
		private static bool IsModule(Component building) => building != null && building.TryGetComponent<RocketModuleCluster>(out _);

		/// <summary>
		/// Another player's cancel drag names a cell, and the modules may have moved into it since. That player's
		/// game sent the order by NetId too, so the drag leaves modules alone.
		/// </summary>
		private static bool IsRemoteDrag(Component building) => DragToolPacket.ProcessingIncoming && IsModule(building);

		[HarmonyPatch(typeof(Deconstructable), nameof(Deconstructable.QueueDeconstruction), typeof(bool))]
		public static class Deconstructable_QueueDeconstruction_Patch
		{
			public static void Postfix(Deconstructable __instance, bool userTriggered)
			{
				if (IsModule(__instance) && (MultiplayerSession.IsClient ? userTriggered : __instance.IsMarkedForDeconstruction()))
					RocketModuleOps.OnModuleOrder(__instance, RocketModuleOrder.Deconstruct);
			}
		}

		[HarmonyPatch(typeof(Deconstructable), nameof(Deconstructable.CancelDeconstruction))]
		public static class Deconstructable_CancelDeconstruction_Patch
		{
			public static bool Prefix(Deconstructable __instance, out bool __state)
			{
				bool skip = IsRemoteDrag(__instance);
				__state = !skip && __instance.IsMarkedForDeconstruction();
				return !skip;
			}

			public static void Postfix(Deconstructable __instance, bool __state)
			{
				// on a client, one the game made itself (SetAllowDeconstruction(false), a module that moves) is no order
				if (__state && IsModule(__instance) && (!MultiplayerSession.IsClient || __instance.allowDeconstruction))
					RocketModuleOps.OnModuleOrder(__instance, RocketModuleOrder.CancelDeconstruct);
			}
		}

		[HarmonyPatch(typeof(Constructable), nameof(Constructable.OnCancel))]
		public static class Constructable_OnCancel_Patch
		{
			public static bool Prefix(Constructable __instance) => !IsRemoteDrag(__instance);

			public static void Postfix(Constructable __instance)
			{
				if (IsModule(__instance) && !DragToolPacket.ProcessingIncoming)
					RocketModuleOps.OnModuleOrder(__instance, RocketModuleOrder.CancelBuild);
			}
		}

		[HarmonyPatch(typeof(ReorderableBuilding), nameof(ReorderableBuilding.OnCancel))]
		public static class ReorderableBuilding_OnCancel_Patch
		{
			public static bool Prefix(ReorderableBuilding __instance) => !IsRemoteDrag(__instance);
		}

		[HarmonyPatch(typeof(Deconstructable), nameof(Deconstructable.OnCompleteWork))]
		public static class Deconstructable_OnCompleteWork_Patch
		{
			public static bool Prefix(Deconstructable __instance)
			{
				if (!IsModule(__instance))
					return true;
				// a module completes the work again from its own cleanup (ReorderableBuilding.RemoveModule): the host
				// has sent it already, and on clients there is nothing left to do
				if (__instance.HasBeenDestroyed)
					return !MultiplayerSession.IsClient;
				RocketModuleOps.OnHostModuleRemoved(__instance);
				return true;
			}
		}

		/// <summary>Every other way a module goes: overheating, damage, sandbox delete.</summary>
		[HarmonyPatch(typeof(BuildingComplete), nameof(BuildingComplete.OnCleanUp))]
		public static class BuildingComplete_OnCleanUp_Patch
		{
			public static void Prefix(BuildingComplete __instance)
			{
				if (IsModule(__instance) && !App.IsExiting && !Game.IsQuitting() && !GameServerHardSync.IsHardSyncInProgress)
					RocketModuleOps.OnHostModuleRemoved(__instance);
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
}
