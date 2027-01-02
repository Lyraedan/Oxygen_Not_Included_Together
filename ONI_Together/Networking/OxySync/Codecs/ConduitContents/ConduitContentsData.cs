using System;
using System.Collections.Generic;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Codecs.ConduitContents
{
	internal static class ConduitContentsConstants
	{
		public const byte Gas = 0;
		public const byte Liquid = 1;

		// Mass is quantized to 10 g units and temperature to 0.5 K units. The legacy
		// pipe packet used the same thresholds only for delta detection, which meant
		// hash comparisons could disagree with what was actually sent.
		public const float MassUnitsPerKg = 100f;
		public const float TemperatureUnitsPerKelvin = 2f;

		public static bool IsValidConduitType(byte conduitType)
		{
			return conduitType == Gas || conduitType == Liquid;
		}

		public static int MassToUnits(float mass)
		{
			if (float.IsNaN(mass) || float.IsInfinity(mass) || mass <= 0f)
				return 0;
			return Mathf.Max(0, Mathf.RoundToInt(mass * MassUnitsPerKg));
		}

		public static float UnitsToMass(int units)
		{
			return units <= 0 ? 0f : units / MassUnitsPerKg;
		}

		public static int TemperatureToUnits(float temperature)
		{
			if (float.IsNaN(temperature) || float.IsInfinity(temperature))
				return 0;
			return Mathf.RoundToInt(temperature * TemperatureUnitsPerKelvin);
		}

		public static float UnitsToTemperature(int units)
		{
			return units / TemperatureUnitsPerKelvin;
		}
	}

	internal struct ConduitContentsKey : IEquatable<ConduitContentsKey>
	{
		public int WorldId;
		public int Cell;
		public byte ConduitType;

		public ConduitContentsKey(int worldId, int cell, byte conduitType)
		{
			WorldId = worldId;
			Cell = cell;
			ConduitType = conduitType;
		}

		public bool Equals(ConduitContentsKey other)
		{
			return WorldId == other.WorldId && Cell == other.Cell && ConduitType == other.ConduitType;
		}

		public override bool Equals(object obj)
		{
			return obj is ConduitContentsKey other && Equals(other);
		}

		public override int GetHashCode()
		{
			unchecked
			{
				int hash = WorldId;
				hash = (hash * 397) ^ Cell;
				hash = (hash * 397) ^ ConduitType;
				return hash;
			}
		}

		public static bool operator ==(ConduitContentsKey left, ConduitContentsKey right) => left.Equals(right);
		public static bool operator !=(ConduitContentsKey left, ConduitContentsKey right) => !left.Equals(right);
	}

	internal sealed class ConduitContentsRecord
	{
		public int WorldId;
		public int Cell;
		public byte ConduitType;
		public int Element;
		public int MassUnits;
		public int TemperatureUnits;
		public byte DiseaseIdx;
		public int DiseaseCount;
		public byte FlowDirection;
		public int FlowElement;
		public int FlowMassUnits;
		public int FlowTemperatureUnits;
		public byte FlowDiseaseIdx;
		public int FlowDiseaseCount;
		public int Version;

		public ConduitContentsKey Key => new ConduitContentsKey(WorldId, Cell, ConduitType);
	}

	internal enum ConduitContentsOpKind : byte
	{
		Upsert = 0,
		Remove = 1,
	}

	internal sealed class ConduitContentsOp
	{
		public ConduitContentsOpKind Kind;
		public ConduitContentsRecord Record;

		public static ConduitContentsOp Upsert(ConduitContentsRecord record)
		{
			return new ConduitContentsOp { Kind = ConduitContentsOpKind.Upsert, Record = record };
		}

		public static ConduitContentsOp Remove(ConduitContentsKey key, int version)
		{
			return new ConduitContentsOp
			{
				Kind = ConduitContentsOpKind.Remove,
				Record = CreateEmptyRecord(key, version),
			};
		}

		public static ConduitContentsRecord CreateEmptyRecord(ConduitContentsKey key, int version)
		{
			return new ConduitContentsRecord
			{
				WorldId = key.WorldId,
				Cell = key.Cell,
				ConduitType = key.ConduitType,
				Element = (int)SimHashes.Vacuum,
				DiseaseIdx = byte.MaxValue,
				FlowDirection = (byte)ConduitFlow.FlowDirections.None,
				FlowElement = (int)SimHashes.Vacuum,
				FlowDiseaseIdx = byte.MaxValue,
				Version = version,
			};
		}
	}

	internal sealed class ConduitContentsDelta
	{
		public int Revision;
		public List<ConduitContentsOp> Ops = new List<ConduitContentsOp>();
	}

	internal static class ConduitContentsComparer
	{
		public static bool CanonicalEquals(ConduitContentsRecord a, ConduitContentsRecord b)
		{
			if (ReferenceEquals(a, b))
				return true;
			if (a == null || b == null)
				return false;

			return a.WorldId == b.WorldId
				&& a.Cell == b.Cell
				&& a.ConduitType == b.ConduitType
				&& a.Element == b.Element
				&& a.MassUnits == b.MassUnits
				&& a.TemperatureUnits == b.TemperatureUnits
				&& a.DiseaseIdx == b.DiseaseIdx
				&& a.DiseaseCount == b.DiseaseCount
				&& a.FlowDirection == b.FlowDirection
				&& a.FlowElement == b.FlowElement
				&& a.FlowMassUnits == b.FlowMassUnits
				&& a.FlowTemperatureUnits == b.FlowTemperatureUnits
				&& a.FlowDiseaseIdx == b.FlowDiseaseIdx
				&& a.FlowDiseaseCount == b.FlowDiseaseCount;
		}

		public static int CompareKeys(ConduitContentsRecord a, ConduitContentsRecord b)
		{
			if (ReferenceEquals(a, b))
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
			return a.ConduitType.CompareTo(b.ConduitType);
		}

		public static int CompareKeys(ConduitContentsKey a, ConduitContentsKey b)
		{
			int compare = a.WorldId.CompareTo(b.WorldId);
			if (compare != 0)
				return compare;
			compare = a.Cell.CompareTo(b.Cell);
			if (compare != 0)
				return compare;
			return a.ConduitType.CompareTo(b.ConduitType);
		}
	}
}
