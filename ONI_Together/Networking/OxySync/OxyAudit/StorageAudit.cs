using System;
using System.Collections.Generic;
using System.IO;
using ONI_Together.Networking.OxySync.OxyRecon;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.OxyAudit
{
	internal sealed class StorageAuditRecord
	{
		public int NetId;
		// kg per item type (prefab tag hash)
		public readonly Dictionary<int, float> Mass = new Dictionary<int, float>();
	}

	internal struct StorageDifference
	{
		public int ItemHash;
		public float HostMass;
		public float ClientMass;
	}

	internal static class StorageAudit
	{
		private const float MinTolerance = 0.1f;
		private const float RelativeTolerance = 0.01f;

		public static StorageAuditRecord Capture(int netId, Storage storage)
		{
			var record = new StorageAuditRecord { NetId = netId };
			foreach (var item in storage.items)
			{
				if (item == null || !item.TryGetComponent<PrimaryElement>(out var element) || element.Mass <= 0f)
					continue;
				if (!item.TryGetComponent<KPrefabID>(out var prefab))
					continue;
				int hash = prefab.PrefabTag.GetHashCode();
				record.Mass.TryGetValue(hash, out float mass);
				record.Mass[hash] = mass + element.Mass;
			}
			return record;
		}

		// Doesn't depend on the order of storages or items, which differs between host and client.
		public static ulong Hash(IEnumerable<StorageAuditRecord> records)
		{
			var storages = new List<(ulong, ulong)>();
			foreach (var record in records)
			{
				var items = new List<(ulong, ulong)>();
				foreach (var pair in record.Mass)
					items.Add((HashInt(pair.Key), HashInt(Mathf.RoundToInt(pair.Value / MinTolerance))));
				storages.Add((HashInt(record.NetId), ChunkPresenceHash.CombineKeyed(items)));
			}
			return ChunkPresenceHash.CombineKeyed(storages);
		}

		private static ulong HashInt(int value)
		{
			var builder = ChunkPresenceHashBuilder.Create();
			builder.AddInt(value);
			return builder.Finish();
		}

		public static List<StorageDifference> Compare(StorageAuditRecord host, StorageAuditRecord client)
		{
			var differences = new List<StorageDifference>();
			var hashes = new HashSet<int>(host.Mass.Keys);
			hashes.UnionWith(client.Mass.Keys);
			foreach (int hash in hashes)
			{
				host.Mass.TryGetValue(hash, out float hostMass);
				client.Mass.TryGetValue(hash, out float clientMass);
				if (Math.Abs(hostMass - clientMass) > Math.Max(MinTolerance, hostMass * RelativeTolerance))
					differences.Add(new StorageDifference { ItemHash = hash, HostMass = hostMass, ClientMass = clientMass });
			}
			return differences;
		}

		// Every blob can be read on its own; a storage is never split.
		public static List<byte[]> Encode(IReadOnlyList<StorageAuditRecord> records, int maxBytes)
		{
			var blobs = new List<byte[]>();
			int next = 0;
			while (next < records.Count)
			{
				using var stream = new MemoryStream();
				using var writer = new BinaryWriter(stream);
				int first = next;
				while (next < records.Count && (next == first || stream.Length + SizeOf(records[next]) <= maxBytes))
				{
					var record = records[next++];
					writer.Write(record.NetId);
					writer.Write((ushort)record.Mass.Count);
					foreach (var pair in record.Mass)
					{
						writer.Write(pair.Key);
						writer.Write(pair.Value);
					}
				}
				blobs.Add(stream.ToArray());
			}
			return blobs;
		}

		private static int SizeOf(StorageAuditRecord record) => 6 + record.Mass.Count * 8;

		public static bool TryDecode(byte[] blob, out List<StorageAuditRecord> records)
		{
			records = new List<StorageAuditRecord>();
			if (blob == null)
				return false;

			using var stream = new MemoryStream(blob);
			using var reader = new BinaryReader(stream);
			while (stream.Position < stream.Length)
			{
				if (stream.Length - stream.Position < 6)
					return false;
				var record = new StorageAuditRecord { NetId = reader.ReadInt32() };
				int count = reader.ReadUInt16();
				if (stream.Length - stream.Position < count * 8)
					return false;
				for (int i = 0; i < count; i++)
				{
					int hash = reader.ReadInt32();
					record.Mass[hash] = reader.ReadSingle();
				}
				records.Add(record);
			}
			return true;
		}
	}
}
