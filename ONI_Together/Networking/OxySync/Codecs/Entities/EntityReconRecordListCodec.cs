using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Shared.OxySync;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Codecs.Entities
{
	internal sealed class EntityReconRecordListCodec : ICodec<List<EntityReconRecord>>
	{
		public static readonly EntityReconRecordListCodec Instance = new EntityReconRecordListCodec();

		private const byte Version = 1;
		internal const int MaxBatchRecords = 256;
		internal const int MaxTagLength = 256;
		internal const int MaxNameLength = 512;

		public byte[] Encode(List<EntityReconRecord> records)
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
				writer.Write(record.Kind);
				writer.Write(record.PrefabTag ?? string.Empty);
				writer.Write(record.PersonalityHash);
				writer.Write(record.Name ?? string.Empty);
				writer.Write(record.NameStringKey ?? string.Empty);
				writer.Write(record.GenderStringKey ?? string.Empty);
				writer.Write(record.StickerType ?? string.Empty);
				writer.Write(record.VoiceIdx);
				writer.Write(record.ArrivalTime);
				writer.Write(record.Mass);
				writer.Write(record.Temperature);
				writer.Write(record.DiseaseIdx);
				writer.Write(record.DiseaseCount);
			}
			return stream.ToArray();
		}

		public bool TryDecode(byte[] blob, out List<EntityReconRecord> records)
		{
			using var _ = Profiler.Scope();
			records = null;
			if (blob == null || blob.Length < 3)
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

				var result = new List<EntityReconRecord>(count);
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

		private static bool TryReadRecord(BinaryReader reader, out EntityReconRecord record)
		{
			record = default;
			record.NetId = reader.ReadInt32();
			record.WorldId = reader.ReadInt32();
			float x = reader.ReadSingle();
			float y = reader.ReadSingle();
			float z = reader.ReadSingle();
			record.Kind = reader.ReadByte();
			record.PrefabTag = reader.ReadString();
			record.PersonalityHash = reader.ReadInt32();
			record.Name = reader.ReadString();
			record.NameStringKey = reader.ReadString();
			record.GenderStringKey = reader.ReadString();
			record.StickerType = reader.ReadString();
			record.VoiceIdx = reader.ReadInt32();
			record.ArrivalTime = reader.ReadSingle();
			record.Mass = reader.ReadSingle();
			record.Temperature = reader.ReadSingle();
			record.DiseaseIdx = reader.ReadByte();
			record.DiseaseCount = reader.ReadInt32();

			if (record.NetId == 0
				|| record.WorldId < 0
				|| record.Kind < EntityReconKind.Duplicant
				|| record.Kind > EntityReconKind.Egg
				|| string.IsNullOrEmpty(record.PrefabTag)
				|| record.PrefabTag.Length > MaxTagLength
				|| record.Name.Length > MaxNameLength
				|| record.NameStringKey.Length > MaxTagLength
				|| record.GenderStringKey.Length > MaxTagLength
				|| record.StickerType.Length > MaxTagLength
				|| !IsFinite(x) || !IsFinite(y) || !IsFinite(z)
				|| !IsFinite(record.ArrivalTime)
				|| !IsFinite(record.Mass)
				|| !IsFinite(record.Temperature))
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
