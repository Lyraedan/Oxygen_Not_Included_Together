using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Shared.OxySync;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Codecs.GroundItems
{
	internal sealed class GroundItemReconRecordListCodec : ICodec<List<GroundItemReconRecord>>
	{
		public static readonly GroundItemReconRecordListCodec Instance = new GroundItemReconRecordListCodec();

		private const byte Version = 1;
		internal const int MaxBatchRecords = 128;
		internal const int MaxTagLength = 256;
		internal const int MaxBlobBytes = 1024 * 1024;

		public byte[] Encode(List<GroundItemReconRecord> records)
		{
			using var _ = Profiler.Scope();
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			writer.Write(Version);
			int count = records != null ? Math.Min(records.Count, MaxBatchRecords) : 0;
			writer.Write((ushort)count);
			for (int i = 0; i < count; i++)
			{
				var record = records[i];
				writer.Write(record.NetId);
				writer.Write(record.WorldId);
				writer.Write(record.Position.x);
				writer.Write(record.Position.y);
				writer.Write(record.Position.z);
				writer.Write(record.PrefabTag ?? string.Empty);
				writer.Write(record.IsSubstance);
				writer.Write(record.ElementId);
				writer.Write(record.IsActive);
				writer.Write(record.Mass);
				writer.Write(record.Temperature);
				writer.Write(record.DiseaseIdx);
				writer.Write(record.DiseaseCount);
			}
			return stream.ToArray();
		}

		public bool TryDecode(byte[] blob, out List<GroundItemReconRecord> records)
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
				if (count < 0 || count > MaxBatchRecords)
					return false;

				var result = new List<GroundItemReconRecord>(count);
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

		private static bool TryReadRecord(BinaryReader reader, out GroundItemReconRecord record)
		{
			record = default;
			record.NetId = reader.ReadInt32();
			record.WorldId = reader.ReadInt32();
			float x = reader.ReadSingle();
			float y = reader.ReadSingle();
			float z = reader.ReadSingle();
			record.PrefabTag = reader.ReadString();
			record.IsSubstance = reader.ReadBoolean();
			record.ElementId = reader.ReadInt32();
			record.IsActive = reader.ReadBoolean();
			record.Mass = reader.ReadSingle();
			record.Temperature = reader.ReadSingle();
			record.DiseaseIdx = reader.ReadByte();
			record.DiseaseCount = reader.ReadInt32();

			if (record.NetId == 0
				|| record.WorldId < 0
				|| string.IsNullOrEmpty(record.PrefabTag)
				|| record.PrefabTag.Length > MaxTagLength
				|| !IsFinite(x) || !IsFinite(y) || !IsFinite(z)
				|| !IsFinite(record.Mass) || record.Mass < 0f
				|| !IsFinite(record.Temperature)
				|| record.DiseaseCount < 0)
			{
				record = default;
				return false;
			}

			record.Position = new Vector3(x, y, z);
			return true;
		}

		private static bool IsFinite(float value)
		{
			return !float.IsNaN(value) && !float.IsInfinity(value);
		}
	}
}
