using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Codecs.Building
{
	internal static class BuildingLifecycleFieldFormat
	{
		internal const int MaxEntryCount = 100000;
		internal const int MaxMaterialCount = 64;
		internal const int MaxStringLength = 512;
		internal const int MaxBlobBytes = 8 * 1024 * 1024;

		public static bool IsPlausibleBlob(byte[] data)
		{
			return data != null && data.Length > 0 && data.Length <= MaxBlobBytes;
		}

		public static bool IsValidKey(int worldId, int cell, int layer)
		{
			return worldId >= 0 && cell >= 0 && layer >= 0 && layer < 64;
		}

		public static int ReadCount(BinaryReader reader, int max)
		{
			int count = reader.ReadInt32();
			if (count < 0 || count > max)
				return -1;
			return count;
		}

		public static float SanitizeFloat(float value, float fallback)
		{
			if (float.IsNaN(value) || float.IsInfinity(value))
				return fallback;
			return value;
		}

		public static int CompareKeys(BuildingLifecycleRecord a, BuildingLifecycleRecord b)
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

		public static void WriteRecord(BinaryWriter writer, BuildingLifecycleRecord record)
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
			writer.Write(record.HasOwner);
			writer.Write(record.OwnerId);
			writer.Write(record.OwnerColor.r);
			writer.Write(record.OwnerColor.g);
			writer.Write(record.OwnerColor.b);
			writer.Write(record.OwnerColor.a);
		}

		public static bool TryReadRecord(BinaryReader reader, out BuildingLifecycleRecord record)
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
				HasOwner = reader.ReadBoolean(),
				OwnerId = reader.ReadUInt64(),
				OwnerColor = new Color(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
			};

			if (float.IsNaN(result.Temperature) || float.IsInfinity(result.Temperature))
				return false;
			if (float.IsNaN(result.WorkTimeRemaining) || float.IsInfinity(result.WorkTimeRemaining))
				return false;
			if (float.IsNaN(result.WorkTimeTotal) || float.IsInfinity(result.WorkTimeTotal))
				return false;
			if (float.IsNaN(result.CreationTime) || float.IsInfinity(result.CreationTime))
				return false;
			if (float.IsNaN(result.OwnerColor.r) || float.IsInfinity(result.OwnerColor.r)
				|| float.IsNaN(result.OwnerColor.g) || float.IsInfinity(result.OwnerColor.g)
				|| float.IsNaN(result.OwnerColor.b) || float.IsInfinity(result.OwnerColor.b)
				|| float.IsNaN(result.OwnerColor.a) || float.IsInfinity(result.OwnerColor.a))
				return false;

			record = result;
			return true;
		}

		public static void WriteOp(BinaryWriter writer, BuildingLifecycleOp op)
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

		public static bool TryReadOp(BinaryReader reader, out BuildingLifecycleOp op)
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
	}
}
