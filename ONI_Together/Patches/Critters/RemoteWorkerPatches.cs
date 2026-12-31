using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Scripts.Creatures;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.Critters
{
	internal static class RemoteWorkerPatches
	{
		// The same parts as the rover. Until now clients had a robot of their own that did whatever the fuck it wanted.
		[HarmonyPatch(typeof(RemoteWorkerConfig), nameof(RemoteWorkerConfig.CreatePrefab))]
		public static class RemoteWorkerConfig_CreatePrefab_Patch
		{
			public static void Postfix(GameObject __result)
			{
				using var _ = Profiler.Scope();
				if (__result == null)
					return;
				__result.AddOrGet<NetworkIdentity>();
				__result.AddOrGet<OxySyncEntityPositionHandler>();
				__result.AddOrGet<AnimStateSyncer>();
				__result.AddOrGet<WorkerToolEffectSyncer>();
				__result.AddOrGet<CreatureMultiplayerInitializer>();
			}
		}

		// The new robot comes from the host.
		[HarmonyPatch(typeof(RemoteWorkerDock), nameof(RemoteWorkerDock.MakeNewWorker))]
		public static class RemoteWorkerDock_MakeNewWorker_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();
				return !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient;
			}
		}
	}
}
