using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Shared.OxySync;

namespace ONI_Together.Networking.OxySync.Codecs.Building
{
	internal sealed class BuildingLifecycleSnapshotCodec : ICodec<BuildingLifecycleSnapshot>
	{
		public static readonly BuildingLifecycleSnapshotCodec Instance = new BuildingLifecycleSnapshotCodec();

		private const byte CurrentVersion = 1;

		public byte[] Encode(BuildingLifecycleSnapshot snapshot)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			writer.Write(CurrentVersion);
			writer.Write(snapshot?.Revision ?? 0);

			var records = new List<BuildingLifecycleRecord>(snapshot?.Records ?? new List<BuildingLifecycleRecord>());
			records.Sort(BuildingLifecycleFieldFormat.CompareKeys);
			int count = Math.Min(records.Count, BuildingLifecycleFieldFormat.MaxEntryCount);
			writer.Write(count);
			for (int i = 0; i < count; i++)
				BuildingLifecycleFieldFormat.WriteRecord(writer, records[i]);

			return stream.ToArray();
		}

		public bool TryDecode(byte[] data, out BuildingLifecycleSnapshot snapshot)
		{
			snapshot = null;
			if (!BuildingLifecycleFieldFormat.IsPlausibleBlob(data))
				return false;

			try
			{
				using var stream = new MemoryStream(data, false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);

				if (reader.ReadByte() != CurrentVersion)
					return false;

				int revision = reader.ReadInt32();
				if (revision < 0)
					return false;

				int count = BuildingLifecycleFieldFormat.ReadCount(reader, BuildingLifecycleFieldFormat.MaxEntryCount);
				if (count < 0)
					return false;

				var result = new BuildingLifecycleSnapshot { Revision = revision };
				for (int i = 0; i < count; i++)
				{
					if (!BuildingLifecycleFieldFormat.TryReadRecord(reader, out var record))
						return false;
					result.Records.Add(record);
				}

				if (stream.Position != stream.Length)
					return false;

				snapshot = result;
				return true;
			}
			catch (Exception)
			{
				snapshot = null;
				return false;
			}
		}
	}
}
