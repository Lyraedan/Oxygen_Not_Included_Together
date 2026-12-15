using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Rockets;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	/// <summary>
	/// Payloads (a rocket's debris, orbital cargo pods, interplanetary launcher shots) are the host's: it makes them,
	/// a client follows them (<see cref="PayloadSyncer"/>).
	/// </summary>
	internal static class PayloadPatches
	{
		[HarmonyPatch(typeof(DebrisPayloadConfig), nameof(DebrisPayloadConfig.CreatePrefab))]
		public static class DebrisPayloadConfig_CreatePrefab_Patch
		{
			public static void Postfix(GameObject __result) => __result.AddOrGet<PayloadSyncer>();
		}

		[HarmonyPatch(typeof(RailGunPayloadConfig), nameof(RailGunPayloadConfig.CreatePrefab))]
		public static class RailGunPayloadConfig_CreatePrefab_Patch
		{
			public static void Postfix(GameObject __result) => __result.AddOrGet<PayloadSyncer>();
		}

		/// <summary>Where the host's game sends a payload: its clients send theirs the same way (PayloadSyncer).</summary>
		[HarmonyPatch(typeof(RailGunPayload.StatesInstance), nameof(RailGunPayload.StatesInstance.Travel))]
		public static class RailGunPayload_Travel_Patch
		{
			public static void Postfix(RailGunPayload.StatesInstance __instance, AxialI source, AxialI destination)
			{
				if (MultiplayerSession.IsHost && __instance.gameObject.TryGetComponent<PayloadSyncer>(out var payload))
					payload.HostRoute(source, destination, false, 0f);
			}
		}

		[HarmonyPatch(typeof(RailGunPayload.StatesInstance), nameof(RailGunPayload.StatesInstance.Launch))]
		public static class RailGunPayload_Launch_Patch
		{
			public static void Postfix(RailGunPayload.StatesInstance __instance, AxialI source, AxialI destination)
			{
				if (MultiplayerSession.IsHost && __instance.gameObject.TryGetComponent<PayloadSyncer>(out var payload))
					payload.HostRoute(source, destination, true, __instance.takeoffVelocity);
			}
		}

		/// <summary>
		/// The launcher's shot comes from the host (its spawn broadcast); a client's own would be a second one. Its
		/// material is the host's (the launcher's storage, StorageSyncer); its radbolts go here as on the host.
		/// </summary>
		[HarmonyPatch(typeof(RailGun), nameof(RailGun.LaunchProjectile))]
		public static class RailGun_LaunchProjectile_Patch
		{
			public static bool Prefix(RailGun __instance)
			{
				if (!MultiplayerSession.IsClient)
					return true;
				__instance.particleStorage.ConsumeAndGet(__instance.smi.EnergyCost());
				return false;
			}
		}

		/// <summary>
		/// A destroyed rocket's interior: the host puts what is in it into debris payloads, which come here as the
		/// host's. On a client its loose items and dupes go, as they do into the debris on the host.
		/// </summary>
		[HarmonyPatch(typeof(WorldContainer), nameof(WorldContainer.TransferResourcesToDebris))]
		public static class WorldContainer_TransferResourcesToDebris_Patch
		{
			public static bool Prefix(WorldContainer __instance)
			{
				if (!MultiplayerSession.IsClient)
					return true;
				var entries = ListPool<ScenePartitionerEntry, FunctionScope>.Allocate();
				GameScenePartitioner.Instance.GatherEntries((int)__instance.minimumBounds.x, (int)__instance.minimumBounds.y,
					__instance.Width, __instance.Height, GameScenePartitioner.Instance.pickupablesLayer, entries);
				foreach (var entry in entries)
				{
					if (entry.obj is Pickupable item && item != null)
						Util.KDestroyGameObject(item.gameObject);
				}
				entries.Recycle();
				return false;
			}
		}

		/// <summary>The Empty / Cancel Empty button of a landed payload on a client: dupes work on the host, whose order comes back.</summary>
		[HarmonyPatch(typeof(DropAllWorkable), nameof(DropAllWorkable.DropAll))]
		public static class DropAllWorkable_DropAll_Patch
		{
			public static bool Prefix(DropAllWorkable __instance)
			{
				if (!MultiplayerSession.IsClient || !__instance.TryGetComponent<PayloadSyncer>(out var payload) || payload.ApplyingEmpty)
					return true;
				payload.RequestEmpty();
				return false;
			}
		}
	}
}
