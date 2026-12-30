using System.IO;
using System.Text;
using Shared.OxySync;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Codecs.Navigation
{
	internal static class NavigatorSyncStateKind
	{
		internal const byte Stopped = 0;
		internal const byte Moving = 1;
		internal const byte Paused = 2;
	}

	internal struct NavigatorStateData
	{
		public int NetId;
		public int Revision;
		public byte State;
		public byte NavType;
		public byte Facing;
		public int SceneLayer;
		public int WorldId;
		public int Cell;
		public Vector3 Position;
		public Vector3 TransitionStartPosition;
		public Vector3 TargetPosition;
		public bool HasTransition;
		public bool IsLooping;
		public int TransitionX;
		public int TransitionY;
		public byte StartNavType;
		public byte EndNavType;
		public int PreAnimHash;
		public int AnimHash;
		public float Speed;
		public float AnimSpeed;
		public long StartHostTimeMs;
		public long AnchorHostTimeMs;
	}

	internal static class NavigatorStateCodec
	{
		private const byte Version = 1;
		private const int MaxRecordCount = 256;

		internal static byte[] EncodeState(in NavigatorStateData state)
		{
			using var _ = Profiler.Scope();
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
			writer.Write(Version);
			WriteRecord(writer, state);
			return stream.ToArray();
		}

		internal static bool TryDecodeState(byte[] blob, out NavigatorStateData state)
		{
			using var _ = Profiler.Scope();
			state = default;
			if (blob == null || blob.Length < 2)
				return false;

			try
			{
				using var stream = new MemoryStream(blob, false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);
				if (reader.ReadByte() != Version)
					return false;
				return TryReadRecord(reader, out state);
			}
			catch (System.Exception)
			{
				state = default;
				return false;
			}
		}

		internal static byte[] EncodeRecordList(System.Collections.Generic.List<NavigatorStateData> records)
		{
			using var _ = Profiler.Scope();
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
			writer.Write(Version);
			int count = records != null ? Mathf.Min(records.Count, MaxRecordCount) : 0;
			writer.Write((ushort)count);
			for (int i = 0; i < count; i++)
				WriteRecord(writer, records[i]);
			return stream.ToArray();
		}

		internal static bool TryDecodeRecordList(byte[] blob, out System.Collections.Generic.List<NavigatorStateData> records)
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
				if (count < 0 || count > MaxRecordCount)
					return false;
				var result = new System.Collections.Generic.List<NavigatorStateData>(count);
				for (int i = 0; i < count; i++)
				{
					if (!TryReadRecord(reader, out var record))
					{
						records = null;
						return false;
					}
					result.Add(record);
				}
				records = result;
				return true;
			}
			catch (System.Exception)
			{
				records = null;
				return false;
			}
		}

		private static void WriteRecord(BinaryWriter writer, in NavigatorStateData state)
		{
			writer.Write(state.NetId);
			writer.Write(state.Revision);
			writer.Write(state.State);
			writer.Write(state.NavType);
			writer.Write(state.Facing);
			writer.Write(state.SceneLayer);
			writer.Write(state.WorldId);
			writer.Write(state.Cell);
			writer.Write(state.Position.x);
			writer.Write(state.Position.y);
			writer.Write(state.Position.z);
			writer.Write(state.TransitionStartPosition.x);
			writer.Write(state.TransitionStartPosition.y);
			writer.Write(state.TransitionStartPosition.z);
			writer.Write(state.TargetPosition.x);
			writer.Write(state.TargetPosition.y);
			writer.Write(state.TargetPosition.z);
			writer.Write(state.HasTransition);
			writer.Write(state.IsLooping);
			writer.Write(state.TransitionX);
			writer.Write(state.TransitionY);
			writer.Write(state.StartNavType);
			writer.Write(state.EndNavType);
			writer.Write(state.PreAnimHash);
			writer.Write(state.AnimHash);
			writer.Write(state.Speed);
			writer.Write(state.AnimSpeed);
			writer.Write(state.StartHostTimeMs);
			writer.Write(state.AnchorHostTimeMs);
		}

		private static bool TryReadRecord(BinaryReader reader, out NavigatorStateData state)
		{
			state = default;
			try
			{
				state.NetId = reader.ReadInt32();
				state.Revision = reader.ReadInt32();
				state.State = reader.ReadByte();
				state.NavType = reader.ReadByte();
				state.Facing = reader.ReadByte();
				state.SceneLayer = reader.ReadInt32();
				state.WorldId = reader.ReadInt32();
				state.Cell = reader.ReadInt32();
				state.Position = ReadVector(reader);
				state.TransitionStartPosition = ReadVector(reader);
				state.TargetPosition = ReadVector(reader);
				state.HasTransition = reader.ReadBoolean();
				state.IsLooping = reader.ReadBoolean();
				state.TransitionX = reader.ReadInt32();
				state.TransitionY = reader.ReadInt32();
				state.StartNavType = reader.ReadByte();
				state.EndNavType = reader.ReadByte();
				state.PreAnimHash = reader.ReadInt32();
				state.AnimHash = reader.ReadInt32();
				state.Speed = reader.ReadSingle();
				state.AnimSpeed = reader.ReadSingle();
				state.StartHostTimeMs = reader.ReadInt64();
				state.AnchorHostTimeMs = reader.ReadInt64();
			}
			catch (EndOfStreamException)
			{
				state = default;
				return false;
			}

			if (state.State > NavigatorSyncStateKind.Paused
				|| state.Revision < 0
				|| state.WorldId < 0
				|| !IsFinite(state.Position.x) || !IsFinite(state.Position.y) || !IsFinite(state.Position.z)
				|| !IsFinite(state.TransitionStartPosition.x) || !IsFinite(state.TransitionStartPosition.y) || !IsFinite(state.TransitionStartPosition.z)
				|| !IsFinite(state.TargetPosition.x) || !IsFinite(state.TargetPosition.y) || !IsFinite(state.TargetPosition.z)
				|| !IsFinite(state.Speed) || !IsFinite(state.AnimSpeed))
			{
				state = default;
				return false;
			}
			return true;
		}

		private static Vector3 ReadVector(BinaryReader reader)
		{
			return new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
		}

		private static bool IsFinite(float value)
		{
			return !float.IsNaN(value) && !float.IsInfinity(value);
		}
	}

	internal sealed class NavigatorReconRecordListCodec : ICodec<System.Collections.Generic.List<NavigatorStateData>>
	{
		internal static readonly NavigatorReconRecordListCodec Instance = new NavigatorReconRecordListCodec();

		public byte[] Encode(System.Collections.Generic.List<NavigatorStateData> records)
		{
			return NavigatorStateCodec.EncodeRecordList(records);
		}

		public bool TryDecode(byte[] blob, out System.Collections.Generic.List<NavigatorStateData> records)
		{
			return NavigatorStateCodec.TryDecodeRecordList(blob, out records);
		}
	}
}
