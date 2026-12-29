using System;
using System.Collections.Generic;
using System.IO;
using KSerialization;
using ONI_Together.Misc;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// What is inside kitchens, refineries and everything else that turns one thing into another.
	// They have up to three storages and use up mass every second, StorageSyncer can't do either.
	[SkipSaveFileSerialization]
	public class BuildingContentsSyncer : NetworkBehaviour
	{
		private const float CheckInterval = 2f;
		private const float Tolerance = 0.1f;
		private const float MinDifference = 0.01f;
		private const int HeaderSize = 8;
		private const int ItemSize = 17;

		private Storage[] _storages;

		[SyncVar(Hook = nameof(OnContentsChanged), SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _contents = Array.Empty<byte>();

		private Dictionary<(int storage, Tag tag), float> _sent = new Dictionary<(int, Tag), float>();
		private Dictionary<(int storage, Tag tag), float> _current = new Dictionary<(int, Tag), float>();
		private float _timer;

		public override void OnSpawn()
		{
			base.OnSpawn();
			_storages = GetComponents<Storage>();
			// Not all buildings in the same frame.
			_timer = UnityEngine.Random.Range(0f, CheckInterval);
		}

		private void Update()
		{
			if (!inSession || _storages == null)
				return;
			_timer += Time.unscaledDeltaTime;
			if (_timer < CheckInterval)
				return;
			_timer = 0f;

			using var _ = Profiler.Scope();
			if (!isServer)
			{
				// Pipes still fill and empty the copy in here.
				Apply(_contents);
				return;
			}

			ReadMasses(_current);
			if (_contents.Length > 0 && !HasChanged(_sent, _current))
				return;
			_contents = Encode();
			(_sent, _current) = (_current, _sent);
		}

		private void ReadMasses(Dictionary<(int, Tag), float> masses)
		{
			masses.Clear();
			for (int i = 0; i < _storages.Length; i++)
			{
				foreach (var item in _storages[i].items)
				{
					if (item == null || !item.TryGetComponent<PrimaryElement>(out var element) || element.Mass <= 0f)
						continue;
					var key = (i, item.PrefabID());
					masses.TryGetValue(key, out float mass);
					masses[key] = mass + element.Mass;
				}
			}
		}

		internal static bool HasChanged(Dictionary<(int, Tag), float> sent, Dictionary<(int, Tag), float> current)
		{
			if (sent.Count != current.Count)
				return true;
			foreach (var entry in current)
				if (!sent.TryGetValue(entry.Key, out float mass) || Mathf.Abs(entry.Value - mass) > Mathf.Max(mass * Tolerance, MinDifference))
					return true;
			return false;
		}

		private byte[] Encode()
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream);
			writer.Write((byte)_storages.Length);
			foreach (var storage in _storages)
			{
				var blob = BuildingUtils.EncodeStorageToBytes(storage);
				writer.Write(blob.Length);
				writer.Write(blob);
			}
			writer.Flush();
			return stream.ToArray();
		}

		private void OnContentsChanged(byte[] oldValue, byte[] newValue)
		{
			using var _ = Profiler.Scope();
			if (!isServer && _storages != null)
				Apply(newValue);
		}

		private void Apply(byte[] contents)
		{
			if (contents == null || contents.Length == 0 || contents[0] != _storages.Length)
				return;
			using var reader = new BinaryReader(new MemoryStream(contents));
			reader.ReadByte();
			foreach (var storage in _storages)
			{
				var blob = reader.ReadBytes(reader.ReadInt32());
				if (TryAdjust(storage, blob))
					continue;
				BuildingUtils.RebuildStorageFromBytes(storage, blob);
				// Some listeners look at the item without checking for null.
				storage.Trigger((int)GameHashes.OnStorageChange, storage.gameObject);
			}
		}

		// Works when the same things are inside and only the amounts differ.
		private static bool TryAdjust(Storage storage, byte[] blob)
		{
			if (blob.Length < HeaderSize)
				return true;
			int count = BitConverter.ToInt32(blob, 4);
			if (count != storage.items.Count || blob.Length != HeaderSize + count * ItemSize)
				return false;
			for (int i = 0; i < count; i++)
			{
				var item = storage.items[i];
				if (item == null || item.PrefabID().GetHashCode() != BitConverter.ToInt32(blob, HeaderSize + i * ItemSize))
					return false;
			}
			for (int i = 0; i < count; i++)
			{
				if (!storage.items[i].TryGetComponent<PrimaryElement>(out var element))
					continue;
				element.Mass = BitConverter.ToSingle(blob, HeaderSize + i * ItemSize + 4);
				element.Temperature = BitConverter.ToSingle(blob, HeaderSize + i * ItemSize + 8);
			}
			return true;
		}
	}
}
