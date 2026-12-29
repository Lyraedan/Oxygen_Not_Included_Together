using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World.Buildings
{
	internal static class MoreContentsPatches
	{
		// Buildings with a storage that has no other sync. Not in here: pumps and vents (they pass everything on
		// right away), object dispensers (clients would drop a copy) and everything that holds power banks.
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
