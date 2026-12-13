using HarmonyLib;
using ONI_Together.Networking;
using Shared.Profiling;

namespace ONI_Together.Patches.Critters
{
	internal static class OvercrowdingMonitorPatches
	{
		[HarmonyPatch(typeof(OvercrowdingMonitor), nameof(OvercrowdingMonitor.FetchEggPersonalSpace))]
		public static class FetchEggPersonalSpace_Patch
		{
			public static bool Prefix(KPrefabID egg, ref int __result)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.InActiveSession)
					return true;

				if (egg == null || egg.IsNullOrDestroyed())
				{
					__result = 0;
					return false;
				}

				var incubationSmi = egg.GetSMI<IncubationMonitor.Instance>();
				if (incubationSmi == null || incubationSmi.def == null)
				{
					__result = 0;
					return false;
				}

				var prefab = Assets.GetPrefab(incubationSmi.def.spawnedCreature);
				if (prefab == null || prefab.GetDef<OvercrowdingMonitor.Def>() == null)
				{
					__result = 0;
					return false;
				}

				return true;
			}
		}

		[HarmonyPatch(typeof(OvercrowdingMonitor), nameof(OvercrowdingMonitor.FetchIsFishEgg))]
		public static class FetchIsFishEgg_Patch
		{
			public static bool Prefix(KPrefabID egg, ref bool __result)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.InActiveSession)
					return true;

				if (egg == null || egg.IsNullOrDestroyed())
				{
					__result = false;
					return false;
				}

				var incubationSmi = egg.GetSMI<IncubationMonitor.Instance>();
				if (incubationSmi == null || incubationSmi.def == null || Assets.GetPrefab(incubationSmi.def.spawnedCreature) == null)
				{
					__result = false;
					return false;
				}

				return true;
			}
		}
	}
}
