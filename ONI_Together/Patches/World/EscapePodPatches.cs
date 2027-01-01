using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Rockets;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	/// <summary>
	/// Landers that bring a dupe down (see <see cref="DupeLanderSyncer"/>): escape pods of a habitat destroyed in space,
	/// whose host's pods are the ones, and the Pioneer module's lander. A client's dupe comes out when the host's does.
	/// </summary>
	internal static class EscapePodPatches
	{
		[HarmonyPatch(typeof(EscapePodConfig), nameof(EscapePodConfig.CreatePrefab))]
		public static class EscapePodConfig_CreatePrefab_Patch
		{
			public static void Postfix(GameObject __result)
			{
				if (__result == null)
					return;
				__result.AddOrGet<NetworkIdentity>();
				__result.AddOrGet<DupeLanderSyncer>();
			}
		}

		[HarmonyPatch(typeof(PioneerLanderConfig), nameof(PioneerLanderConfig.CreatePrefab))]
		public static class PioneerLanderConfig_CreatePrefab_Patch
		{
			public static void Postfix(GameObject __result)
			{
				if (__result == null)
					return;
				__result.AddOrGet<NetworkIdentity>();
				__result.AddOrGet<DupeLanderSyncer>();
			}
		}

		/// <summary>
		/// The host tells its clients which pod holds which dupe. A client makes no pods of its own: it made the
		/// host's when they came (each peer would give its pods new NetIds and pick the destination from what it
		/// has revealed).
		/// </summary>
		[HarmonyPatch(typeof(WorldContainer), nameof(WorldContainer.SpacePodAllDupes))]
		public static class WorldContainer_SpacePodAllDupes_Patch
		{
			public static bool Prefix(WorldContainer __instance, AxialI sourceLocation, SimHashes podElement)
			{
				if (!__instance.TryGetComponent<RocketSyncer>(out var syncer))
					return true;
				if (MultiplayerSession.IsClient)
					return false;
				// the pods go to the clients when the interior is down (ClusterManager_DestoryRocketInteriorWorld_Patch)
				if (MultiplayerSession.IsHostInSession)
					syncer.HostPodsBegin(__instance, sourceLocation, podElement);
				return true;
			}
		}

		/// <summary>The host's landing cell; a client's pod that still holds its dupe waits just above the ground.</summary>
		[HarmonyPatch(typeof(TravellingCargoLander.StatesInstance), nameof(TravellingCargoLander.StatesInstance.LandingUpdate))]
		public static class TravellingCargoLander_LandingUpdate_Patch
		{
			public static void Postfix(TravellingCargoLander.StatesInstance __instance)
			{
				if (MultiplayerSession.InActiveSession && __instance.gameObject.TryGetComponent<DupeLanderSyncer>(out var pod))
					pod.OnLandingTick(__instance);
			}
		}

		/// <summary>
		/// A Pioneer or Scout module's lander coming down. Its exhaust is the host's, which reaches a client by the world
		/// sync, so a client's lander makes none. A client's Pioneer lander that still holds its dupe waits just above the ground.
		/// </summary>
		[HarmonyPatch(typeof(CargoLander.StatesInstance), nameof(CargoLander.StatesInstance.LandingUpdate))]
		public static class CargoLander_LandingUpdate_Patch
		{
			public static void Prefix(CargoLander.StatesInstance __instance)
			{
				if (MultiplayerSession.IsClient)
					__instance.exhaustEmitRate = 0f;
			}

			public static void Postfix(CargoLander.StatesInstance __instance)
			{
				if (MultiplayerSession.InActiveSession && __instance.gameObject.TryGetComponent<DupeLanderSyncer>(out var lander))
					lander.OnLandingTick(__instance);
			}
		}

		/// <summary>A client's lander lets its dupe out when the host's does; the host's tells its clients which dupe it is.</summary>
		[HarmonyPatch(typeof(CargoDropperMinion.StatesInstance), nameof(CargoDropperMinion.StatesInstance.JettisonCargo))]
		public static class CargoDropperMinion_JettisonCargo_Patch
		{
			public static bool Prefix(CargoDropperMinion.StatesInstance __instance)
			{
				if (!__instance.gameObject.TryGetComponent<DupeLanderSyncer>(out var lander))
					return true;
				if (MultiplayerSession.IsClient && !lander.ClientMayRelease)
					return false;
				if (MultiplayerSession.InActiveSession)
					DupeLanderSyncer.Releasing = lander;
				return true;
			}

			public static void Finalizer() => DupeLanderSyncer.Releasing = null;
		}

		/// <summary>
		/// A dupe taken out of storage is a new object; it registers its NetId when it spawns, a frame later, and the
		/// effects restored here went to the clients with NetId 0. On the host it registers now. A lander's dupe is
		/// announced to the clients here, before the packets about it; a base-game rocket seat (<see cref="RocketSeatSyncer"/>)
		/// notes its dupe's NetId for them. On a client the dupe takes the host's NetId here.
		/// </summary>
		[HarmonyPatch(typeof(MinionStorage), nameof(MinionStorage.CopyMinion), new[] { typeof(StoredMinionIdentity), typeof(MinionIdentity) })]
		public static class MinionStorage_CopyMinion_Patch
		{
			public static void Prefix(MinionIdentity dest_id)
			{
				if (dest_id == null)
					return;
				if (MultiplayerSession.IsHostInSession)
				{
					dest_id.gameObject.AddOrGet<NetworkIdentity>().RegisterIdentity();
					DupeLanderSyncer.Releasing?.HostReleases(dest_id);
					RocketSeatSyncer.Releasing?.HostReleases(dest_id);
				}
				else if (MultiplayerSession.IsClient)
				{
					DupeLanderSyncer.Releasing?.ClientReleases(dest_id);
					RocketSeatSyncer.Releasing?.ClientReleases(dest_id);
				}
			}
		}

		/// <summary>
		/// The host's Pioneer lander, in its module's storage, takes its dupe (the callback of the deploy's move chore): the
		/// dupe the game serializes is the one the clients put in theirs (LanderDeploySyncer).
		/// </summary>
		[HarmonyPatch(typeof(MinionStorage), nameof(MinionStorage.SerializeMinion))]
		public static class MinionStorage_SerializeMinion_Patch
		{
			public static void Prefix(MinionStorage __instance, GameObject minion)
			{
				var module = __instance.transform.parent;
				if (MultiplayerSession.IsHostInSession && module != null && module.TryGetComponent<LanderDeploySyncer>(out var syncer)
					&& minion.TryGetComponent<MinionIdentity>(out var dupe))
					syncer.HostLoadsDupe(dupe);
			}
		}
	}
}
