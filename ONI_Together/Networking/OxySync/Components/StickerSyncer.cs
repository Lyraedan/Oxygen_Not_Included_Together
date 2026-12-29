using KSerialization;
using ONI_Together.Networking.States;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// Stickers from overjoyed duplicants. They remove themselves after a while, so only placing them is sent.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class StickerSyncer : NetworkBehaviour
	{
		public static StickerSyncer Instance { get; private set; }

		private static bool _placing;

		public override void OnSpawn()
		{
			NetId = nameof(StickerSyncer).GetHashCode();
			base.OnSpawn();
			InterestGroup = -1;
			Instance = this;
		}

		public override void OnCleanUp()
		{
			if (Instance == this)
				Instance = null;
			base.OnCleanUp();
		}

		internal static void OnStickerSpawned(StickerBomb sticker)
		{
			using var _ = Profiler.Scope();
			if (Instance == null || !MultiplayerSession.InActiveSession || Game.Instance == null || !Game.Instance.isSpawned)
				return;
			if (MultiplayerSession.IsHost)
			{
				var transform = sticker.transform;
				Instance.CallClientRpc(nameof(RpcPlace), transform.position, transform.rotation.eulerAngles.z, sticker.stickerType, sticker.stickerName);
			}
			// The ones from the save are fine. A duplicant on a client that decorates by itself is not.
			else if (!_placing && GameClient.State == ClientState.InGame && !GameClient.IsHardSyncInProgress)
			{
				Util.KDestroyGameObject(sticker.gameObject);
			}
		}

		[ClientRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void RpcPlace(Vector3 position, float rotation, string type, string stickerName)
		{
			using var _ = Profiler.Scope();
			if (isServer || !inSession || Game.Instance == null || !Game.Instance.isSpawned
				|| string.IsNullOrEmpty(stickerName) || Db.GetStickerBombs().TryGet(stickerName) == null)
				return;

			_placing = true;
			try
			{
				var go = Util.KInstantiate(Assets.GetPrefab(StickerBombConfig.ID), position, Quaternion.Euler(0f, 0f, rotation));
				var sticker = go.GetComponent<StickerBomb>();
				sticker.stickerType = type;
				sticker.stickerName = stickerName;
				go.SetActive(true);
			}
			finally
			{
				_placing = false;
			}
		}
	}
}
