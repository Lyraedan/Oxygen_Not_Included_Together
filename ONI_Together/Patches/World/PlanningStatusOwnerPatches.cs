using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Building;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.OxySync.Orders;
using ONI_Together.Networking.Orders;
using ONI_Together.Networking.Packets.Tools;
using ONI_Together.Networking.Packets.Tools.Attack;
using ONI_Together.Networking.Packets.Tools.Capture;
using ONI_Together.Networking.Packets.Tools.Clear;
using ONI_Together.Networking.Packets.Tools.Disinfect;
using ONI_Together.Networking.Packets.Tools.Harvest;
using ONI_Together.Networking.Packets.World;
using Shared.Profiling;
using System;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	internal static class PlanningStatusActionScope
	{
		public static bool TryPushLocal()
		{
			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.LocalUserID.IsValid())
				return false;
			if (PlanningOrderSyncer.IsApplyingOrders)
				return false;
			if (PlanningOrderOwnership.HasPlacementContext)
				return false;
			PlanningOrderOwnership.PushLocalPlacement();
			return true;
		}

		public static void Pop(bool pushed)
		{
			if (pushed)
				PlanningOrderOwnership.PopPlacement();
		}
	}

	[HarmonyPatch(typeof(SaveGame), nameof(SaveGame.OnPrefabInit))]
	public static class SaveGame_PlanningStatusOwnerSavePatch
	{
		public static void Postfix(SaveGame __instance)
		{
			if (__instance != null && __instance.gameObject != null)
				__instance.gameObject.AddOrGet<PlanningStatusOwnerSave>();
		}
	}

	[HarmonyPatch(typeof(Game), nameof(Game.OnSpawn))]
	public static class Game_PlanningStatusOwnerRefreshPatch
	{
		public static void Postfix()
		{
			PlanningStatusOwners.RefreshAllLoaded();
		}
	}

	[HarmonyPatch(typeof(StatusItemGroup), nameof(StatusItemGroup.AddStatusItem))]
	public static class StatusItemGroup_PlanningStatusOwnerPatch
	{
		public static void Prefix(StatusItemGroup __instance, StatusItem item)
		{
			using var _ = Profiler.Scope();
			PlanningStatusOwners.TryRecordFromContext(__instance, item);
		}
	}

	[HarmonyPatch(typeof(StatusItemRenderer.Entry), nameof(StatusItemRenderer.Entry.Render))]
	public static class StatusItemRendererEntry_PlanningStatusBackgroundPatch
	{
		public static void Prefix(StatusItemRenderer.Entry __instance, out bool __state)
		{
			__state = __instance.dirty;
		}

		public static void Postfix(StatusItemRenderer.Entry __instance, StatusItemRenderer renderer, bool __state)
		{
			if (!__state || renderer == null || __instance.mesh == null)
				return;
			if (__instance.statusItems == null || __instance.transform == null)
				return;
			Color32[] colors = __instance.mesh.colors32;
			if (colors == null || colors.Length < 16)
				return;

			Color32 old = colors[12];
			Color32 neutral = renderer.neutralColor;
			if (old.r != neutral.r || old.g != neutral.g || old.b != neutral.b)
				return;

			for (int i = 0; i < __instance.statusItems.Count; i++)
			{
				StatusItem item = __instance.statusItems[i];
				if (item == null)
					continue;
				if (!PlanningStatusOwners.TryGetVisual(__instance.transform, item.Id, out Color tint))
					continue;
				Color32 tinted = tint;
				tinted.a = old.a;
				for (int v = 12; v < 16; v++)
					colors[v] = tinted;
				int last = colors.Length - 4;
				Color32 tip = colors[last];
				if (tip.r == neutral.r && tip.g == neutral.g && tip.b == neutral.b)
				{
					for (int v = last; v < colors.Length; v++)
						colors[v] = tinted;
				}
				__instance.mesh.colors32 = colors;
				return;
			}
		}
	}

	[HarmonyPatch(typeof(ClearTool), "OnDragTool")]
	public static class ClearTool_PlanningStatusOwnerPatch
	{
		public static void Prefix(out bool __state)
		{
			__state = false;
			if (ClearPacket.ProcessingIncoming)
				return;
			__state = PlanningStatusActionScope.TryPushLocal();
		}

		public static Exception Finalizer(Exception __exception, bool __state)
		{
			PlanningStatusActionScope.Pop(__state);
			return __exception;
		}
	}

	[HarmonyPatch(typeof(DisinfectTool), "OnDragTool")]
	public static class DisinfectTool_PlanningStatusOwnerPatch
	{
		public static void Prefix(out bool __state)
		{
			__state = false;
			if (DisinfectPacket.ProcessingIncoming)
				return;
			__state = PlanningStatusActionScope.TryPushLocal();
		}

		public static Exception Finalizer(Exception __exception, bool __state)
		{
			PlanningStatusActionScope.Pop(__state);
			return __exception;
		}
	}

	[HarmonyPatch(typeof(HarvestTool), "OnDragTool")]
	public static class HarvestTool_PlanningStatusOwnerPatch
	{
		public static void Prefix(out bool __state)
		{
			__state = false;
			if (HarvestToolPacket.ProcessingIncoming)
				return;
			__state = PlanningStatusActionScope.TryPushLocal();
		}

		public static Exception Finalizer(Exception __exception, bool __state)
		{
			PlanningStatusActionScope.Pop(__state);
			return __exception;
		}
	}

	[HarmonyPatch(typeof(EmptyPipeTool), nameof(EmptyPipeTool.OnDragTool))]
	public static class EmptyPipeTool_PlanningStatusOwnerPatch
	{
		public static void Prefix(out bool __state)
		{
			__state = false;
			if (EmptyPipePacket.ProcessingIncoming)
				return;
			__state = PlanningStatusActionScope.TryPushLocal();
		}

		public static Exception Finalizer(Exception __exception, bool __state)
		{
			PlanningStatusActionScope.Pop(__state);
			return __exception;
		}
	}

	[HarmonyPatch(typeof(DeconstructTool), nameof(DeconstructTool.OnDragTool))]
	public static class DeconstructTool_PlanningStatusOwnerPatch
	{
		public static void Prefix(out bool __state)
		{
			__state = false;
			if (DragToolPacket.ProcessingIncoming || BuildingLifecycleSyncer.IsApplyingLifecycle)
				return;
			__state = PlanningStatusActionScope.TryPushLocal();
		}

		public static Exception Finalizer(Exception __exception, bool __state)
		{
			PlanningStatusActionScope.Pop(__state);
			return __exception;
		}
	}

	[HarmonyPatch(typeof(AttackTool), nameof(AttackTool.OnDragComplete))]
	public static class AttackTool_PlanningStatusOwnerPatch
	{
		public static void Prefix(out bool __state)
		{
			__state = false;
			if (AttackToolPacket.ProcessingIncoming)
				return;
			__state = PlanningStatusActionScope.TryPushLocal();
		}

		public static Exception Finalizer(Exception __exception, bool __state)
		{
			PlanningStatusActionScope.Pop(__state);
			return __exception;
		}
	}

	[HarmonyPatch(typeof(CaptureTool), nameof(CaptureTool.OnDragComplete))]
	public static class CaptureTool_PlanningStatusOwnerPatch
	{
		public static void Prefix(out bool __state)
		{
			__state = false;
			if (CaptureToolPacket.ProcessingIncoming)
				return;
			__state = PlanningStatusActionScope.TryPushLocal();
		}

		public static Exception Finalizer(Exception __exception, bool __state)
		{
			PlanningStatusActionScope.Pop(__state);
			return __exception;
		}
	}

	[HarmonyPatch(typeof(Clearable), nameof(Clearable.MarkForClear))]
	public static class Clearable_PlanningStatusOwnerPatch
	{
		public static void Prefix(bool restoringFromSave, out bool __state)
		{
			__state = false;
			if (restoringFromSave || ClearableActionPacket.ProcessingIncoming || ClearPacket.ProcessingIncoming)
				return;
			__state = PlanningStatusActionScope.TryPushLocal();
		}

		public static Exception Finalizer(Exception __exception, bool __state)
		{
			PlanningStatusActionScope.Pop(__state);
			return __exception;
		}
	}

	[HarmonyPatch(typeof(FactionAlignment), nameof(FactionAlignment.SetPlayerTargeted))]
	public static class FactionAlignment_PlanningStatusOwnerPatch
	{
		public static void Prefix(bool state, out bool __state)
		{
			__state = false;
			if (!state || AttackToolPacket.ProcessingIncoming)
				return;
			__state = PlanningStatusActionScope.TryPushLocal();
		}

		public static Exception Finalizer(Exception __exception, bool __state)
		{
			PlanningStatusActionScope.Pop(__state);
			return __exception;
		}
	}

	[HarmonyPatch(typeof(Capturable), nameof(Capturable.MarkForCapture), new[] { typeof(bool) })]
	public static class Capturable_PlanningStatusOwnerPatch
	{
		public static void Prefix(bool mark, out bool __state)
		{
			__state = false;
			if (!mark || CaptureToolPacket.ProcessingIncoming)
				return;
			__state = PlanningStatusActionScope.TryPushLocal();
		}

		public static Exception Finalizer(Exception __exception, bool __state)
		{
			PlanningStatusActionScope.Pop(__state);
			return __exception;
		}
	}

	[HarmonyPatch(typeof(Disinfectable), nameof(Disinfectable.MarkForDisinfect))]
	public static class Disinfectable_PlanningStatusOwnerPatch
	{
		public static void Prefix(out bool __state)
		{
			__state = false;
			if (DisinfectPacket.ProcessingIncoming)
				return;
			__state = PlanningStatusActionScope.TryPushLocal();
		}

		public static Exception Finalizer(Exception __exception, bool __state)
		{
			PlanningStatusActionScope.Pop(__state);
			return __exception;
		}
	}

	[HarmonyPatch(typeof(HarvestDesignatable), "OnClickHarvestWhenReady")]
	public static class HarvestDesignatable_PlanningStatusOwnerPatch
	{
		public static void Prefix(out bool __state)
		{
			__state = false;
			if (PlantSyncer.IsApplyingState || PlantLifecycleSyncer.IsApplyingState)
				return;
			__state = PlanningStatusActionScope.TryPushLocal();
		}

		public static Exception Finalizer(Exception __exception, bool __state)
		{
			PlanningStatusActionScope.Pop(__state);
			return __exception;
		}
	}

	[HarmonyPatch(typeof(Uprootable), nameof(Uprootable.MarkForUproot))]
	public static class Uprootable_PlanningStatusOwnerPatch
	{
		public static void Prefix(out bool __state)
		{
			__state = false;
			if (PlantSyncer.IsApplyingState || PlantLifecycleSyncer.IsApplyingState || BuildingConfigPacket.IsApplyingPacket)
				return;
			__state = PlanningStatusActionScope.TryPushLocal();
		}

		public static Exception Finalizer(Exception __exception, bool __state)
		{
			PlanningStatusActionScope.Pop(__state);
			return __exception;
		}
	}

	[HarmonyPatch(typeof(Deconstructable), nameof(Deconstructable.QueueDeconstruction), new[] { typeof(bool) })]
	public static class Deconstructable_PlanningStatusOwnerPatch
	{
		public static void Prefix(bool userTriggered, out bool __state)
		{
			__state = false;
			if (!userTriggered || DragToolPacket.ProcessingIncoming || BuildingLifecycleSyncer.IsApplyingLifecycle)
				return;
			__state = PlanningStatusActionScope.TryPushLocal();
		}

		public static Exception Finalizer(Exception __exception, bool __state)
		{
			PlanningStatusActionScope.Pop(__state);
			return __exception;
		}
	}
}
