using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
	internal static class RadboltPatches
	{
		private static bool OnClient => MultiplayerSession.InActiveSession && MultiplayerSession.IsClient;

		[HarmonyPatch(typeof(HighEnergyParticleStorage), nameof(HighEnergyParticleStorage.OnSpawn))]
		public static class HighEnergyParticleStorage_OnSpawn_Patch
		{
			public static void Postfix(HighEnergyParticleStorage __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<RadboltStorageSyncer>();
			}
		}

		// Clients fired their own radbolts into their own dupes. Seriously, why did this shit survive for so long?
		[HarmonyPatch(typeof(HighEnergyParticleSpawner), nameof(HighEnergyParticleSpawner.LauncherUpdate))]
		public static class HighEnergyParticleSpawner_LauncherUpdate_Patch
		{
			public static bool Prefix(HighEnergyParticleSpawner __instance)
			{
				if (!OnClient)
					return true;
				__instance.progressMeterController.SetPositionPercent(__instance.GetProgressBarFillPercentage());
				return false;
			}
		}

		[HarmonyPatch(typeof(ManualHighEnergyParticleSpawner), nameof(ManualHighEnergyParticleSpawner.LauncherUpdate))]
		public static class ManualHighEnergyParticleSpawner_LauncherUpdate_Patch
		{
			public static bool Prefix() => !OnClient;
		}

		[HarmonyPatch(typeof(HighEnergyParticleRedirector), nameof(HighEnergyParticleRedirector.LaunchParticle))]
		public static class HighEnergyParticleRedirector_LaunchParticle_Patch
		{
			public static bool Prefix() => !OnClient;
		}

		[HarmonyPatch(typeof(HEPBattery), nameof(HEPBattery.Fire))]
		public static class HEPBattery_Fire_Patch
		{
			public static bool Prefix() => !OnClient;
		}

		[HarmonyPatch(typeof(HighEnergyParticle), nameof(HighEnergyParticle.Collide))]
		public static class HighEnergyParticle_Collide_Patch
		{
			public static void Prefix(HighEnergyParticle __instance, HighEnergyParticle.CollisionType collisionType)
			{
				if (MultiplayerSession.IsHostInSession && RadboltSyncer.Instance != null)
					RadboltSyncer.Instance.OnHit(__instance, collisionType);
			}
		}

		[HarmonyPatch(typeof(HighEnergyParticle), nameof(HighEnergyParticle.CheckCollision))]
		public static class HighEnergyParticle_CheckCollision_Patch
		{
			public static bool Prefix(HighEnergyParticle __instance) => !IsCopy(__instance);
		}

		// The game's own version also spreads germs and counts for an achievement.
		[HarmonyPatch(typeof(HighEnergyParticle), nameof(HighEnergyParticle.MovingUpdate))]
		public static class HighEnergyParticle_MovingUpdate_Patch
		{
			public static bool Prefix(HighEnergyParticle __instance, float dt)
			{
				if (!IsCopy(__instance))
					return true;
				RadboltSyncer.Fly(__instance, dt);
				return false;
			}
		}

		private static bool IsCopy(HighEnergyParticle radbolt) => OnClient && RadboltSyncer.Instance != null && RadboltSyncer.Instance.IsCopy(radbolt);
	}
}
