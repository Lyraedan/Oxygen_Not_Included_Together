using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Shared.OxySync;

namespace ONI_Together.Networking.OxySync.Codecs.Reconciliation
{
	internal sealed class PresenceChunkManifestBatchCodec : ICodec<PresenceChunkManifestBatch>
	{
		public static readonly PresenceChunkManifestBatchCodec Instance = new PresenceChunkManifestBatchCodec();

		private const byte CurrentVersion = 1;

		public byte[] Encode(PresenceChunkManifestBatch batch)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
			writer.Write(CurrentVersion);
			writer.Write(batch?.Revision ?? 0);
			var regions = batch?.Regions ?? new List<PresenceChunkManifestEntry>();
			int regionCount = Math.Min(regions.Count, PresenceCodecFormat.MaxRegionsPerWorld);
			writer.Write(regionCount);
			for (int i = 0; i < regionCount; i++)
			{
				var region = regions[i] ?? new PresenceChunkManifestEntry();
				writer.Write(region.WorldId);
				writer.Write(region.RegionX);
				writer.Write(region.RegionY);
				int chunkCount = Math.Min(region.Chunks?.Count ?? 0, PresenceCodecFormat.MaxChunksPerRegion);
				writer.Write(chunkCount);
				for (int j = 0; j < chunkCount; j++)
				{
					var chunk = region.Chunks[j];
					writer.Write(chunk.LocalChunkIndex);
					writer.Write(chunk.Hash);
				}
			}
			return stream.ToArray();
		}

		public bool TryDecode(byte[] data, out PresenceChunkManifestBatch batch)
		{
			batch = null;
			if (!PresenceCodecFormat.IsPlausible(data))
				return false;
			try
			{
				using var stream = new MemoryStream(data, false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);
				if (reader.ReadByte() != CurrentVersion)
					return false;
				int revision = reader.ReadInt32();
				int regionCount = PresenceCodecFormat.ReadCount(reader, PresenceCodecFormat.MaxRegionsPerWorld);
				if (revision < 0 || regionCount < 0)
					return false;
				var result = new PresenceChunkManifestBatch { Revision = revision };
				for (int i = 0; i < regionCount; i++)
				{
					var region = new PresenceChunkManifestEntry
					{
						WorldId = reader.ReadInt32(),
						RegionX = reader.ReadByte(),
						RegionY = reader.ReadByte(),
					};
					int chunkCount = PresenceCodecFormat.ReadCount(reader, PresenceCodecFormat.MaxChunksPerRegion);
					if (chunkCount < 0)
						return false;
					for (int j = 0; j < chunkCount; j++)
					{
						region.Chunks.Add(new PresenceChunkEntry
						{
							LocalChunkIndex = reader.ReadByte(),
							Hash = reader.ReadUInt64(),
						});
					}
					result.Regions.Add(region);
				}
				if (stream.Position != stream.Length)
					return false;
				batch = result;
				return true;
			}
			catch (Exception)
			{
				batch = null;
				return false;
			}
		}
	}
}
