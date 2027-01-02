using System;
using System.Collections.Generic;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Codecs.Building
{
	internal enum BuildingLifecyclePhase : byte
	{
		UnderConstruction = 0,
		Complete = 1,
	}

	internal enum BuildingLifecycleOpKind : byte
	{
		Upsert = 0,
		Remove = 1,
	}

	internal struct BuildingLifecycleKey : IEquatable<BuildingLifecycleKey>
	{
		public int WorldId;
		public int Cell;
		public int Layer;

		public BuildingLifecycleKey(int worldId, int cell, int layer)
		{
			WorldId = worldId;
			Cell = cell;
			Layer = layer;
		}

		public bool Equals(BuildingLifecycleKey other)
		{
			return WorldId == other.WorldId && Cell == other.Cell && Layer == other.Layer;
		}

		public override bool Equals(object obj)
		{
			return obj is BuildingLifecycleKey other && Equals(other);
		}

		public override int GetHashCode()
		{
			unchecked
			{
				int hash = WorldId;
				hash = (hash * 397) ^ Cell;
				hash = (hash * 397) ^ Layer;
				return hash;
			}
		}

		public static bool operator ==(BuildingLifecycleKey left, BuildingLifecycleKey right) => left.Equals(right);
		public static bool operator !=(BuildingLifecycleKey left, BuildingLifecycleKey right) => !left.Equals(right);
	}

	internal sealed class BuildingLifecycleRecord
	{
		public int WorldId;
		public int Cell;
		public int Layer;
		public BuildingLifecyclePhase Phase = BuildingLifecyclePhase.Complete;
		public string PrefabId = string.Empty;
		public int Orientation;
		public string FacadeId = "DEFAULT_FACADE";
		public List<string> MaterialTags = new List<string>();
		public bool HasPriority;
		public int PriorityClass;
		public int PriorityValue;
		public bool IsReplacement;
		public float Temperature = 293.15f;
		public float WorkTimeRemaining;
		public float WorkTimeTotal;
		public int UtilityConnections;
		public float CreationTime = -1f;
		public bool IsMarkedForDeconstruction;
		public bool AllowDeconstruction = true;
		public bool HasOwner;
		public ulong OwnerId;
		public Color OwnerColor = Color.white;

		public BuildingLifecycleKey Key => new BuildingLifecycleKey(WorldId, Cell, Layer);
	}

	internal sealed class BuildingLifecycleOp
	{
		public BuildingLifecycleOpKind Kind = BuildingLifecycleOpKind.Upsert;
		public BuildingLifecycleRecord Record;

		public static BuildingLifecycleOp Upsert(BuildingLifecycleRecord record)
		{
			return new BuildingLifecycleOp { Kind = BuildingLifecycleOpKind.Upsert, Record = record };
		}

		public static BuildingLifecycleOp Remove(BuildingLifecycleKey key)
		{
			return new BuildingLifecycleOp
			{
				Kind = BuildingLifecycleOpKind.Remove,
				Record = new BuildingLifecycleRecord { WorldId = key.WorldId, Cell = key.Cell, Layer = key.Layer },
			};
		}
	}

	internal sealed class BuildingLifecycleSnapshot
	{
		public int Revision;
		public List<BuildingLifecycleRecord> Records = new List<BuildingLifecycleRecord>();
	}

	internal sealed class BuildingLifecycleDelta
	{
		public int Revision;
		public List<BuildingLifecycleOp> Ops = new List<BuildingLifecycleOp>();
	}
}
