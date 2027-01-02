using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Building;
using ONI_Together.Networking.Orders;
using ONI_Together.Networking.Packets.Tools.Build;
using Shared.Profiling;
using System;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	internal static class PlanningOrderPrefabComponent
	{
		public static void Ensure(GameObject go)
		{
			if (go == null)
				return;
			go.AddOrGet<PlanningOrderOwner>();
		}
	}

	[HarmonyPatch(typeof(Diggable), nameof(Diggable.OnPrefabInit))]
	public static class Diggable_PlanningOrderPrefabPatch
	{
		public static void Postfix(Diggable __instance) => PlanningOrderPrefabComponent.Ensure(__instance != null ? __instance.gameObject : null);
	}

	[HarmonyPatch(typeof(Diggable), nameof(Diggable.OnSpawn))]
	public static class Diggable_PlanningOrderSpawnPatch
	{
		public static void Postfix(Diggable __instance) => PlanningOrderOwner.RefreshIfPresent(__instance != null ? __instance.gameObject : null);
	}

	[HarmonyPatch(typeof(Diggable), nameof(Diggable.UpdateColor))]
	public static class Diggable_PlanningOrderColorPatch
	{
		public static void Postfix(Diggable __instance) => PlanningOrderOwner.RefreshIfPresent(__instance != null ? __instance.gameObject : null);
	}

	[HarmonyPatch(typeof(Moppable), nameof(Moppable.OnPrefabInit))]
	public static class Moppable_PlanningOrderPrefabPatch
	{
		public static void Postfix(Moppable __instance) => PlanningOrderPrefabComponent.Ensure(__instance != null ? __instance.gameObject : null);
	}

	[HarmonyPatch(typeof(Moppable), nameof(Moppable.OnSpawn))]
	public static class Moppable_PlanningOrderSpawnPatch
	{
		public static void Postfix(Moppable __instance) => PlanningOrderOwner.RefreshIfPresent(__instance != null ? __instance.gameObject : null);
	}

	[HarmonyPatch(typeof(Moppable), nameof(Moppable.OnReachableChanged))]
	public static class Moppable_PlanningOrderReachablePatch
	{
		public static void Postfix(Moppable __instance) => PlanningOrderOwner.RefreshIfPresent(__instance != null ? __instance.gameObject : null);
	}

	[HarmonyPatch(typeof(Constructable), nameof(Constructable.OnPrefabInit))]
	public static class Constructable_PlanningOrderPrefabPatch
	{
		public static void Postfix(Constructable __instance) => PlanningOrderPrefabComponent.Ensure(__instance != null ? __instance.gameObject : null);
	}


	// BuildingDef.Instantiate creates the actual Constructable ghost synchronously inside TryPlace/TryReplaceTile.
	// Unity Start (and therefore Constructable.OnSpawn) can run after the placement call has returned, so attach
	// here while the placement context is still on the stack.
	[HarmonyPatch(typeof(BuildingDef), nameof(BuildingDef.Instantiate))]
	public static class BuildingDef_PlanningOrderInstantiatePatch
	{
		public static void Postfix(GameObject __result)
		{
			using var _ = Profiler.Scope();

			if (__result == null || !MultiplayerSession.InActiveSession || BuildingLifecycleSyncer.IsApplyingLifecycle)
				return;

			if (PlanningOrderOwnership.TryGetPlacementOwner(out ulong ownerId, out Color color))
				PlanningOrderOwnership.Attach(__result, ownerId, color, onlyIfMissing: true);
		}
	}

	[HarmonyPatch(typeof(Constructable), nameof(Constructable.OnSpawn))]
	public static class Constructable_PlanningOrderSpawnPatch
	{
		public static void Prefix(Constructable __instance)
		{
			using var _ = Profiler.Scope();

			if (__instance == null || !MultiplayerSession.InActiveSession || BuildingLifecycleSyncer.IsApplyingLifecycle)
				return;
			PlanningOrderOwnership.AttachFromPlacementContext(__instance.gameObject);
		}

		public static void Postfix(Constructable __instance)
		{
			using var _ = Profiler.Scope();

			if (__instance != null
				&& __instance.TryGetComponent(out PlanningOrderOwner owner)
				&& owner != null && owner.HasOwner)
				owner.RefreshAfterSpawn();
		}
	}

	[HarmonyPatch(typeof(Constructable), nameof(Constructable.OnReachableChanged))]
	public static class Constructable_PlanningOrderReachablePatch
	{
		public static void Postfix(Constructable __instance) => PlanningOrderOwner.RefreshIfPresent(__instance != null ? __instance.gameObject : null);
	}

	// Local tool placement creates Constructables inside these calls. Carry the local player through
	// the call so those newly spawned ghosts are attributed before the OxySync lifecycle records them.
	[HarmonyPatch(typeof(BuildTool), nameof(BuildTool.TryBuild))]
	public static class BuildTool_LocalPlanningOwnerPatch
	{
		public static void Prefix(out bool __state)
		{
			__state = false;
			if (!MultiplayerSession.InActiveSession || BuildingLifecycleSyncer.IsApplyingLifecycle
				|| PlanningOrderOwnership.HasPlacementContext || !MultiplayerSession.LocalUserID.IsValid())
				return;

			PlanningOrderOwnership.PushLocalPlacement();
			__state = true;
		}

		public static Exception Finalizer(Exception __exception, bool __state)
		{
			if (__state)
				PlanningOrderOwnership.PopPlacement();
			return __exception;
		}
	}

	[HarmonyPatch(typeof(BaseUtilityBuildTool), nameof(BaseUtilityBuildTool.BuildPath))]
	public static class UtilityBuildTool_LocalPlanningOwnerPatch
	{
		public static void Prefix(out bool __state)
		{
			__state = false;
			if (!MultiplayerSession.InActiveSession || BuildingLifecycleSyncer.IsApplyingLifecycle
				|| UtilityBuildPacket.ProcessingIncoming || PlanningOrderOwnership.HasPlacementContext
				|| !MultiplayerSession.LocalUserID.IsValid())
				return;

			PlanningOrderOwnership.PushLocalPlacement();
			__state = true;
		}

		public static Exception Finalizer(Exception __exception, bool __state)
		{
			if (__state)
				PlanningOrderOwnership.PopPlacement();
			return __exception;
		}
	}
}
