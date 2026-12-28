using HarmonyLib;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	internal static class RibbonPatches
	{
		[HarmonyPatch(typeof(LogicRibbonReader), nameof(LogicRibbonReader.OnSpawn))]
		public static class LogicRibbonReader_OnSpawn_Patch
		{
			public static void Postfix(LogicRibbonReader __instance) => __instance.gameObject.AddOrGet<RibbonSyncer>();
		}

		[HarmonyPatch(typeof(LogicRibbonWriter), nameof(LogicRibbonWriter.OnSpawn))]
		public static class LogicRibbonWriter_OnSpawn_Patch
		{
			public static void Postfix(LogicRibbonWriter __instance) => __instance.gameObject.AddOrGet<RibbonSyncer>();
		}

		[HarmonyPatch(typeof(LogicRibbonReader), nameof(LogicRibbonReader.SetBitSelection))]
		public static class LogicRibbonReader_SetBitSelection_Patch
		{
			public static bool Prefix(LogicRibbonReader __instance, int bit) => SelectHere(__instance, bit);
			public static void Postfix(LogicRibbonReader __instance) => Publish(__instance);
		}

		[HarmonyPatch(typeof(LogicRibbonWriter), nameof(LogicRibbonWriter.SetBitSelection))]
		public static class LogicRibbonWriter_SetBitSelection_Patch
		{
			public static bool Prefix(LogicRibbonWriter __instance, int bit) => SelectHere(__instance, bit);
			public static void Postfix(LogicRibbonWriter __instance) => Publish(__instance);
		}

		private static bool SelectHere(KMonoBehaviour ribbon, int bit)
		{
			using var _ = Profiler.Scope();
			return !ribbon.TryGetComponent<RibbonSyncer>(out var syncer) || !syncer.TryRequest(bit);
		}

		private static void Publish(KMonoBehaviour ribbon)
		{
			if (ribbon.TryGetComponent<RibbonSyncer>(out var syncer))
				syncer.Publish();
		}
	}
}
