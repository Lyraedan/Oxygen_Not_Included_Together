using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.Critters
{
	internal static class FetchDronePatches
	{
		[HarmonyPatch(typeof(FetchDroneConfig), nameof(FetchDroneConfig.CreatePrefab))]
		public static class FetchDroneConfig_CreatePrefab_Patch
		{
			public static void Postfix(GameObject __result)
			{
				using var _ = Profiler.Scope();
				if (__result != null)
				{
					__result.AddOrGet<FetchDroneBatterySyncer>();
					__result.AddOrGet<CarryStorageSyncer>();
				}
			}
		}

		[HarmonyPatch(typeof(RobotElectroBankMonitor), nameof(RobotElectroBankMonitor.ConsumePower))]
		public static class RobotElectroBankMonitor_ConsumePower_Patch
		{
			public static bool Prefix(RobotElectroBankMonitor.Instance smi)
			{
				if (!MultiplayerSession.IsClient)
					return true;

				// Clients would drain their own copy and drop an extra empty power bank.
				if (smi.electrobank != null && smi.bankAmount != null)
					smi.electrobank.charge = smi.bankAmount.value;
				return false;
			}
		}
	}
}
