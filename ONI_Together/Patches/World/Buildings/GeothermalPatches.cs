using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World.Buildings
{
	internal static class GeothermalPatches
	{
		private static bool IsClient => MultiplayerSession.InActiveSession && MultiplayerSession.IsClient;

		[HarmonyPatch(typeof(GeothermalController), nameof(GeothermalController.OnSpawn))]
		public static class GeothermalController_OnSpawn_Patch
		{
			public static void Postfix(GeothermalController __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<StorageSyncer>();
				__instance.gameObject.AddOrGet<GeothermalControllerSyncer>();
			}
		}

		[HarmonyPatch(typeof(GeothermalVent), nameof(GeothermalVent.OnSpawn))]
		public static class GeothermalVent_OnSpawn_Patch
		{
			public static void Postfix(GeothermalVent __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<GeothermalVentSyncer>();
			}
		}

		// The method implements an interface explicitly, nameof can't build that name.
		[HarmonyPatch(typeof(GeothermalController.StatesInstance), "ISidescreenButtonControl.OnSidescreenButtonPressed")]
		public static class GeothermalController_ButtonPressed_Patch
		{
			public static bool Prefix(GeothermalController.StatesInstance __instance)
			{
				if (!IsClient)
					return true;
				if (__instance.gameObject.TryGetComponent<GeothermalControllerSyncer>(out var syncer))
					syncer.RequestPress();
				return false;
			}
		}

		[HarmonyPatch(typeof(GeothermalController.States), nameof(GeothermalController.States.SetProgressionToRepaired))]
		public static class GeothermalController_SetProgressionToRepaired_Patch
		{
			public static bool Prefix(GeothermalController.StatesInstance smi)
			{
				if (!IsClient)
					return true;
				if (smi.gameObject.TryGetComponent<GeothermalControllerSyncer>(out var syncer))
					syncer.RequestRepaired();
				return false;
			}
		}

		// Twelve tons of boiling whatever, out of every client's own vents. Nobody stopped to think
		// about that for even a second, us included.
		[HarmonyPatch(typeof(GeothermalController), nameof(GeothermalController.PushToVents), new System.Type[0])]
		public static class GeothermalController_PushToVents_Patch
		{
			public static bool Prefix(GeothermalController __instance)
			{
				if (!IsClient)
					return true;
				__instance.fakeProgress = 1f;
				return false;
			}
		}

		[HarmonyPatch(typeof(GeothermalVent), nameof(GeothermalVent.RecomputeEmissions))]
		public static class GeothermalVent_RecomputeEmissions_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		[HarmonyPatch(typeof(GeothermalVent), nameof(GeothermalVent.EmitSolidChunk))]
		public static class GeothermalVent_EmitSolidChunk_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		[HarmonyPatch(typeof(ConnectionManager), nameof(ConnectionManager.OnMenuToggle))]
		public static class ConnectionManager_OnMenuToggle_Patch
		{
			public static bool Prefix(ConnectionManager __instance)
			{
				if (!IsClient || !__instance.TryGetComponent<GeothermalVentSyncer>(out var syncer) || syncer.IsApplying)
					return true;
				syncer.RequestToggle();
				return false;
			}
		}
	}
}
