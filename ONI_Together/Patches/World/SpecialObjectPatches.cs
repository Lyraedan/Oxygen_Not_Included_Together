using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	internal static class SpecialObjectPatches
	{
		private static bool IsClient => MultiplayerSession.InActiveSession && MultiplayerSession.IsClient;

		[HarmonyPatch(typeof(CritterTrapPlant), nameof(CritterTrapPlant.OnSpawn))]
		public static class CritterTrapPlant_OnSpawn_Patch
		{
			public static void Postfix(CritterTrapPlant __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<NetworkIdentity>();
				__instance.gameObject.AddOrGet<TrapPlantSyncer>();
			}
		}

		// A client's plant ate critters that were still walking around on the host. Hungry little asshole.
		[HarmonyPatch(typeof(TrapTrigger), nameof(TrapTrigger.OnCreatureOnTrap))]
		public static class TrapTrigger_OnCreatureOnTrap_Patch
		{
			public static bool Prefix(TrapTrigger __instance) => !IsClient || !__instance.TryGetComponent<CritterTrapPlant>(out _);
		}

		// It is no normal plant, so nobody sent its animations.
		[HarmonyPatch(typeof(SapTreeConfig), nameof(SapTreeConfig.CreatePrefab))]
		public static class SapTreeConfig_CreatePrefab_Patch
		{
			public static void Postfix(GameObject __result)
			{
				using var _ = Profiler.Scope();
				__result.AddOrGet<NetworkIdentity>();
				__result.AddOrGet<AnimStateSyncer>();
			}
		}

		[HarmonyPatch(typeof(UnderwaterVent.Instance), nameof(UnderwaterVent.Instance.StartSM))]
		public static class UnderwaterVent_StartSM_Patch
		{
			public static void Postfix(UnderwaterVent.Instance __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<NetworkIdentity>();
				__instance.gameObject.AddOrGet<UnderwaterVentSyncer>();
			}
		}

		// Food, gas, resin and rocks come from the host. The sap tree only plays the host's animations.
		[HarmonyPatch]
		public static class HostOnly_Patch
		{
			private static IEnumerable<MethodBase> TargetMethods()
			{
				yield return AccessTools.Method(typeof(CritterTrapPlant.StatesInstance), nameof(CritterTrapPlant.StatesInstance.AddGas));
				yield return AccessTools.Method(typeof(CritterTrapPlant.StatesInstance), nameof(CritterTrapPlant.StatesInstance.VentGas));
				yield return AccessTools.Method(typeof(SapTree.StatesInstance), nameof(SapTree.StatesInstance.CheckForFood));
				yield return AccessTools.Method(typeof(SapTree.StatesInstance), nameof(SapTree.StatesInstance.EatFoodItem));
				yield return AccessTools.Method(typeof(SapTree.StatesInstance), nameof(SapTree.StatesInstance.Ooze));
				yield return AccessTools.Method(typeof(SapTree.StatesInstance), nameof(SapTree.StatesInstance.DoAttack));
				yield return AccessTools.Method(typeof(SapTree.StatesInstance), nameof(SapTree.StatesInstance.OnMinionChanged));
				yield return AccessTools.Method(typeof(UnderwaterVent.Instance), nameof(UnderwaterVent.Instance.SpawnRockDebri));
			}

			public static bool Prefix() => !IsClient;
		}

		[HarmonyPatch(typeof(FossilBits), nameof(FossilBits.OnSpawn))]
		public static class FossilBits_OnSpawn_Patch
		{
			public static void Postfix(FossilBits __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<NetworkIdentity>();
				__instance.gameObject.AddOrGet<FossilBitsSyncer>();
			}
		}

		[HarmonyPatch(typeof(FossilBits), nameof(FossilBits.OnSidescreenButtonPressed))]
		public static class FossilBits_OnSidescreenButtonPressed_Patch
		{
			public static bool Prefix(FossilBits __instance)
			{
				if (!IsClient || !__instance.TryGetComponent<FossilBitsSyncer>(out var syncer))
					return true;
				syncer.Request();
				return false;
			}
		}

		[HarmonyPatch(typeof(FossilBits), nameof(FossilBits.OnCompleteWork))]
		public static class FossilBits_OnCompleteWork_Patch
		{
			public static void Prefix(FossilBits __instance)
			{
				if (MultiplayerSession.IsHostInSession && __instance.TryGetComponent<FossilBitsSyncer>(out var syncer))
					syncer.Finish();
			}
		}
	}
}
