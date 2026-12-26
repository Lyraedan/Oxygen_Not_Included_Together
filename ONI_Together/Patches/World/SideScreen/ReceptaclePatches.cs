using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Networking.Rockets;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
    /// <summary>
    /// Patches for SingleEntityReceptacle synchronization (planters, incubators selecting items)
    /// </summary>
    [HarmonyPatch(typeof(SingleEntityReceptacle), nameof(SingleEntityReceptacle.OnSpawn))]
    public static class SingleEntityReceptacle_OnSpawn_Patch
    {
        public static void Postfix(SingleEntityReceptacle __instance)
        {
		using var _ = Profiler.Scope();

            var receptacleIdentity = __instance.gameObject.AddOrGet<NetworkIdentity>();
            receptacleIdentity.RegisterIdentity();

            if (__instance is PlantablePlot plot && plot != null)
                plot.gameObject.AddOrGet<PlantPlotSyncer>();
        }
    }

    /// <summary>The Remove button of a rocket's artifact bay on a client: the host lets the artifact out (ArtifactModuleSyncer).</summary>
    [HarmonyPatch(typeof(SingleEntityReceptacle), nameof(SingleEntityReceptacle.OrderRemoveOccupant))]
    public static class SingleEntityReceptacle_OrderRemoveOccupant_Patch
    {
        public static bool Prefix(SingleEntityReceptacle __instance)
        {
            if (!MultiplayerSession.IsClient || !__instance.TryGetComponent<ArtifactModuleSyncer>(out var bay))
                return true;
            bay.RequestRemove();
            return false;
        }
    }

    [HarmonyPatch(typeof(SingleEntityReceptacle), nameof(SingleEntityReceptacle.CreateOrder))]
	public static class SingleEntityReceptacle_CreateOrder_Patch
	{
		public static bool Prefix(SingleEntityReceptacle __instance)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession) return true;
			if (__instance is PlantablePlot) return true; // PlantPlotPatches owns plant plots
			if (MultiplayerSession.IsHost) return true;
			return false; // Client: skip CreateOrder to prevent preview plant; Postfix still sends packet
		}

		public static void Postfix(SingleEntityReceptacle __instance, Tag entityTag, Tag additionalFilterTag)
		{
			using var _ = Profiler.Scope();

            if (BuildingConfigPacket.IsApplyingPacket) return;
			if (!MultiplayerSession.InActiveSession) return;
			if (__instance == null || __instance.IsNullOrDestroyed()) return;
			if (__instance is PlantablePlot) return; // PlantPlotPatches owns plant plots

            var identity = __instance.gameObject.GetComponent<NetworkIdentity>();
			if (!identity)
				return;

            var packetEntity = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = "ReceptacleEntityTag".GetHashCode(),
				Value = 0,
				ConfigType = BuildingConfigType.String,
				StringValue = entityTag.IsValid ? entityTag.Name : ""
			};

            var packetFilter = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = "ReceptacleFilterTag".GetHashCode(),
				Value = 0,
				ConfigType = BuildingConfigType.String,
				StringValue = additionalFilterTag.IsValid ? additionalFilterTag.Name : ""
			};

            if (MultiplayerSession.IsHost)
			{
				PacketSender.SendToAllClients(packetEntity);
				PacketSender.SendToAllClients(packetFilter);
			}
			else
			{
				PacketSender.SendToHost(packetEntity);
				PacketSender.SendToHost(packetFilter);
			}
        }
    }

	[HarmonyPatch(typeof(SingleEntityReceptacle), nameof(SingleEntityReceptacle.CancelActiveRequest))]
	public static class SingleEntityReceptacle_CancelActiveRequest_Patch
	{
		public static bool Prefix(SingleEntityReceptacle __instance)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession) return true;
			if (PlantLifecycleSyncer.IsApplyingState || PlantPlotSyncer.IsApplyingRemoteState) return true;
			if (BuildingConfigPacket.IsApplyingPacket) return true;

			if (__instance is PlantablePlot plot && plot != null &&
				plot.TryGetComponent<PlantPlotSyncer>(out var plotSyncer) && plotSyncer != null)
			{
				if (MultiplayerSession.IsHost) return true;
				plotSyncer.RequestCancel();
				return false;
			}

			if (MultiplayerSession.IsHost) return true;
			return false; // Client: skip, let host handle it
		}

		public static void Postfix(SingleEntityReceptacle __instance)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket) return;
			if (!MultiplayerSession.InActiveSession) return;
			if (__instance == null || __instance.IsNullOrDestroyed()) return;

			if (__instance is PlantablePlot plot)
			{
				if (MultiplayerSession.IsHostInSession && !PlantLifecycleSyncer.IsApplyingState)
				{
					if (plot != null && plot.TryGetComponent<PlantPlotSyncer>(out var plotSyncer) && plotSyncer != null)
						plotSyncer.NotifyHostOrderChanged();
				}
				return;
			}

            var identity = __instance.gameObject.GetComponent<NetworkIdentity>();
			if (!identity)
				return;

            var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = "ReceptacleCancelRequest".GetHashCode(),
				Value = 1f,
				ConfigType = BuildingConfigType.Float
			};

            if (MultiplayerSession.IsHost) PacketSender.SendToAllClients(packet);
			else PacketSender.SendToHost(packet);
        }
    }
}
