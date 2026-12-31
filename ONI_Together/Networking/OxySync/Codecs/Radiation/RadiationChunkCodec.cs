using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Shared.OxySync;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Codecs.Radiation
{
	internal sealed class RadiationChunkCodec : ICodec<List<RadiationChunkRecord>>
	{
		public static readonly RadiationChunkCodec Instance = new RadiationChunkCodec();

		internal const int CellsPerChunk = 256;
		private const byte Version = 1;
		private const int MaxRecords = 64;
		private const int MaxBlobBytes = 64 * 1024;

		public byte[] Encode(List<RadiationChunkRecord> records)
		{
			using var _ = Profiler.Scope();
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			writer.Write(Version);
			int count = records != null ? Math.Min(records.Count, MaxRecords) : 0;
			writer.Write((byte)count);
			for (int i = 0; i < count; i++)
			{
				writer.Write(records[i].WorldId);
				writer.Write((ushort)records[i].ChunkX);
				writer.Write((ushort)records[i].ChunkY);
				WriteBands(writer, records[i].Bands);
			}
			return stream.ToArray();
		}

		public bool TryDecode(byte[] blob, out List<RadiationChunkRecord> records)
		{
			using var _ = Profiler.Scope();
			records = null;
			if (blob == null || blob.Length < 2 || blob.Length > MaxBlobBytes)
				return false;

			try
			{
				using var stream = new MemoryStream(blob, false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);
				if (reader.ReadByte() != Version)
					return false;
				int count = reader.ReadByte();
				if (count > MaxRecords)
					return false;

				var result = new List<RadiationChunkRecord>(count);
				for (int i = 0; i < count; i++)
				{
					var record = new RadiationChunkRecord
					{
						WorldId = reader.ReadInt32(),
						ChunkX = reader.ReadUInt16(),
						ChunkY = reader.ReadUInt16(),
					};
					if (record.WorldId < 0 || !TryReadBands(reader, out record.Bands))
						return false;
					result.Add(record);
				}
				if (stream.Position != stream.Length)
					return false;

				records = result;
				return true;
			}
			catch (EndOfStreamException)
			{
				return false;
			}
		}

		private static void WriteBands(BinaryWriter writer, byte[] bands)
		{
			int runs = 1;
			for (int i = 1; i < CellsPerChunk; i++)
			{
				if (bands[i] != bands[i - 1])
					runs++;
			}

			bool runLength = runs * 2 < CellsPerChunk;
			writer.Write(runLength);
			if (!runLength)
			{
				writer.Write(bands, 0, CellsPerChunk);
				return;
			}

			int start = 0;
			for (int i = 1; i <= CellsPerChunk; i++)
			{
				if (i < CellsPerChunk && bands[i] == bands[start])
					continue;
				writer.Write((byte)(i - start - 1));
				writer.Write(bands[start]);
				start = i;
			}
		}

		private static bool TryReadBands(BinaryReader reader, out byte[] bands)
		{
			bands = new byte[CellsPerChunk];
			if (!reader.ReadBoolean())
				return reader.Read(bands, 0, CellsPerChunk) == CellsPerChunk;

			int index = 0;
			while (index < CellsPerChunk)
			{
				int length = reader.ReadByte() + 1;
				byte band = reader.ReadByte();
				if (index + length > CellsPerChunk)
					return false;
				for (int i = 0; i < length; i++)
					bands[index++] = band;
			}
			return true;
		}
	}
}
