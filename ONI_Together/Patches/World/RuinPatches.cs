using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	internal static class RuinPatches
	{
		[HarmonyPatch(typeof(SetLocker), nameof(SetLocker.OnSpawn))]
		public static class SetLocker_OnSpawn_Patch
		{
			public static void Postfix(SetLocker __instance) => __instance.gameObject.AddOrGet<SetLockerSyncer>();
		}

		[HarmonyPatch(typeof(CryoTank), nameof(CryoTank.OnSpawn))]
		public static class CryoTank_OnSpawn_Patch
		{
			public static void Postfix(CryoTank __instance) => __instance.gameObject.AddOrGet<CryoTankSyncer>();
		}

		[HarmonyPatch(typeof(Unsealable), nameof(Unsealable.OnSpawn))]
		public static class Unsealable_OnSpawn_Patch
		{
			public static void Postfix(Unsealable __instance) => __instance.gameObject.AddOrGet<SealedDoorSyncer>();
		}

		[HarmonyPatch(typeof(GravitasLocker.Instance), nameof(GravitasLocker.Instance.StartSM))]
		public static class GravitasLocker_StartSM_Patch
		{
			public static void Postfix(GravitasLocker.Instance __instance) => __instance.gameObject.AddOrGet<GravitasLockerSyncer>();
		}

		[HarmonyPatch(typeof(POITechItemUnlocks.Instance), nameof(POITechItemUnlocks.Instance.StartSM))]
		public static class POITechItemUnlocks_StartSM_Patch
		{
			public static void Postfix(POITechItemUnlocks.Instance __instance) => __instance.gameObject.AddOrGet<TechUnlockSyncer>();
		}

		[HarmonyPatch(typeof(SetLocker), nameof(SetLocker.OnSidescreenButtonPressed))]
		public static class SetLocker_ButtonPressed_Patch
		{
			public static bool Prefix(SetLocker __instance) => PressHere(__instance.gameObject);
		}

		[HarmonyPatch(typeof(CryoTank), nameof(CryoTank.OnSidescreenButtonPressed))]
		public static class CryoTank_ButtonPressed_Patch
		{
			public static bool Prefix(CryoTank __instance) => PressHere(__instance.gameObject);
		}

		[HarmonyPatch(typeof(Door), nameof(Door.OrderUnseal))]
		public static class Door_OrderUnseal_Patch
		{
			public static bool Prefix(Door __instance) => PressHere(__instance.gameObject);
		}

		[HarmonyPatch(typeof(GravitasLocker.Instance), nameof(GravitasLocker.Instance.OnSidescreenButtonPressed))]
		public static class GravitasLocker_ButtonPressed_Patch
		{
			public static bool Prefix(GravitasLocker.Instance __instance) => PressHere(__instance.gameObject);
		}

		[HarmonyPatch(typeof(POITechItemUnlocks.Instance), nameof(POITechItemUnlocks.Instance.OnSidescreenButtonPressed))]
		public static class POITechItemUnlocks_ButtonPressed_Patch
		{
			public static bool Prefix(POITechItemUnlocks.Instance __instance) => PressHere(__instance.gameObject);
		}

		// False on clients, the host presses the button for them.
		private static bool PressHere(GameObject go)
		{
			using var _ = Profiler.Scope();
			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
				return true;
			if (go.TryGetComponent<RuinSyncer>(out var syncer))
				syncer.RequestPress();
			return false;
		}
	}
}
