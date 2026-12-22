using HarmonyLib;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.Packets.World;
using Shared.Profiling;
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	internal static class EntitySpawnSyncPatches
	{
		// --- Eggs laid by critters ---

		[HarmonyPatch(typeof(FertilityMonitor.Instance), nameof(FertilityMonitor.Instance.LayEgg))]
		internal static class FertilityMonitor_LayEgg_Patch
		{
			static bool Prefix()
			{
				return !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient;
			}
		}

		// --- Egg hatching into baby critters ---

		[HarmonyPatch(typeof(IncubationMonitor), nameof(IncubationMonitor.SpawnBaby))]
		internal static class IncubationMonitor_SpawnBaby_Patch
		{
			static bool Prefix()
			{
				return !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient;
			}
		}

		[HarmonyPatch(typeof(IncubationMonitor), nameof(IncubationMonitor.SpawnGenericEgg))]
		internal static class IncubationMonitor_SpawnGenericEgg_Patch
		{
			static bool Prefix()
			{
				return !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient;
			}
		}

		// --- Baby critters maturing into adults ---

		[HarmonyPatch(typeof(BabyMonitor.Instance), nameof(BabyMonitor.Instance.SpawnAdult))]
		internal static class BabyMonitor_SpawnAdult_Patch
		{
			static bool Prefix(BabyMonitor.Instance __instance)
			{
				if (!MultiplayerSession.InActiveSession)
					return true;

				if (MultiplayerSession.IsClient)
					return false;

				SpawnUtils.BroadcastRemoval(__instance?.gameObject);
				return true;
			}
		}

		// --- Critter butcher drops (meat, eggshell, etc.) ---

		[HarmonyPatch(typeof(Butcherable), nameof(Butcherable.CreateDrops))]
		internal static class Butcherable_CreateDrops_Patch
		{
			static bool Prefix(ref GameObject[] __result)
			{
				if (MultiplayerSession.InActiveSession && MultiplayerSession.IsClient)
				{
					__result = Array.Empty<GameObject>();
					return false;
				}
				return true;
			}
		}

		// --- Plant seed drops (including digging up wild plants / buried seeds) ---

		[HarmonyPatch(typeof(SeedProducer), nameof(SeedProducer.CropPickedInternal),
			new[] { typeof(WorkerBase), typeof(bool) })]
		internal static class SeedProducer_CropPickedInternal_Patch
		{
			public static bool Prefix()
			{
				return !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient;
			}
		}

		[HarmonyPatch(typeof(SeedProducer), nameof(SeedProducer.DropSeed))]
		internal static class SeedProducer_DropSeed_Patch
		{
			public static bool Prefix(SeedProducer __instance)
			{
				if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
					return true;

				if (__instance != null)
					__instance.droppedSeedAlready = true;

				return false;
			}
		}

		[HarmonyPatch(typeof(SeedProducer), nameof(SeedProducer.ProduceSeed))]
		internal static class SeedProducer_ProduceSeed_Patch
		{
			static bool Prefix(ref GameObject __result)
			{
				if (MultiplayerSession.InActiveSession && MultiplayerSession.IsClient)
				{
					__result = null;
					return false;
				}
				return true;
			}
		}

		// --- Beeta Hive larva and adult bee spawns ---

		[HarmonyPatch(typeof(BeeHive.StatesInstance), nameof(BeeHive.StatesInstance.SpawnNewLarvaFromHive))]
		internal static class BeeHive_SpawnNewLarvaFromHive_Patch
		{
			static bool Prefix()
			{
				return !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient;
			}
		}

		[HarmonyPatch(typeof(BeeHive.StatesInstance), nameof(BeeHive.StatesInstance.SpawnNewBeeFromHive))]
		internal static class BeeHive_SpawnNewBeeFromHive_Patch
		{
			static bool Prefix()
			{
				return !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient;
			}
		}

		// --- Sea Tree Branch critter spawns ---

		[HarmonyPatch(typeof(SeaTreeBranch.Instance), nameof(SeaTreeBranch.Instance.SpawnCritter))]
		internal static class SeaTreeBranch_SpawnCritter_Patch
		{
			static bool Prefix()
			{
				return !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient;
			}
		}

		// --- Gameplay event critter spawns ---

		[HarmonyPatch(typeof(Klei.AI.CreatureSpawnEvent.StatesInstance), nameof(Klei.AI.CreatureSpawnEvent.StatesInstance.SpawnCreature))]
		internal static class CreatureSpawnEvent_SpawnCreature_Patch
		{
			static bool Prefix()
			{
				return !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient;
			}
		}

		// --- Care packages: only block critter contents; non-critter contents keep vanilla behavior ---

		[HarmonyPatch(typeof(CarePackage), nameof(CarePackage.SpawnContents))]
		internal static class CarePackage_SpawnContents_Patch
		{
			static bool Prefix(CarePackage __instance)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient || __instance == null)
					return true;

				var info = __instance.info;
				if (info == null || string.IsNullOrEmpty(info.id))
					return true;

				var prefab = Assets.GetPrefab(info.id);
				return !CritterSpawnGuard.IsCritter(prefab);
			}
		}

		// --- Morb (Glom) spawns from toilets ---

		[HarmonyPatch(typeof(Toilet), nameof(Toilet.SpawnMonster))]
		internal static class Toilet_SpawnMonster_Patch
		{
			static bool Prefix()
			{
				return !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient;
			}
		}

		// --- Beetas building hives ---

		[HarmonyPatch(typeof(BeeMakeHiveStates.Instance), nameof(BeeMakeHiveStates.Instance.BuildHome))]
		internal static class BeeMakeHiveStates_BuildHome_Patch
		{
			static bool Prefix()
			{
				return !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient;
			}
		}

		// --- Gravitas creature manipulator morphing ---

		[HarmonyPatch(typeof(GravitasCreatureManipulator.Instance), nameof(GravitasCreatureManipulator.Instance.SpawnMorph))]
		internal static class GravitasCreatureManipulator_SpawnMorph_Patch
		{
			static bool Prefix()
			{
				return !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient;
			}
		}

		// --- Minnow story-trait critter ---

		[HarmonyPatch(typeof(MinnowImperativePOIStates.Instance), nameof(MinnowImperativePOIStates.Instance.SpawnMerpip))]
		internal static class MinnowImperativePOIStates_SpawnMerpip_Patch
		{
			static bool Prefix()
			{
				return !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient;
			}
		}

		// --- Hijacked Headquarters printer: only block critter output ---

		[HarmonyPatch(typeof(HijackedHeadquarters.Instance), nameof(HijackedHeadquarters.Instance.PrintSelectedEntity))]
		internal static class HijackedHeadquarters_PrintSelectedEntity_Patch
		{
			static bool Prefix()
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
					return true;

				if (PrinterceptorScreen.Instance == null)
					return true;

				var prefab = Assets.GetPrefab(PrinterceptorScreen.Instance.selectedEntityTag);
				return !CritterSpawnGuard.IsCritter(prefab);
			}
		}

		// Rover spawns are blocked by RoverPatches (MorbRoverMaker.Instance.SpawnRover).

		// --- Landing loot of a base-game rocket (each peer would roll its own) ---
		// A cargo bay's contents reach the clients by its StorageSyncer; data banks, the rare item and artifacts the
		// host spawns go out as any other host item (PickupableOnSpawnPatch).

		[HarmonyPatch(typeof(CargoBay), nameof(CargoBay.SpawnResources))]
		internal static class CargoBay_SpawnResources_Patch
		{
			static bool Prefix()
			{
				return !MultiplayerSession.IsClient;
			}
		}

		/// <summary>The game's Empty Storage button drops the local storage; a client's holds only mirror copies.</summary>
		[HarmonyPatch(typeof(CargoBay), nameof(CargoBay.OnRefreshUserMenu))]
		internal static class CargoBay_OnRefreshUserMenu_Patch
		{
			static bool Prefix(CargoBay __instance)
			{
				if (!MultiplayerSession.InActiveSession || !__instance.TryGetComponent<StorageSyncer>(out var syncer))
					return true;

				var button = new KIconButtonMenu.ButtonInfo("action_empty_contents", global::STRINGS.UI.USERMENUACTIONS.EMPTYSTORAGE.NAME, syncer.Empty, global::Action.NumActions, null, null, null, global::STRINGS.UI.USERMENUACTIONS.EMPTYSTORAGE.TOOLTIP);
				Game.Instance.userMenu.AddButton(__instance.gameObject, button);
				return false;
			}
		}

		[HarmonyPatch]
		internal static class RocketLandingLoot_Patch
		{
			static IEnumerable<MethodBase> TargetMethods()
			{
				yield return AccessTools.Method(typeof(ResearchModule), nameof(ResearchModule.OnLand));
				yield return AccessTools.Method(typeof(ArtifactFinder), nameof(ArtifactFinder.OnLand));
			}

			static bool Prefix()
			{
				return !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient;
			}
		}

		/// <summary>The data bank went out from its OnSpawn with the prefab's mass; OnLand sets the real one after.</summary>
		[HarmonyPatch(typeof(ResearchModule), nameof(ResearchModule.OnLand))]
		internal static class ResearchModule_OnLand_Patch
		{
			static void Postfix(ResearchModule __instance)
			{
				if (!MultiplayerSession.IsHostInSession)
					return;
				int cell = Grid.PosToCell(__instance);
				foreach (var item in global::Components.Pickupables.Items)
					if (item != null && item.storage == null && item.PrefabID() == ResearchDatabankConfig.ID && Grid.PosToCell(item) == cell)
						SpawnUtils.BroadcastSpawn(item.gameObject);
			}
		}
	}
}
