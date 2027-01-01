using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using Shared.OxySync;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Codecs.CarriedItems
{
	internal sealed class CarryStorageStateCodec : ICodec<List<CarryStorageItemRecord>>
	{
		public static readonly CarryStorageStateCodec Instance = new CarryStorageStateCodec();

		private const byte Version = 1;
		internal const int MaxRecords = 256;
		internal const int MaxTagLength = 256;
		internal const int MaxBlobBytes = 512 * 1024;

		public byte[] Encode(List<CarryStorageItemRecord> records)
		{
			using var _ = Profiler.Scope();
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			writer.Write(Version);
			int count = records != null ? Math.Min(records.Count, MaxRecords) : 0;
			writer.Write((ushort)count);
			for (int i = 0; i < count; i++)
			{
				var record = records[i];
				writer.Write(record.NetId);
				writer.Write(record.PrefabTag ?? string.Empty);
				writer.Write(record.IsSubstance);
				writer.Write(record.ElementId);
				writer.Write(record.Mass);
				writer.Write(record.Temperature);
				writer.Write(record.DiseaseIdx);
				writer.Write(record.DiseaseCount);
			}
			return stream.ToArray();
		}

		public bool TryDecode(byte[] blob, out List<CarryStorageItemRecord> records)
		{
			using var _ = Profiler.Scope();
			records = null;
			if (blob == null || blob.Length < 3 || blob.Length > MaxBlobBytes)
				return false;

			try
			{
				using var stream = new MemoryStream(blob, false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);
				if (reader.ReadByte() != Version)
					return false;

				int count = reader.ReadUInt16();
				if (count < 0 || count > MaxRecords)
					return false;

				var result = new List<CarryStorageItemRecord>(count);
				for (int i = 0; i < count; i++)
				{
					if (!TryReadRecord(reader, out var record))
					{
						records = null;
						return false;
					}
					result.Add(record);
				}
				records = result;
				return true;
			}
			catch (Exception)
			{
				records = null;
				return false;
			}
		}

		private static bool TryReadRecord(BinaryReader reader, out CarryStorageItemRecord record)
		{
			record = default;
			record.NetId = reader.ReadInt32();
			record.PrefabTag = reader.ReadString();
			record.IsSubstance = reader.ReadBoolean();
			record.ElementId = reader.ReadInt32();
			record.Mass = reader.ReadSingle();
			record.Temperature = reader.ReadSingle();
			record.DiseaseIdx = reader.ReadByte();
			record.DiseaseCount = reader.ReadInt32();

			if (record.NetId == 0
				|| string.IsNullOrEmpty(record.PrefabTag)
				|| record.PrefabTag.Length > MaxTagLength
				|| record.IsSubstance && record.ElementId == 0
				|| !IsFinite(record.Mass) || record.Mass < 0f
				|| !IsFinite(record.Temperature)
				|| record.DiseaseCount < 0)
			{
				record = default;
				return false;
			}
			return true;
		}

		private static bool IsFinite(float value)
		{
			return !float.IsNaN(value) && !float.IsInfinity(value);
		}

		public static List<CarryStorageItemRecord> Capture(Storage storage)
		{
			using var scope = Profiler.Scope();
			var result = new List<CarryStorageItemRecord>();
			if (storage == null || storage.items == null)
				return result;

			for (int i = 0; i < storage.items.Count && result.Count < MaxRecords; i++)
			{
				var go = storage.items[i];
				if (go == null)
					continue;
				if (!go.TryGetComponent<KPrefabID>(out var kpid) || kpid == null)
					continue;

				string prefabTag = kpid.PrefabTag.Name;
				if (string.IsNullOrEmpty(prefabTag))
					prefabTag = go.PrefabID().Name;
				if (string.IsNullOrEmpty(prefabTag) || prefabTag.Length > MaxTagLength)
					continue;

				var identity = go.GetExistingNetIdentity();
				if (identity == null || identity.NetId == 0)
					continue;

				var record = new CarryStorageItemRecord
				{
					NetId = identity.NetId,
					PrefabTag = prefabTag,
					DiseaseIdx = byte.MaxValue,
				};

				if (go.TryGetComponent<PrimaryElement>(out var pe) && pe != null)
				{
					record.Mass = pe.Mass;
					record.Temperature = pe.Temperature;
					record.DiseaseIdx = pe.DiseaseIdx;
					record.DiseaseCount = pe.DiseaseCount;
					record.ElementId = (int)pe.ElementID;
					record.IsSubstance = pe.Element != null
						&& pe.Mass > 0f
						&& pe.ElementID != SimHashes.Creature
						&& pe.ElementID != SimHashes.Void
						&& go.TryGetComponent<SubstanceChunk>(out _);
				}
				if (!float.IsNaN(record.Mass) && !float.IsInfinity(record.Mass)
					&& !float.IsNaN(record.Temperature) && !float.IsInfinity(record.Temperature))
				{
					result.Add(record);
				}
			}
			return result;
		}
	}
}
