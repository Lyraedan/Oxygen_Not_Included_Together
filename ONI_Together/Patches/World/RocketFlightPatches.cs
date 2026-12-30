using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Networking.Rockets;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	/// <summary>
	/// Rocket flight (see <see cref="RocketFlight"/>): the counters on every peer; on a client, the game's
	/// flight decisions are blocked (the host's state brings their results) and the player's clicks
	/// become requests to the host.
	/// </summary>
	internal static class RocketFlightPatches
	{
		private static bool IsClient => MultiplayerSession.IsClient;

		// ------------------------------------------------------------------ counters (every peer)

		[HarmonyPatch(typeof(Clustercraft), nameof(Clustercraft.SetCraftStatus))]
		public static class Clustercraft_SetCraftStatus_Patch
		{
			public static void Prefix(Clustercraft __instance, out Clustercraft.CraftStatus __state) => __state = __instance.status;

			public static void Postfix(Clustercraft __instance, Clustercraft.CraftStatus craft_status, Clustercraft.CraftStatus __state)
			{
				if (craft_status == __state)
					return;
				// launches and landings only: a hop to a nearby asteroid goes Launching -> Landing on the host without InFlight
				if ((craft_status == Clustercraft.CraftStatus.Launching || craft_status == Clustercraft.CraftStatus.Landing)
					&& __instance.TryGetComponent<RocketCounters>(out var counters))
					counters.PhaseSeq++;
				if (MultiplayerSession.InActiveSession)
					RocketLog.Info($"rocket '{__instance.Name}' {__state} -> {craft_status}"
					+ (__instance.TryGetComponent<RocketCounters>(out var c) ? $", phase {c.PhaseSeq}" : "") + (RocketFlight.Applying ? " (host state)" : ""));
			}
		}

		// ------------------------------------------------------------------ client: no flight decisions

		[HarmonyPatch(typeof(Clustercraft), nameof(Clustercraft.RequestLaunch))]
		public static class Clustercraft_RequestLaunch_Patch
		{
			public static bool Prefix(Clustercraft __instance)
			{
				if (!IsClient)
					return true;
				if (RocketFlight.FromLaunchButton)
					RocketFlight.Request(__instance, RocketFlightRequest.Launch, flag: DebugHandler.InstantBuildMode);
				return false; // automation (LaunchPad.Sim1000ms) decides on the host
			}
		}

		[HarmonyPatch(typeof(Clustercraft), nameof(Clustercraft.CancelLaunch))]
		public static class Clustercraft_CancelLaunch_Patch
		{
			public static bool Prefix(Clustercraft __instance)
			{
				if (!IsClient)
					return true;
				if (RocketFlight.FromLaunchButton)
					RocketFlight.Request(__instance, RocketFlightRequest.CancelLaunch);
				return false;
			}
		}

		[HarmonyPatch(typeof(Clustercraft), nameof(Clustercraft.Launch))]
		public static class Clustercraft_Launch_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		/// <summary>Land(pad, forceGrounded): a new rocket's Init (forceGrounded) still runs on a client.</summary>
		[HarmonyPatch(typeof(Clustercraft), nameof(Clustercraft.Land), typeof(LaunchPad), typeof(bool))]
		public static class Clustercraft_LandAtPad_Patch
		{
			public static bool Prefix(bool forceGrounded) => !IsClient || forceGrounded;
		}

		[HarmonyPatch(typeof(Clustercraft), nameof(Clustercraft.Land), typeof(AxialI), typeof(LaunchPad))]
		public static class Clustercraft_LandAtLocation_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		/// <summary>Also covers Sim4000ms, which calls it when the rocket is at its destination.</summary>
		[HarmonyPatch(typeof(Clustercraft), nameof(Clustercraft.OnClusterDestinationReached))]
		public static class Clustercraft_OnClusterDestinationReached_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		/// <summary>The host's speed, so the progress bar on a client moves as on the host.</summary>
		[HarmonyPatch(typeof(Clustercraft), nameof(Clustercraft.Speed), MethodType.Getter)]
		public static class Clustercraft_Speed_Patch
		{
			public static void Postfix(Clustercraft __instance, ref float __result)
			{
				if (IsClient && RocketSyncer.TryHostSpeed(__instance, out float speed))
					__result = speed;
			}
		}

		/// <summary>
		/// A rocket's or a payload's step: the host's hex comes (RocketSyncer, PayloadSyncer). False, so
		/// ClusterTraveler.Sim200ms does not burn fuel for it either.
		/// </summary>
		[HarmonyPatch(typeof(ClusterTraveler), nameof(ClusterTraveler.AdvancePathOneStep))]
		public static class ClusterTraveler_AdvancePathOneStep_Patch
		{
			public static bool Prefix(ClusterTraveler __instance, ref bool __result)
			{
				if (!IsClient || !FollowsHost(__instance))
					return true;
				__result = false;
				return false;
			}
		}

		/// <summary>A changed path would reset a rocket's or payload's destination here only.</summary>
		[HarmonyPatch(typeof(ClusterTraveler), nameof(ClusterTraveler.RevalidatePath))]
		public static class ClusterTraveler_RevalidatePath_Patch
		{
			public static bool Prefix(ClusterTraveler __instance) => !IsClient || !FollowsHost(__instance);
		}

		private static bool FollowsHost(ClusterTraveler traveler)
			=> traveler.TryGetComponent<Clustercraft>(out _) || traveler.TryGetComponent<PayloadSyncer>(out _);

		/// <summary>Arrival, round trips, waiting for a harvest: the host's selector fields bring the result.</summary>
		[HarmonyPatch(typeof(RocketClusterDestinationSelector), nameof(RocketClusterDestinationSelector.OnClusterLocationChanged))]
		public static class RocketClusterDestinationSelector_OnClusterLocationChanged_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		[HarmonyPatch(typeof(RocketClusterDestinationSelector), nameof(RocketClusterDestinationSelector.WaitForPOIHarvest))]
		public static class RocketClusterDestinationSelector_WaitForPOIHarvest_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		[HarmonyPatch(typeof(RocketClusterDestinationSelector), nameof(RocketClusterDestinationSelector.CheckAndReturnRocketIfHarvestingEnded))]
		public static class RocketClusterDestinationSelector_CheckAndReturn_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		[HarmonyPatch(typeof(RocketClusterDestinationSelector), nameof(RocketClusterDestinationSelector.SetUpReturnTrip))]
		public static class RocketClusterDestinationSelector_SetUpReturnTrip_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		// harvesting and collecting in space: a client would drain the POI a second time and make a second artifact

		[HarmonyPatch(typeof(ResourceHarvestModule.StatesInstance), nameof(ResourceHarvestModule.StatesInstance.HarvestFromPOI))]
		public static class ResourceHarvestModule_HarvestFromPOI_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		[HarmonyPatch(typeof(ArtifactHarvestModule.StatesInstance), nameof(ArtifactHarvestModule.StatesInstance.HarvestFromHexCell))]
		public static class ArtifactHarvestModule_HarvestFromHexCell_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		/// <summary>True: "done collecting".</summary>
		[HarmonyPatch(typeof(RocketModuleHexCellCollector), nameof(RocketModuleHexCellCollector.CollectUpdate))]
		public static class RocketModuleHexCellCollector_CollectUpdate_Patch
		{
			public static bool Prefix(ref bool __result)
			{
				if (!IsClient)
					return true;
				__result = true;
				return false;
			}
		}

		// cargo pods and landers would be made on this client only

		/// <summary>The Deploy button of a client: the host drops the pods (OrbitalDeploySyncer).</summary>
		[HarmonyPatch(typeof(OrbitalDeployCargoModule.StatesInstance), nameof(OrbitalDeployCargoModule.StatesInstance.EmptyCargo))]
		public static class OrbitalDeployCargoModule_EmptyCargo_Patch
		{
			public static bool Prefix(OrbitalDeployCargoModule.StatesInstance __instance)
			{
				if (!IsClient)
					return true;
				if (__instance.gameObject.TryGetComponent<OrbitalDeploySyncer>(out var syncer))
					syncer.RequestDeploy();
				return false;
			}
		}

		/// <summary>The Auto-deploy toggle of a client: the host's value comes back (OrbitalDeploySyncer).</summary>
		[HarmonyPatch(typeof(OrbitalDeployCargoModule.StatesInstance), nameof(OrbitalDeployCargoModule.StatesInstance.AutoDeploy), MethodType.Setter)]
		public static class OrbitalDeployCargoModule_AutoDeploy_Patch
		{
			public static bool Prefix(OrbitalDeployCargoModule.StatesInstance __instance, bool value)
			{
				if (!IsClient)
					return true;
				if (__instance.gameObject.TryGetComponent<OrbitalDeploySyncer>(out var syncer))
					syncer.RequestAutoDeploy(value);
				return false;
			}
		}

		[HarmonyPatch(typeof(OrbitalDeployCargoModule.StatesInstance), nameof(OrbitalDeployCargoModule.StatesInstance.DeployCargoPods))]
		public static class OrbitalDeployCargoModule_DeployCargoPods_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		/// <summary>
		/// A client's player placed a Pioneer or Scout lander (the place tool's callback): the host deploys it
		/// (LanderDeploySyncer).
		/// </summary>
		[HarmonyPatch(typeof(JettisonableCargoModule.StatesInstance), nameof(JettisonableCargoModule.StatesInstance.OnLanderPlaced))]
		public static class JettisonableCargoModule_OnLanderPlaced_Patch
		{
			public static bool Prefix(JettisonableCargoModule.StatesInstance __instance, int cell)
			{
				if (!IsClient)
					return true;
				if (__instance.gameObject.TryGetComponent<LanderDeploySyncer>(out var syncer))
					syncer.ClientPlaced(__instance, cell);
				return false;
			}
		}

		/// <summary>
		/// The lander leaves its module: on a client only when the host's did (LanderDeploySyncer), and the host tells its
		/// clients which lander it was; what the host's moves into its lander goes with it, not as stores.
		/// </summary>
		[HarmonyPatch(typeof(JettisonableCargoModule.StatesInstance), nameof(JettisonableCargoModule.StatesInstance.FinalDeploy))]
		public static class JettisonableCargoModule_FinalDeploy_Patch
		{
			public static bool Prefix(JettisonableCargoModule.StatesInstance __instance, out GameObject __state)
			{
				__state = __instance.landerContainer.FindFirst(__instance.def.landerPrefabID);
				if (!IsClient)
				{
					LanderDeploySyncer.HostDeployStarts();
					return true;
				}
				return __instance.gameObject.TryGetComponent<LanderDeploySyncer>(out var syncer) && syncer.ClientMayDeploy;
			}

			public static void Postfix(JettisonableCargoModule.StatesInstance __instance, GameObject __state)
			{
				if (MultiplayerSession.IsHostInSession && __instance.gameObject.TryGetComponent<LanderDeploySyncer>(out var syncer))
					syncer.HostDeployed(__instance, __state);
			}

			public static void Finalizer() => LanderDeploySyncer.HostDeployEnds();
		}

		/// <summary>The cells the exhaust breaks come from the host by the normal world sync.</summary>
		[HarmonyPatch(typeof(LaunchableRocketCluster.States), nameof(LaunchableRocketCluster.States.DoWorldDamage))]
		public static class LaunchableRocketCluster_DoWorldDamage_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		// crew orders and assignments: the host decides, the mod sends its assignments

		[HarmonyPatch(typeof(PassengerRocketModule), nameof(PassengerRocketModule.RefreshOrders))]
		public static class PassengerRocketModule_RefreshOrders_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		[HarmonyPatch(typeof(PassengerRocketModule), nameof(PassengerRocketModule.ClearMinionAssignments))]
		public static class PassengerRocketModule_ClearMinionAssignments_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		[HarmonyPatch(typeof(PassengerRocketModule), nameof(PassengerRocketModule.RemovePassengersOnOtherWorlds))]
		public static class PassengerRocketModule_RemovePassengersOnOtherWorlds_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		[HarmonyPatch(typeof(AssignmentManager), nameof(AssignmentManager.MinionMigration))]
		public static class AssignmentManager_MinionMigration_Patch
		{
			public static bool Prefix() => !IsClient;
		}

		/// <summary>
		/// Runs on a client at every landing (the RocketOnGround tag); the rest of it (operational flag,
		/// storages, status) must run there too, but its Unassign must not go to the host as a client's
		/// order: the host unassigns by itself and sends that.
		/// </summary>
		[HarmonyPatch(typeof(RocketUsageRestriction), nameof(RocketUsageRestriction.RestrictUsage))]
		public static class RocketUsageRestriction_RestrictUsage_Patch
		{
			public static void Prefix(out bool __state)
			{
				__state = AssignmentPacket.IsApplying;
				if (IsClient)
					AssignmentPacket.IsApplying = true;
			}

			public static void Finalizer(bool __state) => AssignmentPacket.IsApplying = __state;
		}

		/// <summary>Self-destruct runs on the host only; its clients remove the rocket when the host's is gone.</summary>
		[HarmonyPatch(typeof(CraftModuleInterface), nameof(CraftModuleInterface.CompleteSelfDestruct))]
		public static class CraftModuleInterface_CompleteSelfDestruct_Patch
		{
			public static bool Prefix() => !IsClient;

			public static void Postfix(CraftModuleInterface __instance) => __instance.GetComponent<RocketSyncer>()?.HostSelfDestructed();
		}

		/// <summary>The self-destruct button after its warning: a request to the host.</summary>
		[HarmonyPatch(typeof(SelfDestructButtonSideScreen), nameof(SelfDestructButtonSideScreen.TriggerDestruct))]
		public static class SelfDestructButtonSideScreen_TriggerDestruct_Patch
		{
			public static bool Prefix(SelfDestructButtonSideScreen __instance)
			{
				if (!IsClient)
					return true;
				if (__instance.acknowledgeWarnings)
				{
					RocketFlight.Request(__instance.craftInterface != null ? __instance.craftInterface.GetComponent<Clustercraft>() : null, RocketFlightRequest.SelfDestruct);
					__instance.acknowledgeWarnings = false;
				}
				else
					__instance.acknowledgeWarnings = true;
				__instance.Refresh();
				return false;
			}
		}

		/// <summary>
		/// A rocket flies into the open Temporal Tear (its side screen): the host runs it, a client's click is a request.
		/// The tear removes the rocket and its crew in space, so the clients are told to remove theirs.
		/// </summary>
		[HarmonyPatch(typeof(TemporalTear), nameof(TemporalTear.ConsumeCraft))]
		public static class TemporalTear_ConsumeCraft_Patch
		{
			public static bool Prefix(TemporalTear __instance, Clustercraft craft, out bool __state)
			{
				__state = false;
				if (IsClient)
				{
					RocketFlight.Request(craft, RocketFlightRequest.EnterTear);
					return false;
				}
				// what ConsumeCraft checks before it removes the rocket and its crew
				__state = MultiplayerSession.IsHostInSession && craft != null && __instance.m_open && craft.Location == __instance.Location
					&& !craft.IsFlightInProgress() && TemporalTear.HasDuplicantOnBoard(craft);
				return true;
			}

			public static void Postfix(Clustercraft craft, bool __state)
			{
				if (__state)
					craft.GetComponent<RocketSyncer>()?.SendEnteredTear();
			}
		}

		// ------------------------------------------------------------------ client: clicks become requests

		[HarmonyPatch(typeof(LaunchButtonSideScreen), nameof(LaunchButtonSideScreen.TriggerLaunch))]
		public static class LaunchButtonSideScreen_TriggerLaunch_Patch
		{
			public static void Prefix() => RocketFlight.FromLaunchButton = IsClient;

			public static void Finalizer() => RocketFlight.FromLaunchButton = false;
		}

		/// <summary>Cluster map, clear destination, "land here": on a client only these call it for a rocket or a launcher (RailGunSyncer).</summary>
		[HarmonyPatch(typeof(ClusterDestinationSelector), nameof(ClusterDestinationSelector.SetDestination))]
		public static class ClusterDestinationSelector_SetDestination_Patch
		{
			public static bool Prefix(ClusterDestinationSelector __instance, AxialI location)
			{
				if (!IsClient || RocketModuleOps.Replaying || RocketFlight.Applying)
					return true;
				if (__instance is RocketClusterDestinationSelector)
				{
					RocketFlight.Request(__instance.GetComponent<Clustercraft>(), RocketFlightRequest.Destination, hex: location);
					return false;
				}
				if (!__instance.TryGetComponent<RailGunSyncer>(out var gun) || gun.Applying)
					return true;
				gun.RequestDestination(location);
				return false;
			}
		}

		[HarmonyPatch(typeof(RocketClusterDestinationSelector), nameof(RocketClusterDestinationSelector.SetDestinationPad))]
		public static class RocketClusterDestinationSelector_SetDestinationPad_Patch
		{
			public static bool Prefix(RocketClusterDestinationSelector __instance, LaunchPad pad)
			{
				if (!IsClient || RocketModuleOps.Replaying || RocketFlight.Applying)
					return true;
				RocketFlight.Request(__instance.GetComponent<Clustercraft>(), RocketFlightRequest.DestinationPad, pad: pad);
				return false;
			}
		}

		[HarmonyPatch(typeof(RocketClusterDestinationSelector), nameof(RocketClusterDestinationSelector.Repeat), MethodType.Setter)]
		public static class RocketClusterDestinationSelector_Repeat_Patch
		{
			public static bool Prefix(RocketClusterDestinationSelector __instance, bool value)
			{
				if (!IsClient || RocketFlight.Applying)
					return true;
				RocketFlight.Request(__instance.GetComponent<Clustercraft>(), RocketFlightRequest.Repeat, flag: value);
				return false;
			}
		}

		/// <summary>The crew call button: a request to the host (the call itself still runs on a client from the game's own events).</summary>
		[HarmonyPatch(typeof(SummonCrewSideScreen), nameof(SummonCrewSideScreen.ToggleCrewRequestState))]
		public static class SummonCrewSideScreen_ToggleCrewRequestState_Patch
		{
			public static bool Prefix(SummonCrewSideScreen __instance)
			{
				if (!IsClient)
					return true;
				var passengers = __instance.craftModuleInterface != null ? __instance.craftModuleInterface.GetPassengerModule() : null;
				if (passengers == null)
					return false;
				bool call = passengers.PassengersRequested != PassengerRocketModule.RequestCrewState.Request;
				RocketFlight.Request(__instance.craftModuleInterface.GetComponent<Clustercraft>(), RocketFlightRequest.CrewBoard, flag: call);
				return false;
			}
		}

		/// <summary>The control station's "restrict when grounded" (RocketRestrictionSideScreen); the game never synced it.</summary>
		[HarmonyPatch(typeof(RocketControlStation), nameof(RocketControlStation.RestrictWhenGrounded), MethodType.Setter)]
		public static class RocketControlStation_RestrictWhenGrounded_Patch
		{
			public static bool Prefix(RocketControlStation __instance, bool value) => RocketFlight.ClientMaySetRestriction(__instance, value);

			public static void Postfix(RocketControlStation __instance, bool value) => RocketFlight.OnHostRestrictionSet(__instance, value);
		}

		// ------------------------------------------------------------------ crew (see RocketCrew)

		[HarmonyPatch(typeof(AssignmentGroup), nameof(AssignmentGroup.AddMember))]
		public static class AssignmentGroup_AddMember_Patch
		{
			public static void Postfix(AssignmentGroup __instance, IAssignableIdentity member) => RocketCrew.OnHostChanged(__instance, member, true);
		}

		[HarmonyPatch(typeof(AssignmentGroup), nameof(AssignmentGroup.RemoveMember))]
		public static class AssignmentGroup_RemoveMember_Patch
		{
			public static void Postfix(AssignmentGroup __instance, IAssignableIdentity member) => RocketCrew.OnHostChanged(__instance, member, false);
		}

		[HarmonyPatch(typeof(AssignmentGroupController), nameof(AssignmentGroupController.SetMember))]
		public static class AssignmentGroupController_SetMember_Patch
		{
			public static bool Prefix(AssignmentGroupController __instance, MinionAssignablesProxy minion, bool isAllowed)
				=> RocketCrew.ClientMaySetMember(__instance, minion, isAllowed);
		}
	}
}
