using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Shared.OxySync;

namespace ONI_Together.Networking.OxySync.Codecs.Research
{
	internal sealed class ResearchProgressCodec : ICodec<ResearchProgressSnapshot>
	{
		public static readonly ResearchProgressCodec Instance = new ResearchProgressCodec();

		private const byte CurrentVersion = 1;
		private const int MaxEntryCount = 100000;

		public byte[] Encode(ResearchProgressSnapshot snapshot)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			writer.Write(CurrentVersion);
			WritePoints(writer, snapshot?.GlobalPoints);

			var techProgress = snapshot?.TechProgress ?? new List<ResearchTechProgress>();
			var sorted = new List<ResearchTechProgress>(techProgress);
			sorted.Sort((a, b) => StringComparer.Ordinal.Compare(a?.TechId ?? string.Empty, b?.TechId ?? string.Empty));
			writer.Write(sorted.Count);
			for (int i = 0; i < sorted.Count; i++)
			{
				var entry = sorted[i];
				writer.Write(entry?.TechId ?? string.Empty);
				WritePoints(writer, entry?.Points);
			}

			return stream.ToArray();
		}

		public bool TryDecode(byte[] data, out ResearchProgressSnapshot snapshot)
		{
			snapshot = null;
			if (data == null || data.Length == 0)
				return false;

			try
			{
				using var stream = new MemoryStream(data, false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);

				if (reader.ReadByte() != CurrentVersion)
					return false;

				var result = new ResearchProgressSnapshot();
				if (!ReadPoints(reader, result.GlobalPoints))
					return false;

				int techCount = ReadCount(reader);
				if (techCount < 0)
					return false;
				for (int i = 0; i < techCount; i++)
				{
					var entry = new ResearchTechProgress
					{
						TechId = reader.ReadString(),
					};
					if (!ReadPoints(reader, entry.Points))
						return false;
					result.TechProgress.Add(entry);
				}

				snapshot = result;
				return true;
			}
			catch (Exception)
			{
				return false;
			}
		}

		private static void WritePoints(BinaryWriter writer, Dictionary<string, float> points)
		{
			var source = points ?? new Dictionary<string, float>();
			var keys = new List<string>(source.Keys);
			keys.Sort(StringComparer.Ordinal);
			writer.Write(keys.Count);
			for (int i = 0; i < keys.Count; i++)
			{
				writer.Write(keys[i] ?? string.Empty);
				writer.Write(source[keys[i]]);
			}
		}

		private static bool ReadPoints(BinaryReader reader, Dictionary<string, float> target)
		{
			int count = ReadCount(reader);
			if (count < 0)
				return false;
			for (int i = 0; i < count; i++)
				target[reader.ReadString()] = reader.ReadSingle();
			return true;
		}

		private static int ReadCount(BinaryReader reader)
		{
			int count = reader.ReadInt32();
			return count < 0 || count > MaxEntryCount ? -1 : count;
		}
	}
}
