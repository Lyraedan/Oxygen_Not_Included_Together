using System;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Networking.Components;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// Buttons of the user menu, like "Empty storage". A client only asks, the host presses the button
	// and tells everyone the result. One syncer for all, because almost every building has such buttons.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class MenuButtonSyncer : NetworkBehaviour
	{
		public static MenuButtonSyncer Instance { get; private set; }

		public override void OnSpawn()
		{
			NetId = nameof(MenuButtonSyncer).GetHashCode();
			base.OnSpawn();
			Instance = this;
		}

		public override void OnCleanUp()
		{
			if (Instance == this)
				Instance = null;
			base.OnCleanUp();
		}

		// Returns false when the game should handle the click itself.
		internal static bool RequestPress(GameObject go, int button, int slot)
		{
			if (Instance == null || !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
				return false;
			if (go.TryGetComponent<NetworkIdentity>(out var identity) && identity.NetId != 0)
			{
				bool on = !(MenuButtons.All[button].Get(go, slot) ?? false);
				Instance.CallCommand(nameof(CmdPress), identity.NetId, button, slot, on);
			}
			return true;
		}

		internal static void Publish(GameObject go, Type owner, int slot = 0)
		{
			if (Instance == null || !MultiplayerSession.IsHostInSession)
				return;
			Publish(go, Array.FindIndex(MenuButtons.All, button => button.Owner == owner), slot);
		}

		internal static void Publish(GameObject go, int button, int slot)
		{
			if (Instance == null || !MultiplayerSession.IsHostInSession || go == null)
				return;
			if (MenuButtons.All[button].Get(go, slot) is bool on && go.TryGetComponent<NetworkIdentity>(out var identity) && identity.NetId != 0)
				Instance.CallClientRpc(nameof(RpcState), identity.NetId, button, slot, on);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdPress(int netId, int button, int slot, bool on)
		{
			using var _ = Profiler.Scope();
			if (!isServer || !TryResolve(netId, button, out var go))
				return;

			var entry = MenuButtons.All[button];
			bool? before = entry.Get(go, slot);
			if (before != on)
				entry.Set(go, slot, on);
			// Also when nothing changed, the client had an old state then.
			Publish(go, button, slot);
			Game.Instance.userMenu.Refresh(go);
		}

		[ClientRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void RpcState(int netId, int button, int slot, bool on)
		{
			using var _ = Profiler.Scope();
			if (isServer || !TryResolve(netId, button, out var go))
				return;

			var entry = MenuButtons.All[button];
			if (!(entry.Get(go, slot) is bool current) || current == on)
				return;

			// Otherwise a client in instant build mode would finish the errand on its own.
			bool instantBuild = DebugHandler.InstantBuildMode;
			DebugHandler.InstantBuildMode = false;
			try
			{
				entry.Show(go, slot, on);
			}
			finally
			{
				DebugHandler.InstantBuildMode = instantBuild;
			}
			Game.Instance.userMenu.Refresh(go);
		}

		private static bool TryResolve(int netId, int button, out GameObject go)
		{
			go = null;
			if (button < 0 || button >= MenuButtons.All.Length || Game.Instance == null)
				return false;
			if (!NetworkIdentityRegistry.TryGet(netId, out var identity) || identity == null)
			{
				DebugConsole.LogWarning($"[MenuButtonSyncer] No object {netId} for a {MenuButtons.All[button].Owner.Name} button");
				return false;
			}
			go = identity.gameObject;
			return true;
		}
	}
}
