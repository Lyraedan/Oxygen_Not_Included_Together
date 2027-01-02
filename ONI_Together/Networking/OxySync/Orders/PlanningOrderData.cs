using System;
using System.Collections.Generic;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Orders
{
	internal enum PlanningOrderKind : byte
	{
		Dig = 1,
		Mop = 2,
		Clear = 3,
		Disinfect = 4,
		Harvest = 5,
		EmptyPipe = 6,
		Deconstruct = 7,
		Attack = 8,
		Capture = 9,
		Priority = 10,
		Construct = 11,
	}

	internal enum PlanningOrderOpKind : byte
	{
		Upsert = 0,
		Remove = 1,
	}

	internal struct PlanningOrderKey : IEquatable<PlanningOrderKey>
	{
		public int WorldId;
		public int TargetNetId;
		public int Cell;
		public byte Kind;

		public PlanningOrderKey(int worldId, int targetNetId, int cell, PlanningOrderKind kind)
			: this(worldId, targetNetId, cell, (byte)kind)
		{
		}

		private PlanningOrderKey(int worldId, int targetNetId, int cell, byte kind)
		{
			WorldId = worldId;
			TargetNetId = targetNetId;
			Cell = cell;
			Kind = kind;
		}

		public bool Equals(PlanningOrderKey other)
		{
			return WorldId == other.WorldId
				&& TargetNetId == other.TargetNetId
				&& Cell == other.Cell
				&& Kind == other.Kind;
		}

		public override bool Equals(object obj)
		{
			return obj is PlanningOrderKey other && Equals(other);
		}

		public override int GetHashCode()
		{
			unchecked
			{
				int hash = WorldId;
				hash = (hash * 397) ^ TargetNetId;
				hash = (hash * 397) ^ Cell;
				hash = (hash * 397) ^ Kind;
				return hash;
			}
		}

		public static bool operator ==(PlanningOrderKey left, PlanningOrderKey right) => left.Equals(right);
		public static bool operator !=(PlanningOrderKey left, PlanningOrderKey right) => !left.Equals(right);
	}

	internal struct PlanningOrderTarget : IEquatable<PlanningOrderTarget>
	{
		public int WorldId;
		public int TargetNetId;
		public int Cell;

		public PlanningOrderTarget(int worldId, int targetNetId, int cell)
		{
			WorldId = worldId;
			TargetNetId = targetNetId;
			Cell = targetNetId != 0 ? 0 : cell;
		}

		public bool IsCellTarget => TargetNetId == 0;

		public bool Equals(PlanningOrderTarget other)
		{
			return WorldId == other.WorldId && TargetNetId == other.TargetNetId && Cell == other.Cell;
		}

		public override bool Equals(object obj) => obj is PlanningOrderTarget other && Equals(other);

		public override int GetHashCode()
		{
			unchecked
			{
				int hash = WorldId;
				hash = (hash * 397) ^ TargetNetId;
				hash = (hash * 397) ^ Cell;
				return hash;
			}
		}
	}

	internal sealed class PlanningOrderRecord
	{
		public int WorldId;
		public int TargetNetId;
		public int Cell;
		public PlanningOrderKind Kind = PlanningOrderKind.Dig;
		public int Version;
		public int Flags;
		public bool HasPriority;
		public int PriorityClass;
		public int PriorityValue;
		public bool HasOwner;
		public ulong OwnerId;
		public Color OwnerColor = Color.white;

		public PlanningOrderKey Key => new PlanningOrderKey(WorldId, TargetNetId, TargetNetId != 0 ? 0 : Cell, Kind);

		public PlanningOrderTarget Target => new PlanningOrderTarget(WorldId, TargetNetId, Cell);
	}

	internal sealed class PlanningOrderOp
	{
		public PlanningOrderOpKind Kind = PlanningOrderOpKind.Upsert;
		public PlanningOrderRecord Record;

		public static PlanningOrderOp Upsert(PlanningOrderRecord record)
		{
			return new PlanningOrderOp { Kind = PlanningOrderOpKind.Upsert, Record = record };
		}

		public static PlanningOrderOp Remove(PlanningOrderKey key, int version = 0)
		{
			return new PlanningOrderOp
			{
				Kind = PlanningOrderOpKind.Remove,
				Record = new PlanningOrderRecord
				{
					WorldId = key.WorldId,
					TargetNetId = key.TargetNetId,
					Cell = key.Cell,
					Kind = (PlanningOrderKind)key.Kind,
					Version = version,
				},
			};
		}
	}

	internal sealed class PlanningOrderSnapshot
	{
		public int Revision;
		public List<PlanningOrderRecord> Records = new List<PlanningOrderRecord>();
	}

	internal sealed class PlanningOrderDelta
	{
		public int Revision;
		public List<PlanningOrderOp> Ops = new List<PlanningOrderOp>();
	}

	internal sealed class PlanningOrderCommandBatch
	{
		public int ClientEpoch;
		public int ClientSeq;
		public List<PlanningOrderOp> Ops = new List<PlanningOrderOp>();
	}
}
