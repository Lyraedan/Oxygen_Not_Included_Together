using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ONI_Together.Networking.OxySync.Codecs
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

	internal static class BuildingLifecycleSyncCodec
	{
		private const byte CurrentVersion = 1;
		private const int MaxEntryCount = 100000;
		private const int MaxMaterialCount = 64;
		private const int MaxStringLength = 512;
		private const int MaxBlobBytes = 8 * 1024 * 1024;

		public static byte[] EncodeSnapshot(BuildingLifecycleSnapshot snapshot)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			writer.Write(CurrentVersion);
			writer.Write(snapshot?.Revision ?? 0);

			var records = new List<BuildingLifecycleRecord>(snapshot?.Records ?? new List<BuildingLifecycleRecord>());
			records.Sort(CompareKeys);
			int count = Math.Min(records.Count, MaxEntryCount);
			writer.Write(count);
			for (int i = 0; i < count; i++)
				WriteRecord(writer, records[i]);

			return stream.ToArray();
		}

		public static bool TryDecodeSnapshot(byte[] data, out BuildingLifecycleSnapshot snapshot)
		{
			snapshot = null;
			if (!IsPlausibleBlob(data))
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

				int count = ReadCount(reader, MaxEntryCount);
				if (count < 0)
					return false;

				var result = new BuildingLifecycleSnapshot { Revision = revision };
				for (int i = 0; i < count; i++)
				{
					if (!TryReadRecord(reader, out var record))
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

		public static byte[] EncodeDelta(BuildingLifecycleDelta delta)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			writer.Write(CurrentVersion);
			writer.Write(delta?.Revision ?? 0);

			var ops = delta?.Ops ?? new List<BuildingLifecycleOp>();
			int count = Math.Min(ops.Count, MaxEntryCount);
			writer.Write(count);
			for (int i = 0; i < count; i++)
				WriteOp(writer, ops[i]);

			return stream.ToArray();
		}

		public static bool TryDecodeDelta(byte[] data, out BuildingLifecycleDelta delta)
		{
			delta = null;
			if (!IsPlausibleBlob(data))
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

				int count = ReadCount(reader, MaxEntryCount);
				if (count < 0)
					return false;

				var result = new BuildingLifecycleDelta { Revision = revision };
				for (int i = 0; i < count; i++)
				{
					if (!TryReadOp(reader, out var op))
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

		private static void WriteOp(BinaryWriter writer, BuildingLifecycleOp op)
		{
			op ??= new BuildingLifecycleOp();
			writer.Write((byte)op.Kind);
			var record = op.Record ?? new BuildingLifecycleRecord();
			if (op.Kind == BuildingLifecycleOpKind.Upsert)
			{
				WriteRecord(writer, record);
			}
			else
			{
				writer.Write(record.WorldId);
				writer.Write(record.Cell);
				writer.Write(record.Layer);
			}
		}

		private static bool TryReadOp(BinaryReader reader, out BuildingLifecycleOp op)
		{
			op = null;
			var kind = (BuildingLifecycleOpKind)reader.ReadByte();
			if (!Enum.IsDefined(typeof(BuildingLifecycleOpKind), kind))
				return false;

			if (kind == BuildingLifecycleOpKind.Upsert)
			{
				if (!TryReadRecord(reader, out var record))
					return false;
				op = BuildingLifecycleOp.Upsert(record);
				return true;
			}

			int worldId = reader.ReadInt32();
			int cell = reader.ReadInt32();
			int layer = reader.ReadInt32();
			if (!IsValidKey(worldId, cell, layer))
				return false;

			op = BuildingLifecycleOp.Remove(new BuildingLifecycleKey(worldId, cell, layer));
			return true;
		}

		private static void WriteRecord(BinaryWriter writer, BuildingLifecycleRecord record)
		{
			record ??= new BuildingLifecycleRecord();
			writer.Write(record.WorldId);
			writer.Write(record.Cell);
			writer.Write(record.Layer);
			writer.Write((byte)record.Phase);
			writer.Write(record.PrefabId ?? string.Empty);
			writer.Write(record.Orientation);
			writer.Write(record.FacadeId ?? "DEFAULT_FACADE");

			var materials = record.MaterialTags ?? new List<string>();
			int materialCount = Math.Min(materials.Count, MaxMaterialCount);
			writer.Write(materialCount);
			for (int i = 0; i < materialCount; i++)
				writer.Write(materials[i] ?? string.Empty);

			writer.Write(record.HasPriority);
			writer.Write(record.PriorityClass);
			writer.Write(record.PriorityValue);
			writer.Write(record.IsReplacement);
			writer.Write(SanitizeFloat(record.Temperature, 293.15f));
			writer.Write(SanitizeFloat(record.WorkTimeRemaining, 0f));
			writer.Write(SanitizeFloat(record.WorkTimeTotal, 0f));
			writer.Write(record.UtilityConnections);
			writer.Write(SanitizeFloat(record.CreationTime, -1f));
			writer.Write(record.IsMarkedForDeconstruction);
			writer.Write(record.AllowDeconstruction);
		}

		private static bool TryReadRecord(BinaryReader reader, out BuildingLifecycleRecord record)
		{
			record = null;

			int worldId = reader.ReadInt32();
			int cell = reader.ReadInt32();
			int layer = reader.ReadInt32();
			if (!IsValidKey(worldId, cell, layer))
				return false;

			var phase = (BuildingLifecyclePhase)reader.ReadByte();
			if (!Enum.IsDefined(typeof(BuildingLifecyclePhase), phase))
				return false;

			string prefabId = reader.ReadString();
			int orientation = reader.ReadInt32();
			string facadeId = reader.ReadString();
			if (string.IsNullOrEmpty(prefabId) || prefabId.Length > MaxStringLength
				|| facadeId.Length > MaxStringLength)
				return false;

			int materialCount = ReadCount(reader, MaxMaterialCount);
			if (materialCount < 0)
				return false;

			var materials = new List<string>(materialCount);
			for (int i = 0; i < materialCount; i++)
			{
				string material = reader.ReadString();
				if (material.Length > MaxStringLength)
					return false;
				materials.Add(material);
			}

			var result = new BuildingLifecycleRecord
			{
				WorldId = worldId,
				Cell = cell,
				Layer = layer,
				Phase = phase,
				PrefabId = prefabId,
				Orientation = orientation,
				FacadeId = string.IsNullOrEmpty(facadeId) ? "DEFAULT_FACADE" : facadeId,
				MaterialTags = materials,
				HasPriority = reader.ReadBoolean(),
				PriorityClass = reader.ReadInt32(),
				PriorityValue = reader.ReadInt32(),
				IsReplacement = reader.ReadBoolean(),
				Temperature = reader.ReadSingle(),
				WorkTimeRemaining = reader.ReadSingle(),
				WorkTimeTotal = reader.ReadSingle(),
				UtilityConnections = reader.ReadInt32(),
				CreationTime = reader.ReadSingle(),
				IsMarkedForDeconstruction = reader.ReadBoolean(),
				AllowDeconstruction = reader.ReadBoolean(),
			};

			if (float.IsNaN(result.Temperature) || float.IsInfinity(result.Temperature))
				return false;
			if (float.IsNaN(result.WorkTimeRemaining) || float.IsInfinity(result.WorkTimeRemaining))
				return false;
			if (float.IsNaN(result.WorkTimeTotal) || float.IsInfinity(result.WorkTimeTotal))
				return false;
			if (float.IsNaN(result.CreationTime) || float.IsInfinity(result.CreationTime))
				return false;

			record = result;
			return true;
		}

		private static bool IsPlausibleBlob(byte[] data)
		{
			return data != null && data.Length > 0 && data.Length <= MaxBlobBytes;
		}

		private static bool IsValidKey(int worldId, int cell, int layer)
		{
			return worldId >= 0 && cell >= 0 && layer >= 0 && layer < 64;
		}

		private static int ReadCount(BinaryReader reader, int max)
		{
			int count = reader.ReadInt32();
			if (count < 0 || count > max)
				return -1;
			return count;
		}

		private static float SanitizeFloat(float value, float fallback)
		{
			if (float.IsNaN(value) || float.IsInfinity(value))
				return fallback;
			return value;
		}

		private static int CompareKeys(BuildingLifecycleRecord a, BuildingLifecycleRecord b)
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
			return a.Layer.CompareTo(b.Layer);
		}
	}
}
