using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Shared.OxySync;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Codecs.Plants
{
	internal sealed class PlantSpawnBatchCodec : ICodec<List<PlantSpawnData>>
	{
		public static readonly PlantSpawnBatchCodec Instance = new PlantSpawnBatchCodec();

		private const byte Version = 1;
		private const int MaxBatchRecords = 64;

		public byte[] Encode(List<PlantSpawnData> records)
		{
			using var _ = Profiler.Scope();
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			writer.Write(Version);
			int count = records != null ? Math.Min(records.Count, MaxBatchRecords) : 0;
			writer.Write((ushort)count);
			for (int i = 0; i < count; i++)
				PlantSpawnCodec.WriteFields(writer, records[i]);
			return stream.ToArray();
		}

		public bool TryDecode(byte[] blob, out List<PlantSpawnData> records)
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

				var result = new List<PlantSpawnData>(count);
				for (int i = 0; i < count; i++)
				{
					if (!PlantSpawnCodec.TryReadFields(reader, out var record))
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
	}
}
