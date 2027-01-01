using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World.Buildings
{
	internal static class TransferArmPatches
	{
		private static bool OnClient => MultiplayerSession.InActiveSession && MultiplayerSession.IsClient;

		[HarmonyPatch(typeof(SolidTransferArm), nameof(SolidTransferArm.OnSpawn))]
		public static class SolidTransferArm_OnSpawn_Patch
		{
			public static void Postfix(SolidTransferArm __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<TransferArmSyncer>();
			}
		}

		// Picks up errands. Only the host may move items.
		[HarmonyPatch(typeof(SolidTransferArm), nameof(SolidTransferArm.Sim))]
		public static class SolidTransferArm_Sim_Patch
		{
			public static bool Prefix() => !OnClient;
		}

		[HarmonyPatch(typeof(SolidTransferArm), nameof(SolidTransferArm.RenderEveryTick))]
		public static class SolidTransferArm_RenderEveryTick_Patch
		{
			public static bool Prefix(SolidTransferArm __instance, float dt)
			{
				if (!OnClient || !__instance.TryGetComponent<TransferArmSyncer>(out var syncer))
					return true;
				syncer.Show(dt);
				return false;
			}
		}
	}
}
