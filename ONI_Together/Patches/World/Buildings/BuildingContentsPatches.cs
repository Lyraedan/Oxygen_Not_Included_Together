using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World.Buildings
{
	internal static class BuildingContentsPatches
	{
		private static bool IsClient => MultiplayerSession.InActiveSession && MultiplayerSession.IsClient;

		[HarmonyPatch(typeof(ComplexFabricator), nameof(ComplexFabricator.OnSpawn))]
		public static class ComplexFabricator_OnSpawn_Patch
		{
			public static void Postfix(ComplexFabricator __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<BuildingContentsSyncer>();
				__instance.gameObject.AddOrGet<FabricatorOrderSyncer>();
			}
		}

		[HarmonyPatch(typeof(ElementConverter), nameof(ElementConverter.OnSpawn))]
		public static class ElementConverter_OnSpawn_Patch
		{
			public static void Postfix(ElementConverter __instance)
			{
				using var scope = Profiler.Scope();
				// No plants, and the last three already send their storage.
				if (__instance.TryGetComponent<BuildingComplete>(out _)
					&& !__instance.TryGetComponent<Electrolyzer>(out _)
					&& !__instance.TryGetComponent<RustDeoxidizer>(out _)
					&& !__instance.TryGetComponent<AlgaeHabitat>(out _))
					__instance.gameObject.AddOrGet<BuildingContentsSyncer>();
			}
		}

		// With ingredients in it, a client's kitchen starts cooking by itself. Yes, really. Whoever let this
		// shit run on clients in the first place (us) gets to eat the ghost omelettes.
		[HarmonyPatch(typeof(ComplexFabricator), nameof(ComplexFabricator.RefreshAndStartNextOrder))]
		public static class ComplexFabricator_RefreshAndStartNextOrder_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		[HarmonyPatch(typeof(ComplexFabricator), nameof(ComplexFabricator.Sim200ms))]
		public static class ComplexFabricator_Sim200ms_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		[HarmonyPatch(typeof(ComplexFabricator), nameof(ComplexFabricator.UpdateChore))]
		public static class ComplexFabricator_UpdateChore_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		[HarmonyPatch(typeof(ComplexFabricator), nameof(ComplexFabricator.OnDroppedAll))]
		public static class ComplexFabricator_OnDroppedAll_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		[HarmonyPatch(typeof(ComplexFabricator), nameof(ComplexFabricator.RefreshQueue))]
		public static class ComplexFabricator_RefreshQueue_Patch
		{
			public static bool Prefix(ComplexFabricator __instance)
			{
				if (!IsClient)
					return true;
				// Only tell the side screen. The rest drops ingredients and orders new ones.
				__instance.queueDirty = false;
				__instance.Trigger((int)GameHashes.FabricatorOrdersUpdated, __instance);
				return false;
			}
		}

		[HarmonyPatch(typeof(ElementConverter), nameof(ElementConverter.ConvertMass))]
		public static class ElementConverter_ConvertMass_Patch
		{
			public static bool Prefix(ElementConverter __instance)
			{
				if (!IsClient)
					return true;
				// Keep the numbers in the info panel alive.
				float seconds = __instance.GetSpeedMultiplier();
				bool running = __instance.CanConvertAtAll();
				foreach (var consumed in __instance.consumedElements)
					if (running && consumed.IsActive)
						Game.Instance.accumulators.Accumulate(consumed.Accumulator, __instance.GetMassConsumptionRateWithModifiers(consumed) * seconds);
				foreach (var output in __instance.outputElements)
					if (running && output.IsActive)
						Game.Instance.accumulators.Accumulate(output.accumulator, __instance.GetMassGenerationRateWithModifiers(output) * seconds);
				__instance.smi.UpdateStatusItems();
				return false;
			}
		}

		// These two would put a second copy of the product on the floor.
		[HarmonyPatch(typeof(ElementDropper), nameof(ElementDropper.OnStorageChanged))]
		public static class ElementDropper_OnStorageChanged_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		[HarmonyPatch(typeof(AutoStorageDropper.Instance), nameof(AutoStorageDropper.Instance.Drop))]
		public static class AutoStorageDropper_Drop_Patch
		{
			public static bool Prefix() => !IsClient;
		}
	}
}
