using System;
using System.IO;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Orders
{
	internal static class PlanningOrderFieldFormat
	{
		internal const int MaxEntryCount = 200000;
		internal const int MaxBlobBytes = 8 * 1024 * 1024;

		public static bool IsPlausibleBlob(byte[] data)
		{
			return data != null && data.Length > 0 && data.Length <= MaxBlobBytes;
		}

		public static bool IsValidRecord(PlanningOrderRecord record)
		{
			if (record == null)
				return false;
			if (record.WorldId < 0)
				return false;
			if (record.Cell < 0)
				return false;
			if (!Enum.IsDefined(typeof(PlanningOrderKind), record.Kind))
				return false;
			return true;
		}

		public static int ReadCount(BinaryReader reader, int max)
		{
			int count = reader.ReadInt32();
			if (count < 0 || count > max)
				return -1;
			return count;
		}

		public static int CompareRecords(PlanningOrderRecord a, PlanningOrderRecord b)
		{
			if (a == null && b == null)
				return 0;
			if (a == null)
				return -1;
			if (b == null)
				return 1;

			int compare = a.WorldId.CompareTo(b.WorldId);
			if (compare != 0)
				return compare;
			compare = a.Cell.CompareTo(b.Cell);
			if (compare != 0)
				return compare;
			compare = a.TargetNetId.CompareTo(b.TargetNetId);
			if (compare != 0)
				return compare;
			return ((byte)a.Kind).CompareTo((byte)b.Kind);
		}

		public static void WriteRecord(BinaryWriter writer, PlanningOrderRecord record)
		{
			record ??= new PlanningOrderRecord();
			writer.Write(record.WorldId);
			writer.Write(record.TargetNetId);
			writer.Write(record.Cell);
			writer.Write((byte)record.Kind);
			writer.Write(record.Version);
			writer.Write(record.Flags);
			writer.Write(record.HasPriority);
			writer.Write(record.PriorityClass);
			writer.Write(record.PriorityValue);
			writer.Write(record.HasOwner);
			writer.Write(record.OwnerId);
			writer.Write(record.OwnerColor.r);
			writer.Write(record.OwnerColor.g);
			writer.Write(record.OwnerColor.b);
			writer.Write(record.OwnerColor.a);
		}

		public static bool TryReadRecord(BinaryReader reader, out PlanningOrderRecord record)
		{
			record = null;

			int worldId = reader.ReadInt32();
			int targetNetId = reader.ReadInt32();
			int cell = reader.ReadInt32();
			var kind = (PlanningOrderKind)reader.ReadByte();
			if (worldId < 0 || cell < 0 || !Enum.IsDefined(typeof(PlanningOrderKind), kind))
				return false;

			var result = new PlanningOrderRecord
			{
				WorldId = worldId,
				TargetNetId = targetNetId,
				Cell = cell,
				Kind = kind,
				Version = reader.ReadInt32(),
				Flags = reader.ReadInt32(),
				HasPriority = reader.ReadBoolean(),
				PriorityClass = reader.ReadInt32(),
				PriorityValue = reader.ReadInt32(),
				HasOwner = reader.ReadBoolean(),
				OwnerId = reader.ReadUInt64(),
				OwnerColor = new Color(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
			};

			if (!IsFinite(result.OwnerColor))
				return false;

			record = result;
			return true;
		}

		public static void WriteOp(BinaryWriter writer, PlanningOrderOp op)
		{
			op ??= new PlanningOrderOp();
			writer.Write((byte)op.Kind);
			var record = op.Record ?? new PlanningOrderRecord();
			if (op.Kind == PlanningOrderOpKind.Upsert)
			{
				WriteRecord(writer, record);
			}
			else
			{
				var key = record.Key;
				writer.Write(key.WorldId);
				writer.Write(key.TargetNetId);
				writer.Write(key.Cell);
				writer.Write(key.Kind);
				writer.Write(record.Version);
			}
		}

		public static bool TryReadOp(BinaryReader reader, out PlanningOrderOp op)
		{
			op = null;
			var kind = (PlanningOrderOpKind)reader.ReadByte();
			if (!Enum.IsDefined(typeof(PlanningOrderOpKind), kind))
				return false;

			if (kind == PlanningOrderOpKind.Upsert)
			{
				if (!TryReadRecord(reader, out var record))
					return false;
				op = PlanningOrderOp.Upsert(record);
				return true;
			}

			int worldId = reader.ReadInt32();
			int targetNetId = reader.ReadInt32();
			int cell = reader.ReadInt32();
			byte orderKind = reader.ReadByte();
			int version = reader.ReadInt32();
			if (worldId < 0 || cell < 0 || version < 0
				|| !Enum.IsDefined(typeof(PlanningOrderKind), (PlanningOrderKind)orderKind))
				return false;

			op = PlanningOrderOp.Remove(new PlanningOrderKey(worldId, targetNetId, cell, (PlanningOrderKind)orderKind), version);
			return true;
		}

		private static bool IsFinite(Color color)
		{
			return !float.IsNaN(color.r) && !float.IsInfinity(color.r)
				&& !float.IsNaN(color.g) && !float.IsInfinity(color.g)
				&& !float.IsNaN(color.b) && !float.IsInfinity(color.b)
				&& !float.IsNaN(color.a) && !float.IsInfinity(color.a);
		}
	}
}
