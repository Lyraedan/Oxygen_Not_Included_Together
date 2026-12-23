using HarmonyLib;
using Klei.AI;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.Duplicant
{
	internal static class VitalSyncClientPatches
	{
		private static bool IsClientSynced(GameObject go)
		{
			return MultiplayerSession.IsClient
				&& go != null
				&& go.GetComponent<VitalStatsSyncer>() != null;
		}

		[HarmonyPatch(typeof(AmountInstance), nameof(AmountInstance.Activate))]
		public static class AmountInstance_Activate_Patch
		{
			public static bool Prefix(AmountInstance __instance)
			{
				using var _ = Profiler.Scope();

				return !IsClientSynced(__instance?.gameObject);
			}
		}

		[HarmonyPatch(typeof(AmountInstance), nameof(AmountInstance.SetValue))]
		public static class AmountInstance_SetValue_Patch
		{
			public static bool Prefix(AmountInstance __instance, ref float __result)
			{
				using var _ = Profiler.Scope();

				if (!IsClientSynced(__instance?.gameObject) || VitalStatsSyncer.IsApplyingVitals)
					return true;

				__result = __instance.value;
				return false;
			}
		}

		[HarmonyPatch(typeof(AmountInstance), nameof(AmountInstance.ApplyDelta))]
		public static class AmountInstance_ApplyDelta_Patch
		{
			public static bool Prefix(AmountInstance __instance, ref float __result)
			{
				using var _ = Profiler.Scope();

				if (!IsClientSynced(__instance?.gameObject) || VitalStatsSyncer.IsApplyingVitals)
					return true;

				__result = __instance.value;
				return false;
			}
		}

		[HarmonyPatch(typeof(OxygenBreather), nameof(OxygenBreather.Sim200ms))]
		public static class OxygenBreather_Sim200ms_Patch
		{
			public static bool Prefix(OxygenBreather __instance)
			{
				using var _ = Profiler.Scope();

				return !IsClientSynced(__instance?.gameObject);
			}
		}

		[HarmonyPatch(typeof(TemperatureMonitor.Instance), nameof(TemperatureMonitor.Instance.UpdateTemperature))]
		public static class TemperatureMonitor_UpdateTemperature_Patch
		{
			public static bool Prefix(TemperatureMonitor.Instance __instance)
			{
				using var _ = Profiler.Scope();

				return !IsClientSynced(__instance?.gameObject);
			}
		}

		[HarmonyPatch(typeof(Health), nameof(Health.Damage))]
		public static class Health_Damage_Patch
		{
			public static bool Prefix(Health __instance)
			{
				using var _ = Profiler.Scope();

				return !IsClientSynced(__instance?.gameObject);
			}
		}

		[HarmonyPatch(typeof(Health), nameof(Health.Incapacitate))]
		public static class Health_Incapacitate_Patch
		{
			public static bool Prefix(Health __instance)
			{
				using var _ = Profiler.Scope();

				return !IsClientSynced(__instance?.gameObject);
			}
		}

		[HarmonyPatch(typeof(DeathMonitor.Instance), nameof(DeathMonitor.Instance.Kill))]
		public static class DeathMonitor_Kill_Patch
		{
			public static bool Prefix(DeathMonitor.Instance __instance)
			{
				using var _ = Profiler.Scope();

				return !IsClientSynced(__instance?.gameObject);
			}
		}

		[HarmonyPatch(typeof(Sicknesses), nameof(Sicknesses.Infect))]
		public static class Sicknesses_Infect_Patch
		{
			public static bool Prefix(Sicknesses __instance)
			{
				using var _ = Profiler.Scope();

				if (!IsClientSynced(__instance?.gameObject) || VitalStatsSyncer.IsApplyingVitals)
					return true;

				return false;
			}
		}

		[HarmonyPatch(typeof(Sicknesses), nameof(Sicknesses.Cure), new[] { typeof(string) })]
		public static class Sicknesses_Cure_Patch
		{
			public static bool Prefix(Sicknesses __instance)
			{
				using var _ = Profiler.Scope();

				if (!IsClientSynced(__instance?.gameObject) || VitalStatsSyncer.IsApplyingVitals)
					return true;

				return false;
			}
		}

		[HarmonyPatch(typeof(SicknessInstance.StatesInstance), nameof(SicknessInstance.StatesInstance.UpdateProgress))]
		public static class SicknessInstance_UpdateProgress_Patch
		{
			public static bool Prefix(SicknessInstance.StatesInstance __instance)
			{
				using var _ = Profiler.Scope();

				return !IsClientSynced(__instance?.gameObject);
			}
		}
	}
}
