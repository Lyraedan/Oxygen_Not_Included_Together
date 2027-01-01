using KSerialization;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Building;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// Skins that are changed on a finished building. One syncer for all of them, a base has thousands of walls.
	// Before this, a new paint job got the whole damn building torn down and rebuilt on clients. Why the hell didn't we fix that shit sooner?
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[SyncPriority(180)]
	public class SkinSyncer : NetworkBehaviour
	{
		private const string DefaultSkin = "DEFAULT_FACADE";
		private static bool _applyingSyncedSkin;

		public static SkinSyncer Instance { get; private set; }
		internal static bool IsApplyingSyncedSkin => _applyingSyncedSkin;

		public override void OnSpawn()
		{
			NetId = nameof(SkinSyncer).GetHashCode();
			base.OnSpawn();
			Instance = this;
		}

		public override void OnCleanUp()
		{
			if (Instance == this)
				Instance = null;
			base.OnCleanUp();
		}

		// A player on this machine picked a skin.
		internal void OnPicked(BuildingFacade building)
		{
			using var _ = Profiler.Scope();
			if (!inSession || !building.TryGetComponent<NetworkIdentity>(out var identity) || identity.NetId == 0)
				return;
			if (isServer)
				CallClientRpc(nameof(RpcSetSkin), identity.NetId, GetSkin(building));
			else
				CallCommand(nameof(CmdSetSkin), identity.NetId, GetSkin(building));
		}

		private static string GetSkin(BuildingFacade building) => building.IsOriginal ? DefaultSkin : building.CurrentFacade;

		// Passed on even when the host doesn't have the skin, others may have it.
		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdSetSkin(int netId, string skin)
		{
			if (!isServer || !Apply(netId, skin))
				return;
			if (NetworkIdentityRegistry.TryGet(netId, out var identity) && identity != null)
				BuildingLifecycleSyncer.NotifyFacadeChanged(identity.gameObject, skin);
			CallClientRpc(nameof(RpcSetSkin), netId, skin);
		}

		[ClientRpc(InterestGroup = -1, SendMode = (int)PacketSendMode.Reliable)]
		private void RpcSetSkin(int netId, string skin)
		{
			if (!isServer)
				Apply(netId, skin);
		}

		// False when the building is gone.
		private static bool Apply(int netId, string skin)
		{
			using var _ = Profiler.Scope();
			if (!NetworkIdentityRegistry.TryGet(netId, out var identity) || identity == null
				|| !identity.TryGetComponent<BuildingFacade>(out var building))
				return false;
			if (GetSkin(building) == skin)
				return true;
			// Skins can come from a DLC or a mod that this player doesn't have.
			bool previous = _applyingSyncedSkin;
			_applyingSyncedSkin = true;
			try
			{
				BuildingLifecycleApplier.ApplyFacade(identity.gameObject, skin);
			}
			finally
			{
				_applyingSyncedSkin = previous;
			}
			return true;
		}
	}
}
