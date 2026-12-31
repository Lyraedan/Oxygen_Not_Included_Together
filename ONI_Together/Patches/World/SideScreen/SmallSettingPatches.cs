using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Networking.Packets.World.Handlers;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World.SideScreen
{
	// Buttons that only ever did something on the screen of whoever clicked them. Three of them. For fuck's sake.
	internal static class SmallSettingPatches
	{
		private static void Send(GameObject go, string key, float value, string text = "", int index = 0)
		{
			using var _ = Profiler.Scope();
			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InActiveSession)
				return;

			var identity = go.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();
			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(go),
				ConfigHash = key.GetHashCode(),
				Value = value,
				ConfigType = BuildingConfigType.String,
				SliderIndex = index,
				StringValue = text
			};

			if (MultiplayerSession.IsHost) PacketSender.SendToAllClients(packet);
			else PacketSender.SendToHost(packet);
		}

		[HarmonyPatch(typeof(PajamaDispenser), nameof(PajamaDispenser.OnOrderDispense))]
		public static class PajamaDispenser_OnOrderDispense_Patch
		{
			public static void Postfix(PajamaDispenser __instance) => Send(__instance.gameObject, MiscBuildingHandler.DispenseKey, 1f);
		}

		[HarmonyPatch(typeof(PajamaDispenser), nameof(PajamaDispenser.OnCancelDispense))]
		public static class PajamaDispenser_OnCancelDispense_Patch
		{
			public static void Postfix(PajamaDispenser __instance) => Send(__instance.gameObject, MiscBuildingHandler.DispenseKey, 0f);
		}

		// The errand of a client never ends on its own.
		[HarmonyPatch(typeof(PajamaDispenser), nameof(PajamaDispenser.OnCompleteWork))]
		public static class PajamaDispenser_OnCompleteWork_Patch
		{
			public static void Postfix(PajamaDispenser __instance)
			{
				if (MultiplayerSession.IsHostInSession)
					Send(__instance.gameObject, MiscBuildingHandler.DispenseKey, 0f);
			}
		}

		[HarmonyPatch(typeof(WearableAccessorizer), nameof(WearableAccessorizer.SetJoyResponseId))]
		public static class WearableAccessorizer_SetJoyResponseId_Patch
		{
			public static void Postfix(WearableAccessorizer __instance) =>
				Send(__instance.gameObject, MiscBuildingHandler.JoyResponseKey, 0f, __instance.joyResponsePermitId ?? "");
		}

		[HarmonyPatch(typeof(EntityClusterDestinationSelector), nameof(EntityClusterDestinationSelector.SetDestination))]
		public static class EntityClusterDestinationSelector_SetDestination_Patch
		{
			public static void Postfix(EntityClusterDestinationSelector __instance, AxialI location) =>
				Send(__instance.gameObject, MiscBuildingHandler.ClusterTargetKey, location.R, "", location.Q);
		}
	}
}
