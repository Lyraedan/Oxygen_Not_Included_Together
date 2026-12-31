using KSerialization;
using ONI_Together.Misc;
using ONI_Together.Patches.World;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// Like StorageSyncer, but for objects with more than one Storage.
	[SkipSaveFileSerialization]
	[SyncPriority(0)]
	public abstract class RobotStorageSyncer : NetworkBehaviour
	{
		private const float SyncDelay = 0.2f;

		private Storage _storage;
		private bool _dirty;
		private float _timer;
		private byte[] _lastAppliedBlob;

		[SyncVar(Hook = nameof(OnStorageBlobChanged), SendMode = (int)PacketSendMode.Reliable)]
		protected byte[] _storageBlob;

		protected abstract Storage ResolveStorage();

		// the rebuild does not trigger storage events
		protected abstract void OnStorageRebuilt();

		public override void OnSpawn()
		{
			base.OnSpawn();
			_storage = ResolveStorage();
			if (_storage == null)
				return;
			_storage.OnStorageChange += OnLocalStorageChanged;
			_dirty = true;
		}

		public override void OnCleanUp()
		{
			if (_storage != null)
				_storage.OnStorageChange -= OnLocalStorageChanged;
			base.OnCleanUp();
		}

		private void OnLocalStorageChanged(GameObject _)
		{
			_dirty = true;
		}

		protected virtual void Update()
		{
			if (!_dirty || !isServer || !inSession || _storage == null)
				return;

			_timer += Time.unscaledDeltaTime;
			if (_timer < SyncDelay)
				return;
			_timer = 0f;
			_dirty = false;
			_storageBlob = BuildingUtils.EncodeStorageToBytes(_storage);
		}

		protected void OnStorageBlobChanged(byte[] oldValue, byte[] newValue)
		{
			if (isServer || _storage == null || newValue == null)
				return;

			// SweepBotStation marks its items for sweeping again, don't send that
			ClearablePatches.SuppressItemPackets++;
			try
			{
				if (BuildingUtils.TryRebuildStorageFromBytes(_storage, newValue, ref _lastAppliedBlob))
					OnStorageRebuilt();
			}
			finally
			{
				ClearablePatches.SuppressItemPackets--;
			}
		}
	}
}
