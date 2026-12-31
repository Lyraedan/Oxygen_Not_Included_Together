using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Rockets;
using System.Collections.Generic;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	/// <summary>
	/// Rocket side-screen operations (see <see cref="RocketModuleOps"/>): the host sends each one to the
	/// clients; on a client the game methods run only while it replays the host, and the side-screen
	/// clicks become requests to the host.
	/// </summary>
	internal static class RocketBuildPatches
	{
		[HarmonyPatch(typeof(LaunchPad), nameof(LaunchPad.OnSpawn))]
		public static class LaunchPad_OnSpawn_Patch
		{
			public static void Postfix(LaunchPad __instance) => __instance.gameObject.AddOrGet<LaunchPadSyncer>();
		}

		/// <summary>
		/// A landed rocket's pad moves cargo between the rocket and its ports (LaunchPadMaterialDistributor) on the host.
		/// A client's pad works out the same state (loading, unloading, transfer complete) from the host's cargo bays and
		/// port buffers, which are synced, but moves nothing: <see cref="Pickupable_Take_Patch"/> takes
		/// nothing while <see cref="ClientDryRun"/> is set.
		/// </summary>
		[HarmonyPatch]
		public static class LaunchPadMaterialDistributor_Transfer_Patch
		{
			internal static bool ClientDryRun { get; private set; }

			[HarmonyTargetMethods]
			internal static IEnumerable<System.Reflection.MethodBase> TargetMethods()
			{
				yield return AccessTools.Method(typeof(LaunchPadMaterialDistributor.Instance), nameof(LaunchPadMaterialDistributor.Instance.EmptyRocket));
				yield return AccessTools.Method(typeof(LaunchPadMaterialDistributor.Instance), nameof(LaunchPadMaterialDistributor.Instance.FillRocket));
			}

			public static void Prefix() => ClientDryRun = MultiplayerSession.IsClient;

			public static void Finalizer() => ClientDryRun = false;
		}

		[HarmonyPatch(typeof(Pickupable), nameof(Pickupable.Take))]
		public static class Pickupable_Take_Patch
		{
			public static bool Prefix(ref Pickupable __result)
			{
				if (!LaunchPadMaterialDistributor_Transfer_Patch.ClientDryRun)
					return true;
				__result = null;
				return false;
			}
		}

		[HarmonyPatch(typeof(LaunchPad), nameof(LaunchPad.AddBaseModule))]
		public static class LaunchPad_AddBaseModule_Patch
		{
			public static bool Prefix(ref GameObject __result)
			{
				if (RocketModuleOps.MayRun(nameof(LaunchPad.AddBaseModule)))
					return true;
				__result = null;
				return false;
			}

			public static void Postfix(LaunchPad __instance, BuildingDef moduleDefID, IList<Tag> elements, GameObject __result)
				=> RocketModuleOps.OnHostNewRocket(__instance, moduleDefID, elements, __result);
		}

		[HarmonyPatch(typeof(ReorderableBuilding), nameof(ReorderableBuilding.AddModule))]
		public static class ReorderableBuilding_AddModule_Patch
		{
			public static bool Prefix(ReorderableBuilding __instance, ref GameObject __result, out int __state)
			{
				__state = __instance.GetNetId();
				if (RocketModuleOps.MayRun(nameof(ReorderableBuilding.AddModule)))
					return true;
				__result = null;
				return false;
			}

			public static void Postfix(ReorderableBuilding __instance, BuildingDef def, IList<Tag> buildMaterials, GameObject __result, int __state)
				=> RocketModuleOps.OnHostModuleOp(RocketModuleOpKind.AddModule, __instance, __state, def, buildMaterials, __result);
		}

		[HarmonyPatch(typeof(ReorderableBuilding), nameof(ReorderableBuilding.ConvertModule))]
		public static class ReorderableBuilding_ConvertModule_Patch
		{
			public static bool Prefix(ReorderableBuilding __instance, ref GameObject __result, out int __state)
			{
				__state = __instance.GetNetId();
				if (RocketModuleOps.MayRun(nameof(ReorderableBuilding.ConvertModule)))
					return true;
				__result = null;
				return false;
			}

			public static void Postfix(ReorderableBuilding __instance, BuildingDef toModule, IList<Tag> materials, GameObject __result, int __state)
				=> RocketModuleOps.OnHostModuleOp(RocketModuleOpKind.Convert, __instance, __state, toModule, materials, __result);
		}

		[HarmonyPatch(typeof(ReorderableBuilding), nameof(ReorderableBuilding.SwapWithAbove))]
		public static class ReorderableBuilding_SwapWithAbove_Patch
		{
			public static bool Prefix(ReorderableBuilding __instance, out Vector2I __state)
			{
				__state = new Vector2I(__instance.GetNetId(), Grid.PosToCell(__instance));
				return RocketModuleOps.MayRun(nameof(ReorderableBuilding.SwapWithAbove));
			}

			public static void Postfix(ReorderableBuilding __instance, Vector2I __state)
				=> RocketModuleOps.OnHostSwap(__instance, __state.x, __state.y);
		}

		/// <summary>SwapWithBelow is the SwapWithAbove of the module below, which sends the move itself.</summary>
		[HarmonyPatch(typeof(ReorderableBuilding), nameof(ReorderableBuilding.SwapWithBelow))]
		public static class ReorderableBuilding_SwapWithBelow_Patch
		{
			public static bool Prefix() => RocketModuleOps.MayRun(nameof(ReorderableBuilding.SwapWithBelow));
		}

		/// <summary>A module finished from its ghost joins the ghost's rocket here (vanilla); the host then sends its NetId.</summary>
		[HarmonyPatch(typeof(RocketModuleCluster), nameof(RocketModuleCluster.OnNewConstruction))]
		public static class RocketModuleCluster_OnNewConstruction_Patch
		{
			public static void Postfix(RocketModuleCluster __instance) => RocketModuleOps.OnHostModuleBuilt(__instance);
		}

		/// <summary>
		/// The cargo, fuel, oxidizer, radbolts, drill diamonds and data banks of a rocket module are the host's, and so
		/// are the artifact in an artifact bay (<see cref="ArtifactModuleSyncer"/>) and the lander and rover of a Pioneer or
		/// Scout module (<see cref="LanderDeploySyncer"/>). Not here: critters and habitats (their conduit buffers).
		/// </summary>
		[HarmonyPatch(typeof(RocketModuleCluster), nameof(RocketModuleCluster.OnSpawn))]
		public static class RocketModuleCluster_OnSpawn_Patch
		{
			public static void Postfix(RocketModuleCluster __instance)
			{
				var go = __instance.gameObject;
				if (go.TryGetComponent<ArtifactModule>(out _))
				{
					go.AddOrGet<ArtifactModuleSyncer>();
					return;
				}
				if (go.GetDef<OrbitalDeployCargoModule.Def>() != null)
					go.AddOrGet<OrbitalDeploySyncer>();
				if (go.GetDef<JettisonableCargoModule.Def>() != null)
					go.AddOrGet<LanderDeploySyncer>();
				if (go.GetComponents<Storage>().Length > 1)
					return;
				// fuel, oxidizer and radbolt tanks, cargo bays, the robo pilot's data banks, the drill's diamonds,
				// hex collectors (cargo bays and the data bank module take what lies in their hex), the orbital cargo module
				if (go.TryGetComponent<FuelTank>(out _) || go.TryGetComponent<OxidizerTank>(out _) || go.TryGetComponent<HEPFuelTank>(out _)
					|| go.TryGetComponent<CargoBayCluster>(out _) || go.TryGetComponent<RoboPilotModule>(out _)
					|| go.GetDef<ResourceHarvestModule.Def>() != null || go.GetDef<RocketModuleHexCellCollector.Def>() != null
					|| go.GetDef<OrbitalDeployCargoModule.Def>() != null)
					go.AddOrGet<RocketModuleStorageSyncer>();
			}
		}

		/// <summary>The game's Empty Storage button of a cargo bay, but the host empties it: a client's own drop would spill only its copy.</summary>
		[HarmonyPatch(typeof(CargoBayCluster), nameof(CargoBayCluster.OnRefreshUserMenu))]
		public static class CargoBayCluster_OnRefreshUserMenu_Patch
		{
			public static bool Prefix(CargoBayCluster __instance)
			{
				if (!MultiplayerSession.InActiveSession || !__instance.TryGetComponent<RocketModuleStorageSyncer>(out var syncer))
					return true;
				var button = new KIconButtonMenu.ButtonInfo("action_empty_contents", global::STRINGS.UI.USERMENUACTIONS.EMPTYSTORAGE.NAME,
					syncer.Empty, Action.NumActions, null, null, null, global::STRINGS.UI.USERMENUACTIONS.EMPTYSTORAGE.TOOLTIP);
				Game.Instance.userMenu.AddButton(__instance.gameObject, button);
				return false;
			}
		}

		/// <summary>
		/// The rocket build / add / change module button on a client: a request to the host. The module list closes,
		/// as it does when the game selects the new module, so a second click does not ask again.
		/// </summary>
		[HarmonyPatch(typeof(SelectModuleSideScreen), nameof(SelectModuleSideScreen.OrderBuildSelectedModule))]
		public static class SelectModuleSideScreen_OrderBuildSelectedModule_Patch
		{
			public static bool Prefix(SelectModuleSideScreen __instance)
			{
				if (!MultiplayerSession.IsClient)
					return true;
				RocketModuleOps.RequestFromSideScreen(__instance);
				DetailsScreen.Instance?.ClearSecondarySideScreen();
				return false;
			}
		}

		/// <summary>The debug auto-rocket button builds through methods a client may not run: the host only.</summary>
		[HarmonyPatch(typeof(AutoRocketUtility), nameof(AutoRocketUtility.StartAutoRocket))]
		public static class AutoRocketUtility_StartAutoRocket_Patch
		{
			public static bool Prefix() => RocketModuleOps.MayRun(nameof(AutoRocketUtility.StartAutoRocket));
		}

		[HarmonyPatch(typeof(RocketModuleSideScreen), nameof(RocketModuleSideScreen.ClickSwapUp))]
		public static class RocketModuleSideScreen_ClickSwapUp_Patch
		{
			public static bool Prefix(RocketModuleSideScreen __instance)
			{
				if (!MultiplayerSession.IsClient)
					return true;
				RocketModuleOps.RequestSwap(__instance.reorderable, up: true);
				return false;
			}
		}

		[HarmonyPatch(typeof(RocketModuleSideScreen), nameof(RocketModuleSideScreen.ClickSwapDown))]
		public static class RocketModuleSideScreen_ClickSwapDown_Patch
		{
			public static bool Prefix(RocketModuleSideScreen __instance)
			{
				if (!MultiplayerSession.IsClient)
					return true;
				RocketModuleOps.RequestSwap(__instance.reorderable, up: false);
				return false;
			}
		}

		/// <summary>
		/// A client makes no interior of its own when a habitat's door spawns: the id and place the game picks
		/// depend on that peer's worlds in that frame. The rocket's syncer makes it where the host's is.
		/// </summary>
		[HarmonyPatch(typeof(ClusterManager), nameof(ClusterManager.CreateRocketInteriorWorld))]
		public static class ClusterManager_CreateRocketInteriorWorld_Patch
		{
			public static bool Prefix(GameObject craft_go, string interiorTemplateName, System.Action callback, ref WorldContainer __result)
			{
				if (!MultiplayerSession.IsClient || craft_go == null || !craft_go.TryGetComponent<RocketSyncer>(out var syncer))
					return true;
				syncer.ClientAsksInterior(interiorTemplateName, callback);
				__result = null;
				return false;
			}
		}

		/// <summary>
		/// A door that is removed before its interior came (a client, see above) has none to take down. On the host,
		/// the escape pods the interior's dupes went into go to the clients now, then a self-destruct that waits for them.
		/// </summary>
		[HarmonyPatch(typeof(ClusterManager), nameof(ClusterManager.DestoryRocketInteriorWorld))]
		public static class ClusterManager_DestoryRocketInteriorWorld_Patch
		{
			public static bool Prefix(int world_id) => world_id >= 0;

			public static void Postfix(ClustercraftExteriorDoor door)
			{
				if (MultiplayerSession.IsHostInSession)
					RocketSyncer.Of(door)?.HostInteriorDestroyed();
			}
		}

		/// <summary>
		/// A lander module's lander and rover on a client are copies (LanderDeploySyncer): when the module goes, they go
		/// without leaving material here (the module spawns it from them); the host's material reaches the client as a spawn.
		/// </summary>
		[HarmonyPatch(typeof(BuildingInternalConstructor.Instance), nameof(BuildingInternalConstructor.Instance.OnCleanUp))]
		public static class BuildingInternalConstructor_OnCleanUp_Patch
		{
			public static void Prefix(BuildingInternalConstructor.Instance __instance)
			{
				if (!MultiplayerSession.IsClient)
					return;
				foreach (string outputID in __instance.def.outputIDs)
				{
					var copy = __instance.storage.FindFirst(outputID);
					if (copy == null)
						continue;
					// out of the storage now: a deleted object stays in it until the frame ends, and OnCleanUp looks there next
					__instance.storage.Remove(copy);
					copy.DeleteObject();
				}
			}
		}
	}
}
