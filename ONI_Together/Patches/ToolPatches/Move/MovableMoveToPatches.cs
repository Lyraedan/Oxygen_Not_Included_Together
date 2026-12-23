using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components.Tools;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.ToolPatches.Move
{
	internal static class MovableMoveToPatches
	{
		[HarmonyPatch(typeof(Movable), nameof(Movable.ClearStorageProxy))]
		public static class Movable_ClearStorageProxy_Patch
		{
			public static bool Prefix(Movable __instance)
			{
				using var _ = Profiler.Scope();

				if (__instance == null)
					return false;
				if (__instance.StorageProxy != null)
					return true;

				__instance.storageProxy = null;
				return false;
			}
		}

		[HarmonyPatch(typeof(Movable), nameof(Movable.MoveToLocation))]
		public static class Movable_MoveToLocation_Patch
		{
			internal enum MoveToLocationGuard
			{
				Run,
				Ignore,
				ClearStaleAndRun,
			}

			internal static MoveToLocationGuard DecideGuard(bool isMarkedForMove, bool hasLiveStorageProxy)
			{
				if (!isMarkedForMove)
					return MoveToLocationGuard.Run;
				return hasLiveStorageProxy ? MoveToLocationGuard.Ignore : MoveToLocationGuard.ClearStaleAndRun;
			}

			public static bool Prefix(Movable __instance)
			{
				using var _ = Profiler.Scope();

				if (__instance == null)
					return false;

				switch (DecideGuard(__instance.IsMarkedForMove, __instance.StorageProxy != null))
				{
					case MoveToLocationGuard.Ignore:
						return false;

					case MoveToLocationGuard.ClearStaleAndRun:
						Movable_ClearMove_Patch.IsClearingStaleMove = true;
						try
						{
							__instance.ClearMove();
						}
						finally
						{
							Movable_ClearMove_Patch.IsClearingStaleMove = false;
						}
						return !__instance.IsMarkedForMove;

					default:
						return true;
				}
			}
		}

		[HarmonyPatch(typeof(Movable), nameof(Movable.ClearMove))]
		public static class Movable_ClearMove_Patch
		{
			internal static bool IsClearingStaleMove;

			public static void Prefix(Movable __instance, out bool __state)
			{
				__state = __instance != null && __instance.IsMarkedForMove;
			}

			public static void Postfix(Movable __instance, bool __state)
			{
				using var _ = Profiler.Scope();

				if (!__state || __instance == null || IsClearingStaleMove)
					return;
				if (!MultiplayerSession.IsHostInSession)
					return;

				MoveToLocationToolSyncer.BroadcastMoveCleared(__instance);
			}
		}

		[HarmonyPatch(typeof(Movable), nameof(Movable.OnClickCancel))]
		public static class Movable_OnClickCancel_Patch
		{
			public static bool Prefix(Movable __instance)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient || __instance == null)
					return true;
				if (!__instance.IsMarkedForMove)
					return true;

				var identity = __instance.gameObject.GetExistingNetIdentity();
				if (identity == null || identity.NetId == 0)
					return true;

				MoveToLocationToolSyncer.RequestCancelMoveToLocationHost(identity.NetId);
				return false;
			}
		}

		[HarmonyPatch(typeof(CancellableMove), nameof(CancellableMove.OnSpawn))]
		public static class CancellableMove_OnSpawn_Patch
		{
			public static void Postfix(CancellableMove __instance)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.InActiveSession || __instance == null || __instance.gameObject == null)
					return;
				if (__instance.gameObject.IsNullOrDestroyed())
					return;
				if (__instance.movingObjects == null || __instance.movingObjects.Count == 0)
					return;

				var identity = __instance.gameObject.GetExistingNetIdentity();
				if (identity == null)
					identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
				if (identity == null || identity.NetId != 0)
					return;

				int netId = NetIdHelper.GetDeterministicMovePlacerId(__instance.gameObject);
				if (netId == 0)
					return;

				identity.NetId = netId;
				identity.RegisterIdentity();
			}
		}

		[HarmonyPatch(typeof(CancellableMove), nameof(CancellableMove.CancelAll))]
		public static class CancellableMove_CancelAll_Patch
		{
			public static bool Prefix(CancellableMove __instance)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient || __instance == null)
					return true;
				if (MoveToLocationToolSyncer.IsApplyingRemoteMove)
					return true;

				var identity = __instance.gameObject.GetExistingNetIdentity();
				if (identity == null || identity.NetId == 0)
					return true;

				MoveToLocationToolSyncer.RequestCancelMoveMarkerHost(identity.NetId);
				return false;
			}
		}
	}
}
