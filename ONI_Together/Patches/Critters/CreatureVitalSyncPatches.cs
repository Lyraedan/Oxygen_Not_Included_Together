using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.Critters
{
	internal static class CreatureVitalSyncPatches
	{
		private static bool IsClientSynced(GameObject go)
		{
			return MultiplayerSession.IsClient
				&& go != null
				&& go.GetComponent<VitalStatsSyncer>() != null;
		}

		[HarmonyPatch(typeof(CritterTemperatureMonitor), nameof(CritterTemperatureMonitor.RefreshInternalTemperature))]
		public static class CritterTemperatureMonitor_RefreshInternalTemperature_Patch
		{
			public static bool Prefix(CritterTemperatureMonitor.Instance smi)
			{
				using var _ = Profiler.Scope();

				return !IsClientSynced(smi?.gameObject);
			}
		}

		[HarmonyPatch(typeof(CreatureSimTemperatureTransfer), nameof(CreatureSimTemperatureTransfer.Sim200ms))]
		public static class CreatureSimTemperatureTransfer_Sim200ms_Patch
		{
			public static bool Prefix(CreatureSimTemperatureTransfer __instance)
			{
				using var _ = Profiler.Scope();

				return !IsClientSynced(__instance?.gameObject);
			}
		}

		[HarmonyPatch(typeof(IncubationMonitor), nameof(IncubationMonitor.DeleteSelf))]
		public static class IncubationMonitor_DeleteSelf_Patch
		{
			public static bool Prefix(IncubationMonitor.Instance smi)
			{
				using var _ = Profiler.Scope();

				return !IsClientSynced(smi?.gameObject);
			}
		}

		[HarmonyPatch(typeof(IncubationMonitor), nameof(IncubationMonitor.DropSelfFromStorage))]
		public static class IncubationMonitor_DropSelfFromStorage_Patch
		{
			public static bool Prefix(IncubationMonitor.Instance smi)
			{
				using var _ = Profiler.Scope();

				return !IsClientSynced(smi?.gameObject);
			}
		}
	}
}
