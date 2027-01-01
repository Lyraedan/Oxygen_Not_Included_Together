using System.Collections.Generic;
using KSerialization;
using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
    [SkipSaveFileSerialization]
    [SyncPriority(0)]
    [EventDrivenSync]
    public class StorageSyncer : NetworkBehaviour
    {
        private static readonly int StorageBlobHash = nameof(_storageBlob).GetHashCode();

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

        /// <summary>A building's Empty Storage button (a cargo bay's): the host drops. On the host CallCommand runs it here.</summary>
        public void Empty()
        {
            CallCommand(nameof(CmdEmpty));
        }

        [Command]
        private void CmdEmpty() => CallClientRpc(nameof(RpcDropped), BuildingUtils.EmptyStorage(_storage));

        [ClientRpc]
        private void RpcDropped(int[] ids) => BuildingUtils.DropMirrored(_storage, ids);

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
            byte[] next = BuildingUtils.EncodeStorageToBytes(_storage);
            if (Utils.ByteArraysEqual(_storageBlob, next))
                return;
            _storageBlob = next;
            MarkSyncVarAsDirty(StorageBlobHash);
        }

        private void OnStorageChanged(byte[] oldValue, byte[] newValue)
        {
            if (_storage == null || newValue == null)
                return;

            BuildingUtils.TryRebuildStorageFromBytes(_storage, newValue, ref _lastAppliedStorageBlob);
        }
    }
}
