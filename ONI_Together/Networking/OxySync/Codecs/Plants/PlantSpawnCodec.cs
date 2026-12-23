using System;
using System.IO;
using System.Text;
using Shared.OxySync;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Codecs.Plants
{
	internal sealed class PlantSpawnCodec : ICodec<PlantSpawnData>
	{
		public static readonly PlantSpawnCodec Instance = new PlantSpawnCodec();

		private const byte Version = 1;
		internal const int MaxTagLength = 256;
		internal const int MaxMutations = 16;

		public byte[] Encode(PlantSpawnData data)
		{
			using var _ = Profiler.Scope();
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			writer.Write(Version);
			WriteFields(writer, data);
			return stream.ToArray();
		}

		public bool TryDecode(byte[] blob, out PlantSpawnData data)
		{
			using var _ = Profiler.Scope();
			data = default;
			if (blob == null || blob.Length < 8)
				return false;

			try
			{
				using var stream = new MemoryStream(blob, false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);
				if (reader.ReadByte() != Version)
					return false;

				return TryReadFields(reader, out data);
			}
			catch (Exception)
			{
				data = default;
				return false;
			}
		}

		internal static void WriteFields(BinaryWriter writer, PlantSpawnData data)
		{
			writer.Write(data.PlantNetId);
			writer.Write(data.ReceptacleNetId);
			writer.Write(data.Cell);
			writer.Write(data.WorldId);
			writer.Write(data.PrefabTag ?? string.Empty);
			writer.Write(data.IsWild);
			PlantStateCodec.WriteFields(writer, data.State);

			var mutations = data.MutationIds ?? Array.Empty<string>();
			int count = Math.Min(mutations.Length, MaxMutations);
			writer.Write((byte)count);
			for (int i = 0; i < count; i++)
				writer.Write(mutations[i] ?? string.Empty);
			writer.Write(data.Analyzed);
		}

		internal static bool TryReadFields(BinaryReader reader, out PlantSpawnData data)
		{
			data = default;
			data.PlantNetId = reader.ReadInt32();
			data.ReceptacleNetId = reader.ReadInt32();
			data.Cell = reader.ReadInt32();
			data.WorldId = reader.ReadInt32();
			data.PrefabTag = reader.ReadString();
			data.IsWild = reader.ReadBoolean();
			if (!PlantStateCodec.TryReadFields(reader, out data.State))
				return false;

			int count = reader.ReadByte();
			if (count < 0 || count > MaxMutations)
				return false;

			var mutations = new string[count];
			for (int i = 0; i < count; i++)
				mutations[i] = reader.ReadString();
			data.MutationIds = mutations;
			data.Analyzed = reader.ReadBoolean();

			if (string.IsNullOrEmpty(data.PrefabTag) || data.PrefabTag.Length > MaxTagLength)
			{
				data = default;
				return false;
			}
			return true;
		}
	}
}
