using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Shared.OxySync;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Codecs.Tiles
{
	internal sealed class WorldTileChunkCodec : ICodec<List<WorldTileCellRecord>>
	{
		public static readonly WorldTileChunkCodec Instance = new WorldTileChunkCodec();

		private const byte Version = 1;
		internal const int MaxRecords = 256;
		internal const int MaxBlobBytes = 64 * 1024;

		public byte[] Encode(List<WorldTileCellRecord> records)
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
				writer.Write(record.WorldId);
				writer.Write(record.Cell);
				writer.Write(record.Present);
				if (!record.Present)
					continue;

				writer.Write(record.ElementIdx);
				writer.Write(record.Mass);
				writer.Write(record.Temperature);
				writer.Write(record.DiseaseIdx);
				writer.Write(record.DiseaseCount);
			}
			return stream.ToArray();
		}

		public bool TryDecode(byte[] blob, out List<WorldTileCellRecord> records)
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

				var result = new List<WorldTileCellRecord>(count);
				var seen = new HashSet<long>();
				for (int i = 0; i < count; i++)
				{
					if (!TryReadRecord(reader, seen, out var record))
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

		private static bool TryReadRecord(BinaryReader reader, HashSet<long> seen, out WorldTileCellRecord record)
		{
			record = default;
			record.WorldId = reader.ReadInt32();
			record.Cell = reader.ReadInt32();
			record.Present = reader.ReadBoolean();
			record.DiseaseIdx = byte.MaxValue;

			if (record.WorldId < 0 || record.Cell < 0)
				return false;
			long key = ((long)record.WorldId << 32) | (uint)record.Cell;
			if (!seen.Add(key))
				return false;

			if (!record.Present)
				return true;

			record.ElementIdx = reader.ReadUInt16();
			record.Mass = reader.ReadSingle();
			record.Temperature = reader.ReadSingle();
			record.DiseaseIdx = reader.ReadByte();
			record.DiseaseCount = reader.ReadInt32();

			if (record.ElementIdx == ushort.MaxValue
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
	}
}
