using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Shared.OxySync;

namespace ONI_Together.Networking.OxySync.Codecs.Research
{
	internal sealed class ResearchStateCodec : ICodec<ResearchStateSnapshot>
	{
		public static readonly ResearchStateCodec Instance = new ResearchStateCodec();

		private const byte CurrentVersion = 1;
		private const int MaxEntryCount = 100000;

		public byte[] Encode(ResearchStateSnapshot snapshot)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			writer.Write(CurrentVersion);
			writer.Write(snapshot?.ActiveTechId ?? string.Empty);

			var queue = snapshot?.QueueTechIds ?? new List<string>();
			writer.Write(queue.Count);
			for (int i = 0; i < queue.Count; i++)
				writer.Write(queue[i] ?? string.Empty);

			var completed = new List<string>(snapshot?.CompletedTechIds ?? new List<string>());
			completed.Sort(StringComparer.Ordinal);
			writer.Write(completed.Count);
			for (int i = 0; i < completed.Count; i++)
				writer.Write(completed[i] ?? string.Empty);

			var poiMap = snapshot?.UnlockedPoiTechIds ?? new Dictionary<string, List<string>>();
			var poiTechIds = new List<string>(poiMap.Keys);
			poiTechIds.Sort(StringComparer.Ordinal);
			writer.Write(poiTechIds.Count);
			for (int i = 0; i < poiTechIds.Count; i++)
			{
				string techId = poiTechIds[i];
				var poiIds = new List<string>(poiMap[techId] ?? new List<string>());
				poiIds.Sort(StringComparer.Ordinal);
				writer.Write(techId ?? string.Empty);
				writer.Write(poiIds.Count);
				for (int j = 0; j < poiIds.Count; j++)
					writer.Write(poiIds[j] ?? string.Empty);
			}

			writer.Write(snapshot?.UseGlobalPointInventory ?? false);
			return stream.ToArray();
		}

		public bool TryDecode(byte[] data, out ResearchStateSnapshot snapshot)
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

				var result = new ResearchStateSnapshot
				{
					ActiveTechId = reader.ReadString(),
				};

				int queueCount = ReadCount(reader);
				if (queueCount < 0)
					return false;
				for (int i = 0; i < queueCount; i++)
					result.QueueTechIds.Add(reader.ReadString());

				int completedCount = ReadCount(reader);
				if (completedCount < 0)
					return false;
				for (int i = 0; i < completedCount; i++)
					result.CompletedTechIds.Add(reader.ReadString());

				int poiTechCount = ReadCount(reader);
				if (poiTechCount < 0)
					return false;
				for (int i = 0; i < poiTechCount; i++)
				{
					string techId = reader.ReadString();
					int poiCount = ReadCount(reader);
					if (poiCount < 0)
						return false;
					var poiIds = new List<string>(poiCount);
					for (int j = 0; j < poiCount; j++)
						poiIds.Add(reader.ReadString());
					result.UnlockedPoiTechIds[techId] = poiIds;
				}

				result.UseGlobalPointInventory = reader.ReadBoolean();

				snapshot = result;
				return true;
			}
			catch (Exception)
			{
				return false;
			}
		}

		private static int ReadCount(BinaryReader reader)
		{
			int count = reader.ReadInt32();
			return count < 0 || count > MaxEntryCount ? -1 : count;
		}
	}
}
