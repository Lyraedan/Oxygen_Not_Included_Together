using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World.Buildings
{
	internal static class MoreContentsPatches
	{
		private static bool IsClient => MultiplayerSession.InActiveSession && MultiplayerSession.IsClient;

		// Buildings with a storage that has no other sync. Not in here: pumps and vents (they pass everything on
		// right away) and drop-off points for critters.
		private static readonly Type[] Buildings =
		{
			typeof(HandSanitizerConfig), typeof(WashBasinConfig), typeof(WashSinkConfig), typeof(DecontaminationShowerConfig), typeof(OreScrubberConfig),
			typeof(DiningTableConfig), typeof(MultiMinionDiningTableConfig), typeof(DoctorStationConfig), typeof(AdvancedDoctorStationConfig),
			typeof(JuicerConfig), typeof(EspressoMachineConfig), typeof(SodaFountainConfig), typeof(SaunaConfig), typeof(HotTubConfig),
			typeof(MechanicalSurfboardConfig), typeof(TrampolineConfig), typeof(SandboxBuildingConfig),
			typeof(IceMachineConfig), typeof(IceCooledFanConfig), typeof(LiquidCooledFanConfig), typeof(IceKettleConfig),
			typeof(MilkFeederConfig), typeof(UnderwaterMilkFeederConfig), typeof(MilkingStationConfig), typeof(UnderwaterMilkingStationConfig),
			typeof(FarmStationConfig), typeof(PowerControlStationConfig), typeof(GeoTunerConfig), typeof(MissileLauncherConfig),
			typeof(GasBottlerConfig), typeof(LiquidBottlerConfig), typeof(TravelTubeEntranceConfig), typeof(TelescopeConfig),
			typeof(WoodStorageConfig), typeof(OxysconceConfig), typeof(MercuryCeilingLightConfig), typeof(OxygenMaskStationConfig),
			typeof(GunkEmptierConfig), typeof(OilChangerConfig), typeof(RemoteWorkerDockConfig), typeof(FoodRehydratorConfig),
			typeof(UnderwaterBreathingStationConfig), typeof(UnderwaterVentDrillConfig),
			typeof(ObjectDispenserConfig), typeof(SpiceGrinderConfig), typeof(GeneticAnalysisStationConfig),
			typeof(ElectrobankChargerConfig), typeof(SmallElectrobankDischargerConfig), typeof(LargeElectrobankDischargerConfig),
		};

		[HarmonyPatch]
		public static class BuildingConfig_DoPostConfigureComplete_Patch
		{
			private static IEnumerable<MethodBase> TargetMethods()
			{
				foreach (var building in Buildings)
					yield return AccessTools.Method(building, nameof(IBuildingConfig.DoPostConfigureComplete));
			}

			public static void Postfix(GameObject go)
			{
				using var _ = Profiler.Scope();
				go.AddOrGet<BuildingContentsSyncer>();
			}
		}

		// Clients only show what is inside. Without this they would throw out and use up their copies.
		[HarmonyPatch]
		public static class HostOnly_Patch
		{
			private static IEnumerable<MethodBase> TargetMethods()
			{
				yield return AccessTools.Method(typeof(ObjectDispenser), nameof(ObjectDispenser.DropHeldItems));
				yield return AccessTools.Method(typeof(ElectrobankDischarger), nameof(ElectrobankDischarger.EnergySim200ms));
			}

			public static bool Prefix() => !IsClient;
		}

		[HarmonyPatch(typeof(ElectrobankCharger.Instance), nameof(ElectrobankCharger.Instance.TransferChargeToElectrobank))]
		public static class ElectrobankCharger_TransferChargeToElectrobank_Patch
		{
			public static bool Prefix(ElectrobankCharger.Instance __instance)
			{
				if (!IsClient)
					return true;
				// The full one comes from the host.
				__instance.DequeueElectrobank();
				return false;
			}
		}

		[HarmonyPatch]
		public static class PowerBankBuilding_DoPostConfigureComplete_Patch
		{
			private static IEnumerable<MethodBase> TargetMethods()
			{
				yield return AccessTools.Method(typeof(ElectrobankChargerConfig), nameof(IBuildingConfig.DoPostConfigureComplete));
				yield return AccessTools.Method(typeof(SmallElectrobankDischargerConfig), nameof(IBuildingConfig.DoPostConfigureComplete));
				yield return AccessTools.Method(typeof(LargeElectrobankDischargerConfig), nameof(IBuildingConfig.DoPostConfigureComplete));
			}

			public static void Postfix(GameObject go)
			{
				using var _ = Profiler.Scope();
				go.AddOrGet<PowerBankBuildingSyncer>();
			}
		}

		// The syrup in the trunk.
		[HarmonyPatch(typeof(SpaceTreeConfig), nameof(SpaceTreeConfig.CreatePrefab))]
		public static class SpaceTreeConfig_CreatePrefab_Patch
		{
			public static void Postfix(GameObject __result)
			{
				using var _ = Profiler.Scope();
				__result.AddOrGet<NetworkIdentity>();
				__result.AddOrGet<BuildingContentsSyncer>();
			}
		}

		[HarmonyPatch(typeof(SuitLocker), nameof(SuitLocker.OnSpawn))]
		public static class SuitLocker_OnSpawn_Patch
		{
			public static void Postfix(SuitLocker __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<SuitLockerSupplySyncer>();
			}
		}
	}
}
