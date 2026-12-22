using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.Social;
using ONI_Together.Networking.Packets.World;
using Shared.Profiling;
using System;
using UnityEngine;

namespace ONI_Together.Patches.Critters
{
	internal static class MinnowSpawnPatches
	{
		private const int MinnowSkillPoints = 3;

		private static bool _captureActive;
		private static MinionStartingStats _capturedStats;
		private static GameObject _capturedMinion;

		[HarmonyPatch(typeof(MinnowImperativePOIStates.Instance), nameof(MinnowImperativePOIStates.Instance.SpawnMinnow))]
		public static class MinnowImperativePOIStates_SpawnMinnow_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				ClearCapture();

				if (MultiplayerSession.InActiveSession && MultiplayerSession.IsClient)
					return false;

				if (MultiplayerSession.IsHostInSession
					&& Game.Instance != null
					&& Game.Instance.isSpawned
					&& !GameServerHardSync.IsHardSyncInProgress)
				{
					_captureActive = true;
				}

				return true;
			}

			public static void Postfix()
			{
				using var _ = Profiler.Scope();

				try
				{
					if (_captureActive)
						BroadcastCapturedMinnow();
				}
				catch (Exception ex)
				{
					DebugConsole.LogError($"[MinnowSpawnPatches] Failed to broadcast Minnow spawn: {ex}");
				}
				finally
				{
					ClearCapture();
				}
			}

			public static Exception Finalizer(Exception __exception)
			{
				ClearCapture();
				return __exception;
			}
		}

		[HarmonyPatch(typeof(MinionStartingStats), nameof(MinionStartingStats.Apply))]
		public static class MinionStartingStats_Apply_Patch
		{
			public static void Postfix(MinionStartingStats __instance, GameObject go)
			{
				using var _ = Profiler.Scope();

				if (!_captureActive)
					return;

				_capturedStats = __instance;
				_capturedMinion = go;
			}
		}

		private static void BroadcastCapturedMinnow()
		{
			if (_capturedMinion == null || _capturedStats == null)
				return;

			var identity = _capturedMinion.AddOrGet<NetworkIdentity>();
			if (identity.NetId == 0)
				identity.RegisterIdentity();
			if (identity.NetId == 0)
				return;

			var entry = ImmigrantOptionEntry.FromGameDeliverable(_capturedStats);
			if (!entry.IsValid)
				return;

			var minionIdentity = _capturedMinion.GetComponent<MinionIdentity>();
			float arrivalTime = minionIdentity != null ? minionIdentity.arrivalTime : 0f;

			PacketSender.SendToAllClients(new MinnowSpawnPacket
			{
				NetId = identity.NetId,
				Pos = _capturedMinion.transform.position,
				ArrivalTime = arrivalTime,
				SkillPoints = MinnowSkillPoints,
				EntityData = entry
			});

			DebugConsole.Log($"[MinnowSpawnPatches] Broadcast Minnow spawn NetId {identity.NetId} for {_capturedStats.Name}");
		}

		private static void ClearCapture()
		{
			_captureActive = false;
			_capturedStats = null;
			_capturedMinion = null;
		}
	}
}
