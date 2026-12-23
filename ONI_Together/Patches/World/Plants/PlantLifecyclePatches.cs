using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;
using System;
using UnityEngine;

namespace ONI_Together.Patches.World.Plants
{
	[HarmonyPatch]
	internal static class PlantLifecyclePatches
	{
		[HarmonyPatch(typeof(PlantablePlot), nameof(PlantablePlot.SpawnOccupyingObject))]
		private static class PlantablePlot_SpawnOccupyingObject_Patch
		{
			private static void Prefix()
			{
				using var _ = Profiler.Scope();
				PlantLifecycleSyncer.IsSpawningFromReceptacle = true;
			}

			private static void Finalizer(Exception __exception)
			{
				using var _ = Profiler.Scope();
				PlantLifecycleSyncer.IsSpawningFromReceptacle = false;
			}
		}

		[HarmonyPatch(typeof(SingleEntityReceptacle), nameof(SingleEntityReceptacle.OnDepositObject))]
		private static class SingleEntityReceptacle_OnDepositObject_Patch
		{
			private static void Postfix(SingleEntityReceptacle __instance)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.IsHost)
					return;
				if (PlantLifecycleSyncer.IsApplyingState)
					return;
				if (!(__instance is PlantablePlot plot) || plot == null)
					return;

				if (plot.TryGetComponent<PlantPlotSyncer>(out var plotSyncer) && plotSyncer != null)
					plotSyncer.NotifyHostOrderChanged();

				if (plot.Occupant == null)
					return;
				if (!plot.Occupant.TryGetComponent<Growing>(out var growing) || growing == null)
					return;

				PlantLifecycleSyncer.Instance?.NotifyHostPlantSpawned(growing, plot);
				if (!MultiplayerSession.IsHostInSession || !PlantLifecycleSyncer.CanBroadcast)
					return;

				PlantLifecycleSyncer.Instance?.BroadcastSpawn(growing, plot);
			}
		}

		[HarmonyPatch(typeof(PlantablePlot), nameof(PlantablePlot.RegisterWithPlant))]
		private static class PlantablePlot_RegisterWithPlant_Patch
		{
			private static void Postfix(PlantablePlot __instance, GameObject __0)
			{
				using var _ = Profiler.Scope();

				if (__instance == null || __0 == null || PlantLifecycleSyncer.IsApplyingState)
					return;
				if (!__0.TryGetComponent<Growing>(out var growing) || growing == null)
					return;

				PlantLifecycleSyncer.Instance?.RegisterPlantForReconciliation(growing, __instance);
			}
		}

		[HarmonyPatch(typeof(Growing), nameof(Growing.OnSpawn))]
		private static class Growing_OnSpawn_Patch
		{
			private static void Postfix(Growing __instance)
			{
				using var _ = Profiler.Scope();

				if (__instance == null || PlantLifecycleSyncer.IsApplyingState)
					return;

				PlantLifecycleSyncer.Instance?.RegisterPlantForReconciliation(__instance);

				if (!MultiplayerSession.IsHost)
					return;
				if (PlantLifecycleSyncer.IsSpawningFromReceptacle)
					return;
				if (!__instance.IsWildPlanted())
					return;

				PlantLifecycleSyncer.Instance?.NotifyHostPlantSpawned(__instance);
				if (!MultiplayerSession.IsHostInSession || !PlantLifecycleSyncer.CanBroadcast)
					return;

				PlantLifecycleSyncer.Instance?.BroadcastSpawn(__instance);
			}
		}

		[HarmonyPatch(typeof(KPrefabID), nameof(KPrefabID.OnCleanUp))]
		private static class KPrefabID_OnCleanUp_Patch
		{
			private static void Prefix(KPrefabID __instance)
			{
				using var _ = Profiler.Scope();

				if (__instance == null || PlantLifecycleSyncer.IsApplyingState)
					return;

				if (!__instance.TryGetComponent<Growing>(out var growing) || growing == null)
					return;

				PlantLifecycleSyncer.Instance?.UnregisterPlantForReconciliation(growing);

				if (!MultiplayerSession.IsHost)
					return;

				PlantLifecycleSyncer.Instance?.NotifyHostPlantRemoved(growing);
				if (!MultiplayerSession.IsHostInSession || !PlantLifecycleSyncer.CanBroadcast)
					return;

				PlantLifecycleSyncer.Instance?.BroadcastRemove(growing);
			}
		}
	}

	[HarmonyPatch]
	internal static class PlantSyncPatches
	{
		[HarmonyPatch(typeof(HarvestDesignatable), nameof(HarvestDesignatable.SetHarvestWhenReady))]
		private static class HarvestDesignatable_SetHarvestWhenReady_Patch
		{
			private static bool Prefix(HarvestDesignatable __instance, bool state)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.InActiveSession || MultiplayerSession.IsHost)
					return true;
				if (PlantSyncer.IsApplyingState || PlantLifecycleSyncer.IsApplyingState)
					return true;
				if (__instance == null || !__instance.TryGetComponent<PlantSyncer>(out var syncer) || syncer == null)
					return true;

				syncer.RequestSetHarvestWhenReady(state);
				return false;
			}

			private static void Postfix(HarvestDesignatable __instance)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.IsHostInSession || PlantSyncer.IsApplyingState)
					return;
				if (__instance != null && __instance.TryGetComponent<PlantSyncer>(out var syncer) && syncer != null)
					syncer.NotifyStateChanged();
			}
		}

		[HarmonyPatch(typeof(WiltCondition), nameof(WiltCondition.SetCondition))]
		private static class WiltCondition_SetCondition_Patch
		{
			private static bool Prefix(WiltCondition __instance)
			{
				return !ShouldFreezeClient(__instance);
			}
		}

		[HarmonyPatch(typeof(WiltCondition), nameof(WiltCondition.CheckShouldWilt))]
		private static class WiltCondition_CheckShouldWilt_Patch
		{
			private static bool Prefix(WiltCondition __instance)
			{
				return !ShouldFreezeClient(__instance);
			}
		}

		[HarmonyPatch(typeof(WiltCondition), nameof(WiltCondition.Wilt))]
		private static class WiltCondition_Wilt_Patch
		{
			private static bool Prefix(WiltCondition __instance)
			{
				return !ShouldFreezeClient(__instance);
			}
		}

		[HarmonyPatch(typeof(WiltCondition), nameof(WiltCondition.Recover))]
		private static class WiltCondition_Recover_Patch
		{
			private static bool Prefix(WiltCondition __instance)
			{
				return !ShouldFreezeClient(__instance);
			}
		}

		[HarmonyPatch(typeof(WiltCondition), nameof(WiltCondition.DoWiltCallback))]
		private static class WiltCondition_DoWiltCallback_Patch
		{
			private static bool Prefix(object data)
			{
				return !(data is WiltCondition wilt && ShouldFreezeClient(wilt));
			}
		}

		[HarmonyPatch(typeof(WiltCondition), nameof(WiltCondition.DoRecoverCallback))]
		private static class WiltCondition_DoRecoverCallback_Patch
		{
			private static bool Prefix(object data)
			{
				return !(data is WiltCondition wilt && ShouldFreezeClient(wilt));
			}
		}

		private static bool ShouldFreezeClient(WiltCondition __instance)
		{
			using var scope = Profiler.Scope();
			return MultiplayerSession.InActiveSession
				&& MultiplayerSession.IsClient
				&& __instance != null
				&& __instance.TryGetComponent<PlantSyncer>(out var syncer)
				&& syncer != null;
		}
	}
}
