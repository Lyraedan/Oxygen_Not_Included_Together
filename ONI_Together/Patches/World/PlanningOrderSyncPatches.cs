using HarmonyLib;
using ONI_Together.Networking.OxySync.Orders;
using ONI_Together.Networking.Orders;
using Shared.Profiling;
using System;

namespace ONI_Together.Patches.World
{
	internal static class PlanningOrderHooks
	{
		public static void Changed(KMonoBehaviour component)
		{
			using var _ = Profiler.Scope();
			if (component == null)
				return;
			PlanningOrderSyncer.NotifyOrderChanged(component.gameObject, component);
		}

		public static void Removed(UnityEngine.GameObject go, PlanningOrderKind kind)
		{
			using var _ = Profiler.Scope();
			PlanningOrderSyncer.NotifyOrderRemoved(go, kind);
		}
	}

	[HarmonyPatch(typeof(Diggable), nameof(Diggable.OnSpawn))]
	public static class PlanningOrder_DiggableSpawnPatch
	{
		public static void Postfix(Diggable __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(Diggable), nameof(Diggable.OnCleanUp))]
	public static class PlanningOrder_DiggableCleanupPatch
	{
		public static void Postfix(Diggable __instance) => PlanningOrderHooks.Removed(__instance != null ? __instance.gameObject : null, PlanningOrderKind.Dig);
	}

	[HarmonyPatch(typeof(Diggable), nameof(Diggable.SetDigTypeFlags))]
	public static class PlanningOrder_DiggableFlagsPatch
	{
		public static void Postfix(Diggable __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(Moppable), nameof(Moppable.OnSpawn))]
	public static class PlanningOrder_MoppableSpawnPatch
	{
		public static void Postfix(Moppable __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(Moppable), nameof(Moppable.OnCleanUp))]
	public static class PlanningOrder_MoppableCleanupPatch
	{
		public static void Postfix(Moppable __instance) => PlanningOrderHooks.Removed(__instance != null ? __instance.gameObject : null, PlanningOrderKind.Mop);
	}

	[HarmonyPatch(typeof(Clearable), nameof(Clearable.MarkForClear))]
	public static class PlanningOrder_ClearableMarkPatch
	{
		public static void Postfix(Clearable __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(Clearable), nameof(Clearable.CancelClearing))]
	public static class PlanningOrder_ClearableCancelPatch
	{
		public static void Postfix(Clearable __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(Clearable), nameof(Clearable.OnCleanUp))]
	public static class PlanningOrder_ClearableCleanupPatch
	{
		public static void Postfix(Clearable __instance) => PlanningOrderHooks.Removed(__instance != null ? __instance.gameObject : null, PlanningOrderKind.Clear);
	}

	[HarmonyPatch(typeof(Disinfectable), nameof(Disinfectable.MarkForDisinfect))]
	public static class PlanningOrder_DisinfectableMarkPatch
	{
		public static void Postfix(Disinfectable __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(Disinfectable), nameof(Disinfectable.CancelDisinfection))]
	public static class PlanningOrder_DisinfectableCancelPatch
	{
		public static void Postfix(Disinfectable __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(Disinfectable), nameof(Disinfectable.OnCompleteWork))]
	public static class PlanningOrder_DisinfectableCompletePatch
	{
		public static void Postfix(Disinfectable __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(HarvestDesignatable), nameof(HarvestDesignatable.SetHarvestWhenReady))]
	public static class PlanningOrder_HarvestSetPatch
	{
		public static void Postfix(HarvestDesignatable __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(HarvestDesignatable), nameof(HarvestDesignatable.MarkForHarvest))]
	public static class PlanningOrder_HarvestMarkPatch
	{
		public static void Postfix(HarvestDesignatable __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(HarvestDesignatable), nameof(HarvestDesignatable.OnCleanUp))]
	public static class PlanningOrder_HarvestCleanupPatch
	{
		public static void Postfix(HarvestDesignatable __instance) => PlanningOrderHooks.Removed(__instance != null ? __instance.gameObject : null, PlanningOrderKind.Harvest);
	}

	[HarmonyPatch(typeof(EmptyConduitWorkable), nameof(EmptyConduitWorkable.MarkForEmptying))]
	public static class PlanningOrder_EmptyLiquidMarkPatch
	{
		public static void Postfix(EmptyConduitWorkable __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(EmptyConduitWorkable), nameof(EmptyConduitWorkable.CancelEmptying))]
	public static class PlanningOrder_EmptyLiquidCancelPatch
	{
		public static void Postfix(EmptyConduitWorkable __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(EmptyConduitWorkable), nameof(EmptyConduitWorkable.OnWorkTick))]
	public static class PlanningOrder_EmptyLiquidCompletePatch
	{
		public static void Postfix(EmptyConduitWorkable __instance, bool __result)
		{
			if (__result)
				PlanningOrderHooks.Changed(__instance);
		}
	}

