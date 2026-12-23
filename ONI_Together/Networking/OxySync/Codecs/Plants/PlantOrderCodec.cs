using System;
using System.IO;
using System.Text;
using Shared.OxySync;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Codecs.Plants
{
	internal sealed class PlantOrderCodec : ICodec<PlantOrderData>
	{
		public static readonly PlantOrderCodec Instance = new PlantOrderCodec();

		private const byte Version = 1;
		private const int MaxTagLength = 256;

		public byte[] Encode(PlantOrderData value)
		{
			using var _ = Profiler.Scope();
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			writer.Write(Version);
			writer.Write(value.EntityTag ?? string.Empty);
			writer.Write(value.AdditionalFilterTag ?? string.Empty);
			return stream.ToArray();
		}

		public bool TryDecode(byte[] blob, out PlantOrderData value)
		{
			using var _ = Profiler.Scope();
			value = default;
			if (blob == null || blob.Length < 3)
				return false;

			try
			{
				using var stream = new MemoryStream(blob, false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);
				if (reader.ReadByte() != Version)
					return false;

				value.EntityTag = reader.ReadString();
				value.AdditionalFilterTag = reader.ReadString();
				if (value.EntityTag.Length > MaxTagLength || value.AdditionalFilterTag.Length > MaxTagLength)
				{
					value = default;
					return false;
				}
				return true;
			}
			catch (Exception)
			{
				value = default;
				return false;
			}
		}
	}
}
