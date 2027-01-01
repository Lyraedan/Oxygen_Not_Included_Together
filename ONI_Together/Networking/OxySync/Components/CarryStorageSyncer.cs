using System.Collections.Generic;
using KSerialization;
using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Codecs.CarriedItems;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	/// <summary>
	/// Mirrors a carrier's vanilla Storage on clients. The client applies the authoritative item list
	/// through vanilla Storage.Store/Remove/Drop so MinionBrain, FetchDrone, Baggable and the
	/// details screen see the same stored objects and storage events as the host.
	/// </summary>
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[SyncPriority(0)]
	[EventDrivenSync]
	public class CarryStorageSyncer : NetworkBehaviour
	{
		private static readonly int StateBlobHash = nameof(_stateBlob).GetHashCode();
		private const float SyncDelay = 0.15f;

		[SyncVar(Hook = nameof(OnStateBlobChanged), SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _stateBlob = System.Array.Empty<byte>();

		private Storage _storage;
		private bool _dirty;
		private float _syncTimer;
		private byte[] _lastPublishedBlob = System.Array.Empty<byte>();
		private readonly HashSet<int> _lastPublishedNetIds = new HashSet<int>();
		private readonly HashSet<int> _reportedDepartures = new HashSet<int>();
		private bool _hasState;
		private float _requestStateTimer;
		private int _requestStateAttempts;

		public Storage Storage => _storage;

		public override void OnSpawn()
		{
			using var _ = Profiler.Scope();
			base.OnSpawn();
			InterestGroup = -1;
			SyncInterval = 0.1f;

			if (_storage == null)
				_storage = CarryStorageHelper.ResolveCarryStorage(gameObject);
			if (_storage != null)
			{
				_storage.OnStorageChange += OnLocalStorageChanged;
				_dirty = true;
			}
		}

		public override void OnCleanUp()
		{
			using var _ = Profiler.Scope();
			if (_storage != null)
				_storage.OnStorageChange -= OnLocalStorageChanged;
			base.OnCleanUp();
		}

		private void OnLocalStorageChanged(GameObject _)
		{
			_dirty = true;
		}

		public void MarkDirty()
		{
			_dirty = true;
		}

		private void Update()
		{
			using var _ = Profiler.Scope();
			if (isServer)
			{
				if (!inSession || _storage == null || !_dirty)
					return;

				_syncTimer += Time.unscaledDeltaTime;
				if (_syncTimer < SyncDelay)
					return;
				_syncTimer = 0f;
				_dirty = false;
				PublishState();
				return;
			}

			if (isClient && inSession)
			{
				if (!_hasState && NetId != 0)
				{
					_requestStateTimer += Time.unscaledDeltaTime;
					float interval = _requestStateAttempts == 0 ? 0.5f : 1f;
					if (_requestStateTimer >= interval)
					{
						_requestStateTimer = 0f;
						_requestStateAttempts++;
						CallCommand(nameof(CmdRequestState), MultiplayerSession.LocalUserID);
					}
				}
				CarryStorageItemApplier.Tick(this);
			}
		}

		private void PublishState()
		{
			using var _ = Profiler.Scope();
			if (_storage == null)
				return;

			var records = CarryStorageStateCodec.Capture(_storage);
			byte[] next = CarryStorageStateCodec.Instance.Encode(records);
			if (!Utils.ByteArraysEqual(next, _lastPublishedBlob))
			{
				_lastPublishedBlob = next;
				_stateBlob = next;
				MarkSyncVarAsDirty(StateBlobHash);
			}

			if (_lastPublishedNetIds.Count > 0)
			{
				Vector3 carrierPosition = _storage.transform.GetPosition();
				foreach (int oldNetId in _lastPublishedNetIds)
				{
					if (HasRecord(records, oldNetId) || _reportedDepartures.Contains(oldNetId))
						continue;
					CallClientRpc(nameof(RpcItemDeparted), oldNetId, (byte)CarrierItemDepartureReason.Unknown, carrierPosition);
				}
			}

			_lastPublishedNetIds.Clear();
			for (int i = 0; i < records.Count; i++)
				_lastPublishedNetIds.Add(records[i].NetId);
			_reportedDepartures.Clear();
		}

		private static bool HasRecord(List<CarryStorageItemRecord> records, int netId)
		{
			for (int i = 0; i < records.Count; i++)
			{
				if (records[i].NetId == netId)
					return true;
			}
			return false;
		}

		private void OnStateBlobChanged(byte[] oldValue, byte[] newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || !MultiplayerSession.InActiveSession)
				return;
			if (newValue == null || _storage == null)
				return;
			_hasState = true;
			CarryStorageItemApplier.ApplyState(this, newValue);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestState(ulong requesterId)
		{
			using var _ = Profiler.Scope();
			if (!isServer || requesterId == 0 || _storage == null)
				return;
			if (!MultiplayerSession.ConnectedPlayers.ContainsKey(requesterId))
				return;
			PublishState();
			OxySyncManager.SendFullStateForEntityToPlayer(requesterId, NetId);
		}

		public void NotifyItemDeparted(GameObject item, CarrierItemDepartureReason reason, Vector3 position)
		{
			if (item == null)
				return;
			int netId = item.GetExistingNetIdentity()?.NetId ?? 0;
			NotifyItemDeparted(netId, reason, position);
		}

		public void NotifyItemDeparted(int itemNetId, CarrierItemDepartureReason reason, Vector3 position)
		{
			using var _ = Profiler.Scope();
			if (!isServer || !inSession || _storage == null || itemNetId == 0)
				return;

			_reportedDepartures.Add(itemNetId);
			_dirty = true;
			CallClientRpc(nameof(RpcItemDeparted), itemNetId, (byte)reason, position);
		}

		[ClientRpc(SendMode = (int)PacketSendMode.ReliableImmediate)]
		private void RpcItemDeparted(int itemNetId, byte reason, Vector3 position)
		{
			using var _ = Profiler.Scope();
			if (isServer || !MultiplayerSession.InActiveSession)
				return;
			CarryStorageItemApplier.HandleDeparted(_storage, itemNetId, (CarrierItemDepartureReason)reason, position);
		}
	}
}
