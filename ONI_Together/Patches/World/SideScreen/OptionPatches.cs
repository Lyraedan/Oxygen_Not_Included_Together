using HarmonyLib;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	internal static class OptionPatches
	{
		[HarmonyPatch(typeof(WaterCooler), nameof(WaterCooler.OnSpawn))]
		public static class WaterCooler_OnSpawn_Patch
		{
			public static void Postfix(WaterCooler __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<WaterCoolerSyncer>();
				__instance.gameObject.AddOrGet<StorageSyncer>();
			}
		}

		[HarmonyPatch(typeof(WaterCooler), nameof(WaterCooler.OnOptionSelected))]
		public static class WaterCooler_OnOptionSelected_Patch
		{
			public static bool Prefix(WaterCooler __instance, FewOptionSideScreen.IFewOptionSideScreen.Option option)
			{
				using var _ = Profiler.Scope();
				__instance.TryGetComponent<WaterCoolerSyncer>(out var syncer);
				return !OptionSyncer.TryRequest(syncer, option.tag.GetHashCode());
			}
		}

		// Selects the spice from the save, so the syncer is added after that.
		[HarmonyPatch(typeof(SpiceGrinder.StatesInstance), nameof(SpiceGrinder.StatesInstance.Initialize))]
		public static class SpiceGrinder_Initialize_Patch
		{
			public static void Postfix(SpiceGrinder.StatesInstance __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<SpiceGrinderSyncer>();
			}
		}

		[HarmonyPatch(typeof(SpiceGrinder.StatesInstance), nameof(SpiceGrinder.StatesInstance.OnOptionSelected))]
		public static class SpiceGrinder_OnOptionSelected_Patch
		{
			public static bool Prefix(SpiceGrinder.StatesInstance __instance, SpiceGrinder.Option spiceOption)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.TryGetComponent<SpiceGrinderSyncer>(out var syncer);
				return !OptionSyncer.TryRequest(syncer, spiceOption != null ? spiceOption.Id.GetHashCode() : 0);
			}
		}
	}
}