	[HarmonyPatch(typeof(EmptyConduitWorkable), nameof(EmptyConduitWorkable.OnCleanUp))]
	public static class PlanningOrder_EmptyLiquidCleanupPatch
	{
		public static void Postfix(EmptyConduitWorkable __instance) => PlanningOrderHooks.Removed(__instance != null ? __instance.gameObject : null, PlanningOrderKind.EmptyPipe);
	}

	[HarmonyPatch(typeof(EmptySolidConduitWorkable), nameof(EmptySolidConduitWorkable.MarkForEmptying))]
	public static class PlanningOrder_EmptySolidMarkPatch
	{
		public static void Postfix(EmptySolidConduitWorkable __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(EmptySolidConduitWorkable), nameof(EmptySolidConduitWorkable.CancelEmptying))]
	public static class PlanningOrder_EmptySolidCancelPatch
	{
		public static void Postfix(EmptySolidConduitWorkable __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(EmptySolidConduitWorkable), nameof(EmptySolidConduitWorkable.OnWorkTick))]
	public static class PlanningOrder_EmptySolidCompletePatch
	{
		public static void Postfix(EmptySolidConduitWorkable __instance, bool __result)
		{
			if (__result)
				PlanningOrderHooks.Changed(__instance);
		}
	}

	[HarmonyPatch(typeof(EmptySolidConduitWorkable), nameof(EmptySolidConduitWorkable.OnCleanUp))]
	public static class PlanningOrder_EmptySolidCleanupPatch
	{
		public static void Postfix(EmptySolidConduitWorkable __instance) => PlanningOrderHooks.Removed(__instance != null ? __instance.gameObject : null, PlanningOrderKind.EmptyPipe);
	}

	[HarmonyPatch(typeof(Deconstructable), nameof(Deconstructable.QueueDeconstruction), new[] { typeof(bool) })]
	public static class PlanningOrder_DeconstructQueuePatch
	{
		public static void Postfix(Deconstructable __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(Deconstructable), nameof(Deconstructable.CancelDeconstruction))]
	public static class PlanningOrder_DeconstructCancelPatch
	{
		public static void Postfix(Deconstructable __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(Deconstructable), nameof(Deconstructable.OnCompleteWork))]
	public static class PlanningOrder_DeconstructCompletePatch
	{
		public static void Postfix(Deconstructable __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(FactionAlignment), nameof(FactionAlignment.SetPlayerTargeted))]
	public static class PlanningOrder_AttackPatch
	{
		public static void Postfix(FactionAlignment __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(Capturable), nameof(Capturable.MarkForCapture), new[] { typeof(bool), typeof(PrioritySetting), typeof(bool) })]
	public static class PlanningOrder_CapturePatch
	{
		public static void Postfix(Capturable __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(Capturable), nameof(Capturable.OnCleanUp))]
	public static class PlanningOrder_CaptureCleanupPatch
	{
		public static void Postfix(Capturable __instance) => PlanningOrderHooks.Removed(__instance != null ? __instance.gameObject : null, PlanningOrderKind.Capture);
	}

	[HarmonyPatch(typeof(Prioritizable), nameof(Prioritizable.AddRef), new Type[0])]
	public static class PlanningOrder_PriorityAddRefPatch
	{
		public static void Postfix(Prioritizable __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(Prioritizable), nameof(Prioritizable.RemoveRef), new Type[0])]
	public static class PlanningOrder_PriorityRemoveRefPatch
	{
		public static void Postfix(Prioritizable __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(Constructable), nameof(Constructable.OnSpawn))]
	public static class PlanningOrder_ConstructSpawnPatch
	{
		public static void Postfix(Constructable __instance) => PlanningOrderHooks.Changed(__instance);
	}

	[HarmonyPatch(typeof(Constructable), nameof(Constructable.OnCleanUp))]
	public static class PlanningOrder_ConstructCleanupPatch
	{
		public static void Postfix(Constructable __instance) => PlanningOrderHooks.Removed(__instance != null ? __instance.gameObject : null, PlanningOrderKind.Construct);
	}

	[HarmonyPatch(typeof(PlanningOrderOwner), nameof(PlanningOrderOwner.SetOwner))]
	public static class PlanningOrder_OwnerSetPatch
	{
		public static void Postfix(PlanningOrderOwner __instance) => PlanningOrderHooks.Changed(__instance);
	}
}
