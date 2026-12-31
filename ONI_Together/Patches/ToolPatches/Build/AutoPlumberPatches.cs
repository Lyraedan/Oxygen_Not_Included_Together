using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Building;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Build
{
	internal static class AutoPlumberPatchShared
	{
		public static bool Prefix(Building building, AutoPlumberOperation operation, out bool __state)
		{
			using var _ = Profiler.Scope();

			__state = false;
			if (building == null || !MultiplayerSession.InActiveSession)
				return true;

			if (MultiplayerSession.IsClient)
			{
				bool sent = BuildingLifecycleSyncer.RequestAutoPlumb(building, operation);
				DebugConsole.Log($"[AutoPlumber] client click {operation} on {building.name}: sent={sent}");
				return !sent;
			}

			if (MultiplayerSession.IsHost)
				__state = AutoPlumberSync.BeginHostOperation();
			return true;
		}

		public static void Postfix(bool __state)
		{
			using var _ = Profiler.Scope();

			if (__state)
				AutoPlumberSync.EndHostOperation();
		}
	}

	[HarmonyPatch(typeof(DevAutoPlumber), nameof(DevAutoPlumber.AutoPlumbBuilding))]
	public static class DevAutoPlumberAutoPlumbBuildingPatch
	{
		private static bool Prefix(Building building, out bool __state) =>
			AutoPlumberPatchShared.Prefix(building, AutoPlumberOperation.All, out __state);

		private static void Postfix(bool __state) =>
			AutoPlumberPatchShared.Postfix(__state);
	}

	[HarmonyPatch(typeof(DevAutoPlumber), nameof(DevAutoPlumber.DoElectricalPlumbing))]
	public static class DevAutoPlumberDoElectricalPlumbingPatch
	{
		private static bool Prefix(Building building, out bool __state) =>
			AutoPlumberPatchShared.Prefix(building, AutoPlumberOperation.Electrical, out __state);

		private static void Postfix(bool __state) =>
			AutoPlumberPatchShared.Postfix(__state);
	}

	[HarmonyPatch(typeof(DevAutoPlumber), nameof(DevAutoPlumber.DoLiquidAndGasPlumbing))]
	public static class DevAutoPlumberDoLiquidAndGasPlumbingPatch
	{
		private static bool Prefix(Building building, out bool __state) =>
			AutoPlumberPatchShared.Prefix(building, AutoPlumberOperation.LiquidAndGas, out __state);

		private static void Postfix(bool __state) =>
			AutoPlumberPatchShared.Postfix(__state);
	}

	[HarmonyPatch(typeof(DevAutoPlumber), nameof(DevAutoPlumber.SetupSolidOreDelivery))]
	public static class DevAutoPlumberSetupSolidOreDeliveryPatch
	{
		private static bool Prefix(Building building, out bool __state) =>
			AutoPlumberPatchShared.Prefix(building, AutoPlumberOperation.SolidOre, out __state);

		private static void Postfix(bool __state) =>
			AutoPlumberPatchShared.Postfix(__state);
	}

	[HarmonyPatch(typeof(AutoPlumberSideScreen), nameof(AutoPlumberSideScreen.SpawnMinion))]
	public static class AutoPlumberSideScreenSpawnMinionPatch
	{
		private static bool Prefix(AutoPlumberSideScreen __instance)
		{
			using var _ = Profiler.Scope();

			if (__instance == null || __instance.building == null || !MultiplayerSession.InActiveSession)
				return true;

			if (MultiplayerSession.IsClient)
			{
				bool sent = BuildingLifecycleSyncer.RequestAutoPlumb(__instance.building, AutoPlumberOperation.Minion);
				DebugConsole.Log($"[AutoPlumber] client minion click on {__instance.building.name}: sent={sent}");
				return !sent;
			}

			if (MultiplayerSession.IsHost)
				return !AutoPlumberSync.RunOnHost(__instance.building, AutoPlumberOperation.Minion);
			return true;
		}
	}
}
