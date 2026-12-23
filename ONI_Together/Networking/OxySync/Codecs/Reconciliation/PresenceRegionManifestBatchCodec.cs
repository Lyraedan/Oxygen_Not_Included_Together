using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Shared.OxySync;

namespace ONI_Together.Networking.OxySync.Codecs.Reconciliation
{
	internal sealed class PresenceRegionManifestBatchCodec : ICodec<PresenceRegionManifestBatch>
	{
		public static readonly PresenceRegionManifestBatchCodec Instance = new PresenceRegionManifestBatchCodec();

		private const byte CurrentVersion = 1;

		public byte[] Encode(PresenceRegionManifestBatch batch)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
			writer.Write(CurrentVersion);
			writer.Write(batch?.Revision ?? 0);
			var worlds = batch?.Worlds ?? new List<PresenceRegionManifestEntry>();
			int worldCount = Math.Min(worlds.Count, PresenceCodecFormat.MaxWorlds);
			writer.Write(worldCount);
			for (int i = 0; i < worldCount; i++)
			{
				var world = worlds[i] ?? new PresenceRegionManifestEntry();
				writer.Write(world.WorldId);
				writer.Write(world.PartIndex);
				writer.Write(world.TotalParts < 1 ? 1 : world.TotalParts);
				int regionCount = Math.Min(world.Regions?.Count ?? 0, PresenceCodecFormat.MaxRegionsPerWorld);
				writer.Write(regionCount);
				for (int j = 0; j < regionCount; j++)
				{
					var region = world.Regions[j];
					writer.Write(region.RegionX);
					writer.Write(region.RegionY);
					writer.Write(region.Hash);
				}
			}
			return stream.ToArray();
		}

		public bool TryDecode(byte[] data, out PresenceRegionManifestBatch batch)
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
				int worldCount = PresenceCodecFormat.ReadCount(reader, PresenceCodecFormat.MaxWorlds);
				if (revision < 0 || worldCount < 0)
					return false;
				var result = new PresenceRegionManifestBatch { Revision = revision };
				for (int i = 0; i < worldCount; i++)
				{
					var world = new PresenceRegionManifestEntry { WorldId = reader.ReadInt32() };
					world.PartIndex = reader.ReadInt32();
					world.TotalParts = reader.ReadInt32();
					if (world.PartIndex < 0 || world.TotalParts < 1 || world.PartIndex >= world.TotalParts)
						return false;
					int regionCount = PresenceCodecFormat.ReadCount(reader, PresenceCodecFormat.MaxRegionsPerWorld);
					if (regionCount < 0)
						return false;
					for (int j = 0; j < regionCount; j++)
					{
						world.Regions.Add(new PresenceRegionEntry
						{
							RegionX = reader.ReadByte(),
							RegionY = reader.ReadByte(),
							Hash = reader.ReadUInt64(),
						});
					}
					result.Worlds.Add(world);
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
