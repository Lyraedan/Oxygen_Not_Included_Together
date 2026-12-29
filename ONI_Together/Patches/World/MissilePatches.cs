using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	internal static class MissilePatches
	{
		private static bool IsClient => MultiplayerSession.InActiveSession && MultiplayerSession.IsClient;

		[HarmonyPatch(typeof(MissileLauncherConfig), nameof(MissileLauncherConfig.DoPostConfigureComplete))]
		public static class MissileLauncherConfig_DoPostConfigureComplete_Patch
		{
			public static void Postfix(GameObject go) => go.AddOrGet<MissileCannonSyncer>();
		}

		[HarmonyPatch(typeof(MissileProjectile.StatesInstance), nameof(MissileProjectile.StatesInstance.PrepareLaunch))]
		public static class MissileProjectile_PrepareLaunch_Patch
		{
			public static void Postfix(MissileProjectile.StatesInstance __instance)
				=> MissileSyncer.Instance?.OnLaunched(__instance.gameObject);
		}

		[HarmonyPatch(typeof(MissileLongRangeProjectile.StatesInstance), nameof(MissileLongRangeProjectile.StatesInstance.PrepareLaunch))]
		public static class MissileLongRangeProjectile_PrepareLaunch_Patch
		{
			public static void Postfix(MissileLongRangeProjectile.StatesInstance __instance)
				=> MissileSyncer.Instance?.OnLaunched(__instance.gameObject);
		}

		[HarmonyPatch(typeof(MissileProjectile.StatesInstance), nameof(MissileProjectile.StatesInstance.TriggerExplosion))]
		public static class MissileProjectile_TriggerExplosion_Patch
		{
			public static void Prefix(MissileProjectile.StatesInstance __instance)
				=> MissileSyncer.Instance?.OnExploded(__instance.gameObject);
		}

		// Clients used to run their own little air defense and shot at things the host never saw.
		// Cool story, still complete garbage. The host aims and shoots.
		[HarmonyPatch(typeof(MissileLauncher.Instance), nameof(MissileLauncher.Instance.RotateCannon))]
		public static class MissileLauncher_RotateCannon_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		[HarmonyPatch(typeof(MissileLauncher.Instance), nameof(MissileLauncher.Instance.RotateToMeteor))]
		public static class MissileLauncher_RotateToMeteor_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		[HarmonyPatch(typeof(MissileLauncher.Instance), nameof(MissileLauncher.Instance.LaunchMissile))]
		public static class MissileLauncher_LaunchMissile_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		[HarmonyPatch(typeof(MissileLauncher.Instance), nameof(MissileLauncher.Instance.LaunchLongRangeMissile))]
		public static class MissileLauncher_LaunchLongRangeMissile_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		[HarmonyPatch(typeof(MissileLauncher.Instance), nameof(MissileLauncher.Instance.SpawnOre))]
		public static class MissileLauncher_SpawnOre_Patch
		{
			public static bool Prefix() => !IsClient;
		}
	}
}
