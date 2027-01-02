using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Shared.OxySync;

namespace ONI_Together.Networking.OxySync.Codecs.ConduitContents
{
	internal static class ConduitContentsFieldFormat
	{
		internal const int MaxEntryCount = 4096;
		internal const int MaxBlobBytes = 64 * 1024;

		public static bool IsPlausibleBlob(byte[] data)
		{
			return data != null && data.Length > 0 && data.Length <= MaxBlobBytes;
		}

		public static int ReadCount(BinaryReader reader, int max)
		{
			int count = reader.ReadInt32();
			if (count < 0 || count > max)
				return -1;
			return count;
		}

		public static void WriteRecord(BinaryWriter writer, ConduitContentsRecord record)
		{
			record ??= new ConduitContentsRecord();
			writer.Write(record.WorldId);
			writer.Write(record.Cell);
			writer.Write(record.ConduitType);
			writer.Write(record.Element);
			writer.Write(record.MassUnits);
			writer.Write(record.TemperatureUnits);
			writer.Write(record.DiseaseIdx);
			writer.Write(record.DiseaseCount);
			writer.Write(record.FlowDirection);
			writer.Write(record.FlowElement);
			writer.Write(record.FlowMassUnits);
			writer.Write(record.FlowTemperatureUnits);
			writer.Write(record.FlowDiseaseIdx);
			writer.Write(record.FlowDiseaseCount);
			writer.Write(record.Version);
		}

		public static bool TryReadRecord(BinaryReader reader, out ConduitContentsRecord record)
		{
			record = new ConduitContentsRecord
			{
				WorldId = reader.ReadInt32(),
				Cell = reader.ReadInt32(),
				ConduitType = reader.ReadByte(),
				Element = reader.ReadInt32(),
				MassUnits = reader.ReadInt32(),
				TemperatureUnits = reader.ReadInt32(),
				DiseaseIdx = reader.ReadByte(),
				DiseaseCount = reader.ReadInt32(),
				FlowDirection = reader.ReadByte(),
				FlowElement = reader.ReadInt32(),
				FlowMassUnits = reader.ReadInt32(),
				FlowTemperatureUnits = reader.ReadInt32(),
				FlowDiseaseIdx = reader.ReadByte(),
				FlowDiseaseCount = reader.ReadInt32(),
				Version = reader.ReadInt32(),
			};

			if (record.WorldId < 0 || record.Cell < 0)
				return false;
			if (!ConduitContentsConstants.IsValidConduitType(record.ConduitType))
				return false;
			if (record.MassUnits < 0)
				return false;
			if (record.DiseaseCount < 0 || record.FlowMassUnits < 0 || record.FlowDiseaseCount < 0)
				return false;
			if (record.FlowDirection > (byte)ConduitFlow.FlowDirections.All)
				return false;
			if (record.Version < 0)
				return false;
			return true;
		}

		public static void WriteOp(BinaryWriter writer, ConduitContentsOp op)
		{
			op ??= new ConduitContentsOp();
			writer.Write((byte)op.Kind);
			WriteRecord(writer, op.Record);
		}

		public static bool TryReadOp(BinaryReader reader, out ConduitContentsOp op)
		{
			op = null;
			var kind = (ConduitContentsOpKind)reader.ReadByte();
			if (!Enum.IsDefined(typeof(ConduitContentsOpKind), kind))
				return false;
			if (!TryReadRecord(reader, out var record))
				return false;
			op = new ConduitContentsOp { Kind = kind, Record = record };
			return true;
		}
	}

	internal sealed class ConduitContentsSnapshotCodec : ICodec<List<ConduitContentsRecord>>
	{
		public static readonly ConduitContentsSnapshotCodec Instance = new ConduitContentsSnapshotCodec();

		private const byte CurrentVersion = 1;

		public byte[] Encode(List<ConduitContentsRecord> records)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			var sorted = records != null
				? new List<ConduitContentsRecord>(records)
				: new List<ConduitContentsRecord>();
			sorted.Sort(ConduitContentsComparer.CompareKeys);
			int count = Math.Min(sorted.Count, ConduitContentsFieldFormat.MaxEntryCount);
			writer.Write(CurrentVersion);
			writer.Write(count);
			for (int i = 0; i < count; i++)
				ConduitContentsFieldFormat.WriteRecord(writer, sorted[i]);
			return stream.ToArray();
		}

		public bool TryDecode(byte[] data, out List<ConduitContentsRecord> records)
		{
			records = null;
			if (!ConduitContentsFieldFormat.IsPlausibleBlob(data))
				return false;

			try
			{
				using var stream = new MemoryStream(data, false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);
				if (reader.ReadByte() != CurrentVersion)
					return false;
				int count = ConduitContentsFieldFormat.ReadCount(reader, ConduitContentsFieldFormat.MaxEntryCount);
				if (count < 0)
					return false;

				var result = new List<ConduitContentsRecord>(count);
				for (int i = 0; i < count; i++)
				{
					if (!ConduitContentsFieldFormat.TryReadRecord(reader, out var record))
						return false;
					result.Add(record);
				}
				if (stream.Position != stream.Length)
					return false;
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

	internal sealed class ConduitContentsDeltaCodec : ICodec<ConduitContentsDelta>
	{
		public static readonly ConduitContentsDeltaCodec Instance = new ConduitContentsDeltaCodec();

		private const byte CurrentVersion = 1;

		public byte[] Encode(ConduitContentsDelta delta)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			writer.Write(CurrentVersion);
			writer.Write(delta?.Revision ?? 0);
			var ops = delta?.Ops ?? new List<ConduitContentsOp>();
			int count = Math.Min(ops.Count, ConduitContentsFieldFormat.MaxEntryCount);
			writer.Write(count);
			for (int i = 0; i < count; i++)
				ConduitContentsFieldFormat.WriteOp(writer, ops[i]);
			return stream.ToArray();
		}

		public bool TryDecode(byte[] data, out ConduitContentsDelta delta)
		{
			delta = null;
			if (!ConduitContentsFieldFormat.IsPlausibleBlob(data))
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
				int count = ConduitContentsFieldFormat.ReadCount(reader, ConduitContentsFieldFormat.MaxEntryCount);
				if (count < 0)
					return false;

				var result = new ConduitContentsDelta { Revision = revision };
				for (int i = 0; i < count; i++)
				{
					if (!ConduitContentsFieldFormat.TryReadOp(reader, out var op))
						return false;
					result.Ops.Add(op);
				}
				if (stream.Position != stream.Length)
					return false;
				delta = result;
				return true;
			}
			catch (Exception)
			{
				delta = null;
				return false;
			}
		}
	}
}
