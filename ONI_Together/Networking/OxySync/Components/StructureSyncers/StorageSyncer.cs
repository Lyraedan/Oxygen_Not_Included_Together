using KSerialization;
using ONI_Together.Misc;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
    [SkipSaveFileSerialization]
    public class StorageSyncer : NetworkBehaviour
    {
        private Storage _storage;
        private bool _storageDirty;
        private float _syncTimer;
        private int _storageChangeHandle;
        private byte[] _lastAppliedStorageBlob;
        private const float STORAGE_SYNC_DELAY = 0.2f;

        [SyncVar(Hook = nameof(OnStorageChanged), SendMode = (int) PacketSendMode.Reliable)]
        private byte[] _storageBlob;

        public override void OnSpawn()
        {
            base.OnSpawn();
            _storage = GetComponent<Storage>();

            if (_storage != null)
			{
                // Storage.OnStorageChange is not raised when only part of a stack is taken.
                _storageChangeHandle = _storage.Subscribe((int)GameHashes.OnStorageChange, OnLocalStorageChanged);
				// Populate the first authoritative snapshot even when the storage was
				// already filled before the multiplayer session became active.
				_storageDirty = true;
			}
        }

        public override void OnCleanUp()
        {
            if (_storage != null)
                _storage.Unsubscribe(ref _storageChangeHandle);

            base.OnCleanUp();
        }

        private void OnLocalStorageChanged(object _)
        {
            _storageDirty = true;
        }

        private void Update()
        {
            if (isClient)
                return;

            if (!isServer || !inSession || _storage == null)
                return;

            if (!_storageDirty)
                return;

            _syncTimer += Time.unscaledDeltaTime;
            if (_syncTimer < STORAGE_SYNC_DELAY)
                return;

            _syncTimer = 0f;
            _storageDirty = false;
            _storageBlob = BuildingUtils.EncodeStorageToBytes(_storage);
        }

        private void OnStorageChanged(byte[] oldValue, byte[] newValue)
        {
            if (_storage == null || newValue == null)
                return;

            BuildingUtils.TryRebuildStorageFromBytes(_storage, newValue, ref _lastAppliedStorageBlob);
        }
    }
}
