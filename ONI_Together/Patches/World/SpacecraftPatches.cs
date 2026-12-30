using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Rockets;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	/// <summary>
	/// Base-game rockets (Spaced Out off): the mission (<see cref="SpacecraftSyncer"/>), the pilot's and tourist's seat
	/// (<see cref="RocketSeatSyncer"/>) and the starmap (<see cref="StarmapSyncer"/>). On a client the game's mission
	/// decisions are blocked (the host's state brings their results) and the player's clicks become Commands. Under
	/// Spaced Out none of this runs: the command and tourist module configs are forbidden there, the starmap syncer is
	/// not added, and the patched methods have no callers or look for a base-game syncer first. The landing loot is in
	/// EntitySpawnSyncPatches, a released dupe's NetId in EscapePodPatches (MinionStorage.CopyMinion).
	/// </summary>
	internal static class SpacecraftPatches
	{
		// ------------------------------------------------------------------ the syncers

		[HarmonyPatch(typeof(CommandModuleConfig), nameof(CommandModuleConfig.DoPostConfigureComplete))]
		public static class CommandModuleConfig_DoPostConfigureComplete_Patch
		{
			public static void Postfix(GameObject go)
			{
				go.AddOrGet<NetworkIdentity>();
				go.AddOrGet<SpacecraftSyncer>();
				go.AddOrGet<RocketSeatSyncer>();
			}
		}

		/// <summary>The robo-pilot's command module (Bionic Booster Pack, base game only) flies the same missions, without a seat.</summary>
		[HarmonyPatch(typeof(RoboPilotCommandModuleConfig), nameof(RoboPilotCommandModuleConfig.DoPostConfigureComplete))]
		public static class RoboPilotCommandModuleConfig_DoPostConfigureComplete_Patch
		{
			public static void Postfix(GameObject go)
			{
				go.AddOrGet<NetworkIdentity>();
				go.AddOrGet<SpacecraftSyncer>();
			}
		}

		[HarmonyPatch(typeof(TouristModuleConfig), nameof(TouristModuleConfig.DoPostConfigureComplete))]
		public static class TouristModuleConfig_DoPostConfigureComplete_Patch
		{
			public static void Postfix(GameObject go)
			{
				go.AddOrGet<NetworkIdentity>();
				go.AddOrGet<RocketSeatSyncer>();
			}
		}

		[HarmonyPatch(typeof(SpacecraftManager), nameof(SpacecraftManager.OnSpawn))]
		public static class SpacecraftManager_OnSpawn_Patch
		{
			public static void Postfix(SpacecraftManager __instance)
			{
				if (!DlcManager.FeatureClusterSpaceEnabled())
					__instance.gameObject.AddOrGet<StarmapSyncer>();
			}
		}

		// ------------------------------------------------------------------ client: the host decides, clicks are Commands

		/// <summary>The starmap's launch button and the debug launch: a request to the host.</summary>
		[HarmonyPatch(typeof(LaunchConditionManager), nameof(LaunchConditionManager.Launch))]
		public static class LaunchConditionManager_Launch_Patch
		{
			public static bool Prefix(LaunchConditionManager __instance)
			{
				if (!MultiplayerSession.IsClient || !__instance.TryGetComponent<SpacecraftSyncer>(out var syncer))
					return true;
				syncer.RequestLaunch(DebugHandler.InstantBuildMode);
				return false;
			}
		}

		/// <summary>The logic port's launch: the host's port launches the host's rocket, the client follows.</summary>
		[HarmonyPatch(typeof(LaunchConditionManager), nameof(LaunchConditionManager.Sim1000ms))]
		public static class LaunchConditionManager_Sim1000ms_Patch
		{
			public static bool Prefix() => !MultiplayerSession.IsClient;
		}

		/// <summary>
		/// The starmap's destination for the selected rocket (StarmapScreen.SelectDestination): a request to the host.
		/// Selecting a rocket sets its own destination again, which changes nothing and stays here.
		/// </summary>
		[HarmonyPatch(typeof(SpacecraftManager), nameof(SpacecraftManager.SetSpacecraftDestination))]
		public static class SpacecraftManager_SetSpacecraftDestination_Patch
		{
			public static bool Prefix(SpacecraftManager __instance, LaunchConditionManager lcm, SpaceDestination destination)
			{
				if (!MultiplayerSession.IsClient || SpacecraftSyncer.Applying || lcm == null || destination == null || !lcm.TryGetComponent<SpacecraftSyncer>(out var syncer))
					return true;
				var craft = __instance.GetSpacecraftFromLaunchConditionManager(lcm);
				if (craft != null && __instance.savedSpacecraftDestinations.TryGetValue(craft.id, out int current) && current == destination.id)
					return true;
				syncer.RequestDestination(destination.id);
				return false;
			}
		}

		/// <summary>
		/// The starmap's and the details screen's rename. A new rocket names itself before it is registered
		/// (LaunchableRocket.OnSpawn): that name stays until the host's comes.
		/// </summary>
		[HarmonyPatch(typeof(Spacecraft), nameof(Spacecraft.SetRocketName))]
		public static class Spacecraft_SetRocketName_Patch
		{
			public static bool Prefix(Spacecraft __instance, string newName)
			{
				if (!MultiplayerSession.IsClient || SpacecraftSyncer.Applying || !SpacecraftManager.instance.GetSpacecraft().Contains(__instance))
					return true;
				var conditions = __instance.launchConditions;
				if (conditions == null || !conditions.TryGetComponent<SpacecraftSyncer>(out var syncer))
					return true;
				syncer.RequestName(newName);
				return false;
			}
		}

		/// <summary>The mission clock is the host's (its Mission Control boosts it); a client takes it from the syncer.</summary>
		[HarmonyPatch(typeof(Spacecraft), nameof(Spacecraft.ProgressMission))]
		public static class Spacecraft_ProgressMission_Patch
		{
			public static bool Prefix() => !MultiplayerSession.IsClient;
		}

		/// <summary>The starmap's analyse and suspend buttons.</summary>
		[HarmonyPatch(typeof(SpacecraftManager), nameof(SpacecraftManager.SetStarmapAnalysisDestinationID))]
		public static class SpacecraftManager_SetStarmapAnalysisDestinationID_Patch
		{
			public static bool Prefix(SpacecraftManager __instance, int id)
			{
				if (!MultiplayerSession.IsClient || StarmapSyncer.Applying || !__instance.TryGetComponent<StarmapSyncer>(out var syncer))
					return true;
				if (id != __instance.GetStarmapAnalysisDestinationID())
					syncer.RequestAnalysis(id);
				return false;
			}
		}

		[HarmonyPatch(typeof(SpaceDestination), nameof(SpaceDestination.TryCompleteResearchOpportunity))]
		public static class SpaceDestination_TryCompleteResearchOpportunity_Patch
		{
			public static void Postfix(SpaceDestination __instance, SpaceDestination.ResearchOpportunity __result)
			{
				if (__result != null && MultiplayerSession.IsHostInSession && SpacecraftManager.instance != null
					&& SpacecraftManager.instance.TryGetComponent<StarmapSyncer>(out var syncer))
					syncer.HostResearchDone(__instance, __result);
			}
		}

		/// <summary>The cells the exhaust breaks come from the host by the normal world sync.</summary>
		[HarmonyPatch(typeof(LaunchableRocket.States), nameof(LaunchableRocket.States.DoWorldDamage))]
		public static class LaunchableRocket_DoWorldDamage_Patch
		{
			public static bool Prefix() => !MultiplayerSession.IsClient;
		}

		// ------------------------------------------------------------------ the pilot's and tourist's seat

		/// <summary>The host's dupe goes in at the end of its chore (the base-game branch stores it); the clients store theirs.</summary>
		[HarmonyPatch(typeof(CommandModuleWorkable), nameof(CommandModuleWorkable.OnWorkTick))]
		public static class CommandModuleWorkable_OnWorkTick_Patch
		{
			public static void Prefix(CommandModuleWorkable __instance, WorkerBase worker, out int __state)
			{
				__state = 0;
				if (worker != null && MultiplayerSession.IsHostInSession && __instance.TryGetComponent<RocketSeatSyncer>(out _))
					__state = worker.GetNetId();
			}

			public static void Postfix(CommandModuleWorkable __instance, int __state)
			{
				if (__state != 0 && __instance.TryGetComponent<RocketSeatSyncer>(out var seat))
					seat.HostBoarded(__state);
			}
		}

		/// <summary>After a landing at the gantry, a changed assignment, a deconstruction: on a client only with the host's.</summary>
		[HarmonyPatch(typeof(CommandModule), nameof(CommandModule.ReleaseAstronaut))]
		public static class CommandModule_ReleaseAstronaut_Patch
		{
			public static bool Prefix(CommandModule __instance, bool fill_bladder)
				=> !__instance.TryGetComponent<RocketSeatSyncer>(out var seat) || seat.BeginRelease(fill_bladder);

			public static void Finalizer() => RocketSeatSyncer.EndRelease();
		}

		/// <summary>At a landing, a changed assignment, a deconstruction: on a client only with the host's.</summary>
		[HarmonyPatch(typeof(TouristModule), nameof(TouristModule.ReleaseAstronaut))]
		public static class TouristModule_ReleaseAstronaut_Patch
		{
			public static bool Prefix(TouristModule __instance, bool applyBuff)
				=> !__instance.TryGetComponent<RocketSeatSyncer>(out var seat) || seat.BeginRelease(applyBuff);

			public static void Finalizer() => RocketSeatSyncer.EndRelease();
		}

		/// <summary>A seat's dupe comes out first, while the clients still have the module.</summary>
		[HarmonyPatch(typeof(Deconstructable), nameof(Deconstructable.OnCompleteWork))]
		public static class Deconstructable_OnCompleteWork_Patch
		{
			public static void Prefix(Deconstructable __instance)
			{
				if (MultiplayerSession.IsHostInSession && __instance.TryGetComponent<RocketSeatSyncer>(out var seat))
					seat.HostDeconstructed();
			}
		}

		/// <summary>The same for a module that melts or is deleted; after a deconstruction the seat is empty by now.</summary>
		[HarmonyPatch(typeof(BuildingComplete), nameof(BuildingComplete.OnCleanUp))]
		public static class BuildingComplete_OnCleanUp_Patch
		{
			public static void Prefix(BuildingComplete __instance)
			{
				if (MultiplayerSession.IsHostInSession && !App.IsExiting && !Game.IsQuitting() && !GameServerHardSync.IsHardSyncInProgress
					&& __instance.TryGetComponent<RocketSeatSyncer>(out var seat))
					seat.HostDeconstructed();
			}
		}
	}
}
