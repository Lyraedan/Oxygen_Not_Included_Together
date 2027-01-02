using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Shared.OxySync;

namespace ONI_Together.Networking.OxySync.Orders
{
	internal sealed class PlanningOrderDeltaCodec : ICodec<PlanningOrderDelta>
	{
		public static readonly PlanningOrderDeltaCodec Instance = new PlanningOrderDeltaCodec();

		private const byte CurrentVersion = 2;

		public byte[] Encode(PlanningOrderDelta delta)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			writer.Write(CurrentVersion);
			writer.Write(delta?.Revision ?? 0);

			var ops = delta?.Ops ?? new List<PlanningOrderOp>();
			int count = Math.Min(ops.Count, PlanningOrderFieldFormat.MaxEntryCount);
			writer.Write(count);
			for (int i = 0; i < count; i++)
				PlanningOrderFieldFormat.WriteOp(writer, ops[i]);

			return stream.ToArray();
		}

		public bool TryDecode(byte[] data, out PlanningOrderDelta delta)
		{
			delta = null;
			if (!PlanningOrderFieldFormat.IsPlausibleBlob(data))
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

				int count = PlanningOrderFieldFormat.ReadCount(reader, PlanningOrderFieldFormat.MaxEntryCount);
				if (count < 0)
					return false;

				var result = new PlanningOrderDelta { Revision = revision };
				for (int i = 0; i < count; i++)
				{
					if (!PlanningOrderFieldFormat.TryReadOp(reader, out var op))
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

	internal sealed class PlanningOrderSnapshotCodec : ICodec<List<PlanningOrderRecord>>
	{
		public static readonly PlanningOrderSnapshotCodec Instance = new PlanningOrderSnapshotCodec();

		private const byte CurrentVersion = 2;

		public byte[] Encode(List<PlanningOrderRecord> records)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			writer.Write(CurrentVersion);
			var list = new List<PlanningOrderRecord>(records ?? new List<PlanningOrderRecord>());
			list.Sort(PlanningOrderFieldFormat.CompareRecords);
			int count = Math.Min(list.Count, PlanningOrderFieldFormat.MaxEntryCount);
			writer.Write(count);
			for (int i = 0; i < count; i++)
				PlanningOrderFieldFormat.WriteRecord(writer, list[i]);

			return stream.ToArray();
		}

		public bool TryDecode(byte[] data, out List<PlanningOrderRecord> records)
		{
			records = null;
			if (!PlanningOrderFieldFormat.IsPlausibleBlob(data))
				return false;

			try
			{
				using var stream = new MemoryStream(data, false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);

				if (reader.ReadByte() != CurrentVersion)
					return false;

				int count = PlanningOrderFieldFormat.ReadCount(reader, PlanningOrderFieldFormat.MaxEntryCount);
				if (count < 0)
					return false;

				var result = new List<PlanningOrderRecord>(count);
				for (int i = 0; i < count; i++)
				{
					if (!PlanningOrderFieldFormat.TryReadRecord(reader, out var record))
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

	internal sealed class PlanningOrderCommandCodec : ICodec<PlanningOrderCommandBatch>
	{
		public static readonly PlanningOrderCommandCodec Instance = new PlanningOrderCommandCodec();

		private const byte CurrentVersion = 2;

		public byte[] Encode(PlanningOrderCommandBatch batch)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			writer.Write(CurrentVersion);
			writer.Write(batch?.ClientEpoch ?? 0);
			writer.Write(batch?.ClientSeq ?? 0);
			var ops = batch?.Ops ?? new List<PlanningOrderOp>();
			int count = Math.Min(ops.Count, PlanningOrderFieldFormat.MaxEntryCount);
			writer.Write(count);
			for (int i = 0; i < count; i++)
				PlanningOrderFieldFormat.WriteOp(writer, ops[i]);

			return stream.ToArray();
		}

		public bool TryDecode(byte[] data, out PlanningOrderCommandBatch batch)
		{
			batch = null;
			if (!PlanningOrderFieldFormat.IsPlausibleBlob(data))
				return false;

			try
			{
				using var stream = new MemoryStream(data, false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);

				if (reader.ReadByte() != CurrentVersion)
					return false;

				int clientEpoch = reader.ReadInt32();
				int clientSeq = reader.ReadInt32();
				if (clientSeq < 0)
					return false;

				int count = PlanningOrderFieldFormat.ReadCount(reader, PlanningOrderFieldFormat.MaxEntryCount);
				if (count < 0)
					return false;

				var result = new PlanningOrderCommandBatch { ClientEpoch = clientEpoch, ClientSeq = clientSeq };
				for (int i = 0; i < count; i++)
				{
					if (!PlanningOrderFieldFormat.TryReadOp(reader, out var op))
						return false;
					result.Ops.Add(op);
				}

				if (stream.Position != stream.Length)
					return false;

				batch = result;
				return true;
			}
			catch (Exception)
			{
				batch = null;
				return false;
			}
		}
	}
}
