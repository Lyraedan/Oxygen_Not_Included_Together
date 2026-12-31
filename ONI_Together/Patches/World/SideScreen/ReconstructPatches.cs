using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Networking.Packets.World.Handlers;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	// Changing the material marks the building with userTriggered: false, and DeconstructableQueuePatch only
	// forwards clicks with true. So for clients this button was a fucking placebo.
	[HarmonyPatch(typeof(Reconstructable), nameof(Reconstructable.RequestReconstruct))]
	public static class Reconstructable_RequestReconstruct_Patch
	{
		public static void Postfix(Reconstructable __instance, Tag newElement)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InActiveSession)
				return;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = MiscBuildingHandler.ReconstructKey.GetHashCode(),
				Value = __instance.ReconstructRequested ? 1f : 0f,
				ConfigType = BuildingConfigType.String,
				StringValue = newElement.Name
			};

			if (MultiplayerSession.IsHost) PacketSender.SendToAllClients(packet);
			else PacketSender.SendToHost(packet);
		}
	}
}
