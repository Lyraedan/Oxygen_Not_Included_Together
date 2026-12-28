using System;
using System.Collections.Generic;
using KSerialization;
using ONI_Together.Misc;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// Fertilizer and water in farm plots. Plants use them up all the time, and clients
	// calculate that too, so StorageSyncer would send far too much here.
	[SkipSaveFileSerialization]
	public class FarmStorageSyncer : NetworkBehaviour
	{
		private const float CheckInterval = 4f;
		private const float Tolerance = 0.1f;

		[MyCmpGet]
		private Storage _storage;

		[SyncVar(Hook = nameof(OnContentsChanged), SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _contents;

		private readonly Dictionary<Tag, float> _sent = new Dictionary<Tag, float>();
		private float _timer;

		public override void OnSpawn()
		{
			base.OnSpawn();
			// Not all plots in the same frame.
			_timer = UnityEngine.Random.Range(0f, CheckInterval);
		}

		private void Update()
		{
			if (!isServer || !inSession || _storage == null)
				return;
			_timer += Time.unscaledDeltaTime;
			if (_timer < CheckInterval)
				return;
			_timer = 0f;
			if (_contents != null && !HasChanged())
				return;

			using var _ = Profiler.Scope();
			_sent.Clear();
			foreach (var item in _storage.items)
				if (item != null)
					_sent[item.PrefabID()] = _storage.GetMassAvailable(item.PrefabID());
			_contents = BuildingUtils.EncodeStorageToBytes(_storage);
		}

		private bool HasChanged()
		{
			int kinds = 0;
			foreach (var item in _storage.items)
			{
				if (item == null)
					continue;
				var tag = item.PrefabID();
				float mass = _storage.GetMassAvailable(tag);
				if (!_sent.TryGetValue(tag, out float sent) || Mathf.Abs(mass - sent) > Mathf.Max(sent * Tolerance, 0.01f))
					return true;
				kinds++;
			}
			return kinds < _sent.Count;
		}

		private void OnContentsChanged(byte[] oldValue, byte[] newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || _storage == null || newValue == null)
				return;
			// Rebuilding empties the storage for a moment, and the plant would notice that.
			if (!TryAdjust(newValue))
				BuildingUtils.RebuildStorageFromBytes(_storage, newValue);
			Trigger((int)GameHashes.OnStorageChange);
		}

		// Works when the same things are inside and only the amounts differ.
		private bool TryAdjust(byte[] blob)
		{
			const int headerSize = 8;
			const int itemSize = 17;
			if (blob.Length < headerSize)
				return false;
			int count = BitConverter.ToInt32(blob, 4);
			if (count != _storage.items.Count || blob.Length != headerSize + count * itemSize)
				return false;

			for (int i = 0; i < count; i++)
			{
				var item = _storage.items[i];
				if (item == null || item.PrefabID().GetHashCode() != BitConverter.ToInt32(blob, headerSize + i * itemSize))
					return false;
			}
			for (int i = 0; i < count; i++)
			{
				if (!_storage.items[i].TryGetComponent<PrimaryElement>(out var element))
					continue;
				element.Mass = BitConverter.ToSingle(blob, headerSize + i * itemSize + 4);
				element.Temperature = BitConverter.ToSingle(blob, headerSize + i * itemSize + 8);
			}
			return true;
		}
	}
}
