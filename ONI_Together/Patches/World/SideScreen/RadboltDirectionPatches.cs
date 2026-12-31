using HarmonyLib;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	internal static class RadboltDirectionPatches
	{
		[HarmonyPatch(typeof(HighEnergyParticleSpawner), nameof(HighEnergyParticleSpawner.OnSpawn))]
		public static class HighEnergyParticleSpawner_OnSpawn_Patch
		{
			public static void Postfix(HighEnergyParticleSpawner __instance) => AddSyncer(__instance);
		}

		[HarmonyPatch(typeof(ManualHighEnergyParticleSpawner), nameof(ManualHighEnergyParticleSpawner.OnSpawn))]
		public static class ManualHighEnergyParticleSpawner_OnSpawn_Patch
		{
			public static void Postfix(ManualHighEnergyParticleSpawner __instance) => AddSyncer(__instance);
		}

		[HarmonyPatch(typeof(HighEnergyParticleRedirector), nameof(HighEnergyParticleRedirector.OnSpawn))]
		public static class HighEnergyParticleRedirector_OnSpawn_Patch
		{
			public static void Postfix(HighEnergyParticleRedirector __instance)
			{
				// Joint plates follow the rotation of the building.
				if (__instance.directionControllable)
					AddSyncer(__instance);
			}
		}

		private static void AddSyncer(KMonoBehaviour building)
		{
			using var _ = Profiler.Scope();
			building.gameObject.AddOrGet<RadboltDirectionSyncer>();
		}
	}
}
