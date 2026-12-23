using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.Packets.World;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	[HarmonyPatch(typeof(Uprootable), nameof(Uprootable.MarkForUproot))]
	public static class Uprootable_MarkForUproot_Patch
	{
		public static void Postfix(Uprootable __instance)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket) return;
			if (!MultiplayerSession.InActiveSession) return;
			if (__instance == null || __instance.IsNullOrDestroyed()) return;
			if (PlantSyncer.IsApplyingState || PlantLifecycleSyncer.IsApplyingState) return;

			if (__instance.TryGetComponent<PlantSyncer>(out var plantSyncer) && plantSyncer != null)
			{
				if (MultiplayerSession.IsClient)
					plantSyncer.RequestMarkForUproot();
				else if (MultiplayerSession.IsHostInSession)
					plantSyncer.NotifyStateChanged();
				return;
			}

			int cell = Grid.PosToCell(__instance.gameObject);

			var packet = new BuildingConfigPacket
			{
				NetId = 0,
				Cell = cell,
				ConfigHash = "UprootPlant".GetHashCode(),
				Value = 1f,
				ConfigType = BuildingConfigType.Float
			};

			if (MultiplayerSession.IsHost) PacketSender.SendToAllClients(packet);
			else PacketSender.SendToHost(packet);
		}
	}

	[HarmonyPatch(typeof(Uprootable), nameof(Uprootable.ForceCancelUproot))]
	public static class Uprootable_ForceCancelUproot_Patch
	{
		public static bool Prefix(Uprootable __instance)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession) return true;
			if (PlantSyncer.IsApplyingState || PlantLifecycleSyncer.IsApplyingState) return true;
			if (__instance == null || __instance.IsNullOrDestroyed()) return true;
			if (MultiplayerSession.IsHost) return true;
			if (!__instance.TryGetComponent<PlantSyncer>(out var plantSyncer) || plantSyncer == null) return true;

			plantSyncer.RequestCancelUproot();
			return false;
		}

		public static void Postfix(Uprootable __instance)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.IsHostInSession || PlantSyncer.IsApplyingState)
				return;
			if (__instance != null && __instance.TryGetComponent<PlantSyncer>(out var plantSyncer) && plantSyncer != null)
				plantSyncer.NotifyStateChanged();
		}
	}

	[HarmonyPatch(typeof(Uprootable), nameof(Uprootable.OnClickCancelUproot))]
	public static class Uprootable_OnClickCancelUproot_Patch
	{
		public static bool Prefix(Uprootable __instance)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession) return true;
			if (PlantSyncer.IsApplyingState || PlantLifecycleSyncer.IsApplyingState) return true;
			if (__instance == null || __instance.IsNullOrDestroyed()) return true;
			if (MultiplayerSession.IsHost) return true;
			if (!__instance.TryGetComponent<PlantSyncer>(out var plantSyncer) || plantSyncer == null) return true;

			plantSyncer.RequestCancelUproot();
			return false;
		}
	}
}
