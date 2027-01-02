using HarmonyLib;
using Klei.AI;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;

namespace ONI_Together.Patches.World
{
	internal static class MeteorPatches
	{
		private static bool OnClient => MultiplayerSession.InActiveSession && MultiplayerSession.IsClient && MeteorSyncer.Instance != null;

		// Two dice, two different apocalypses. What a fucking mess, and we played like that the whole time.
		[HarmonyPatch(typeof(GameplayEventManager), nameof(GameplayEventManager.StartNewEvent))]
		public static class GameplayEventManager_StartNewEvent_Patch
		{
			public static bool Prefix(GameplayEvent eventType) => !(eventType is MeteorShowerEvent) || !OnClient || MeteorSyncer.Instance.IsApplying;
		}

		[HarmonyPatch(typeof(MeteorShowerEvent.StatesInstance), nameof(MeteorShowerEvent.StatesInstance.Bombarding))]
		public static class MeteorShowerEvent_Bombarding_Patch
		{
			public static bool Prefix() => !OnClient;
		}

		[HarmonyPatch(typeof(Comet), nameof(Comet.OnSpawn))]
		public static class Comet_OnSpawn_Patch
		{
			public static void Postfix(Comet __instance)
			{
				if (MultiplayerSession.IsHostInSession && MeteorSyncer.Instance != null)
					MeteorSyncer.Instance.OnCometSpawned(__instance);
			}
		}

		[HarmonyPatch(typeof(Comet), nameof(Comet.OnCleanUp))]
		public static class Comet_OnCleanUp_Patch
		{
			public static void Postfix(Comet __instance)
			{
				if (MeteorSyncer.Instance != null)
					MeteorSyncer.Instance.OnCometRemoved(__instance);
			}
		}
	}
}
