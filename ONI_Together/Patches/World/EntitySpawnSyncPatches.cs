using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.World;
using Shared.Profiling;
using System;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	/// <summary>
	/// Makes critter and gameplay entity spawning host-authoritative (Issue #154) by blocking
	/// clients from locally rolling or spawning eggs, hatched babies, grown adults, butcher drops
	/// and plant seeds.
	///
	/// It does not replicate anything itself: host-side creatures are announced by
	/// CreatureMultiplayerInitializer, which EntityTemplatesPatch attaches to every creature
	/// prefab, and loose items by PickupablePatches and ScenarioSpawnPrefabPatch.
	/// </summary>
	internal static class EntitySpawnSyncPatches
	{
		/// <summary>
		/// The client skips the vanilla delete that some spawns end with, so the replaced entity
		/// has to be removed by packet. PickupablePatches filters creatures out, which leaves this
		/// packet as the only path that covers them.
		/// </summary>
		private static void NotifyDestroyedOnClients(GameObject go)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.IsHostInSession || go == null)
				return;

			// Asking only: registering an identity here would mint a NetId the clients were never
			// sent, and the packet would queue in PendingPickupNetIds forever.
			var identity = go.GetExistingNetIdentity();
			if (identity == null || identity.NetId == 0)
				return;

			PacketSender.SendToAllClients(new GroundItemPickedUpPacket { NetId = identity.NetId });
		}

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

				NotifyDestroyedOnClients(__instance?.gameObject);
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

		// ProduceSeed returns null on clients, but vanilla callers such as
		// CropPickedInternal and DropSeed assume a non-null result and immediately
		// call EventExtensions.Trigger on it. Skip those callers before they can run.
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

		// Rover spawns are blocked by RoverPatches (MorbRoverMaker.Instance.SpawnRover).
	}
}
