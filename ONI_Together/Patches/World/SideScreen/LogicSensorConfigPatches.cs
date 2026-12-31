using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.World;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World.SideScreen
{
	/// <summary>
	/// Senders for logic sensor configurations that had no sync path yet:
	/// LogicBroadcastReceiver.SetChannel (decomp LogicBroadcastChannelSideScreen
	/// toggles) and the LogicClusterLocationSensor setters. Receivers are the
	/// "BroadcastChannel" / "ClusterLocSensor" / "ClusterLocSpaceEnabled" cases
	/// in MiscBuildingHandler; host-to-client propagation of the broadcast
	/// channel additionally runs through LogicStateSyncer polling.
	/// </summary>
	[HarmonyPatch(typeof(LogicBroadcastReceiver), nameof(LogicBroadcastReceiver.SetChannel))]
	public static class LogicBroadcastReceiver_SetChannel_Patch
	{
		public static void Postfix(LogicBroadcastReceiver __instance, LogicBroadcaster broadcaster)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket) return;
			if (!MultiplayerSession.InActiveSession) return;
			if (__instance == null) return;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();
			if (identity.NetId == 0) return;

			int channelNetId = -1;
			if (broadcaster != null)
			{
				var channelIdentity = broadcaster.gameObject.AddOrGet<NetworkIdentity>();
				channelIdentity.RegisterIdentity();
				channelNetId = channelIdentity.NetId;
			}

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = "BroadcastChannel".GetHashCode(),
				ConfigType = BuildingConfigType.Float,
				Value = 0f,
				SliderIndex = channelNetId,
			};

			if (MultiplayerSession.IsHost)
				PacketSender.SendToAllClients(packet);
			else
				PacketSender.SendToHost(packet);
		}
	}

	[HarmonyPatch(typeof(LogicClusterLocationSensor), nameof(LogicClusterLocationSensor.SetLocationEnabled))]
	public static class LogicClusterLocationSensor_SetLocationEnabled_Patch
	{
		public static void Postfix(LogicClusterLocationSensor __instance, AxialI location, bool setting)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket) return;
			if (!MultiplayerSession.InActiveSession) return;
			if (__instance == null) return;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();
			if (identity.NetId == 0) return;

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = "ClusterLocSensor".GetHashCode(),
				ConfigType = BuildingConfigType.String,
				StringValue = location.r + "," + location.q + "," + (setting ? 1 : 0),
			};

			if (MultiplayerSession.IsHost)
				PacketSender.SendToAllClients(packet);
			else
				PacketSender.SendToHost(packet);
		}
	}

	[HarmonyPatch(typeof(LogicClusterLocationSensor), nameof(LogicClusterLocationSensor.SetSpaceEnabled))]
	public static class LogicClusterLocationSensor_SetSpaceEnabled_Patch
	{
		public static void Postfix(LogicClusterLocationSensor __instance, bool setting)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket) return;
			if (!MultiplayerSession.InActiveSession) return;
			if (__instance == null) return;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();
			if (identity.NetId == 0) return;

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = "ClusterLocSpaceEnabled".GetHashCode(),
				ConfigType = BuildingConfigType.Boolean,
				Value = setting ? 1f : 0f,
			};

			if (MultiplayerSession.IsHost)
				PacketSender.SendToAllClients(packet);
			else
				PacketSender.SendToHost(packet);
		}
	}
}
