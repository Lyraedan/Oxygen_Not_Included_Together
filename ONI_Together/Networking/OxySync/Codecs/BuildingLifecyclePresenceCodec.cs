using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ONI_Together.Networking.OxySync.Codecs
{
	internal struct PresenceWorldEntry
	{
		public int WorldId;
		public ulong Hash;
	}

	internal sealed class PresenceWorldManifest
	{
		public int Revision;
		public List<PresenceWorldEntry> Worlds = new List<PresenceWorldEntry>();
	}

	internal struct PresenceRegionEntry
	{
		public byte RegionX;
		public byte RegionY;
		public ulong Hash;
	}

	internal sealed class PresenceRegionManifestEntry
	{
		public int WorldId;
		public int PartIndex;
		public int TotalParts = 1;
		public List<PresenceRegionEntry> Regions = new List<PresenceRegionEntry>();
	}

	internal sealed class PresenceRegionManifestBatch
	{
		public int Revision;
		public List<PresenceRegionManifestEntry> Worlds = new List<PresenceRegionManifestEntry>();
	}

	internal struct PresenceChunkEntry
	{
		public byte LocalChunkIndex;
		public ulong Hash;
	}

	internal sealed class PresenceChunkManifestEntry
	{
		public int WorldId;
		public byte RegionX;
		public byte RegionY;
		public List<PresenceChunkEntry> Chunks = new List<PresenceChunkEntry>();
	}

	internal sealed class PresenceChunkManifestBatch
	{
		public int Revision;
		public List<PresenceChunkManifestEntry> Regions = new List<PresenceChunkManifestEntry>();
	}

	internal static class BuildingLifecyclePresenceCodec
	{
		private const byte CurrentVersion = 1;
		private const int MaxWorlds = 1024;
		private const int MaxRegionsPerWorld = 4096;
		private const int MaxChunksPerRegion = 4;
		private const int MaxBlobBytes = 1024 * 1024;

		public static byte[] EncodeWorldManifest(PresenceWorldManifest manifest)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
			writer.Write(CurrentVersion);
			writer.Write(manifest?.Revision ?? 0);
			var worlds = manifest?.Worlds ?? new List<PresenceWorldEntry>();
			worlds.Sort((a, b) => a.WorldId.CompareTo(b.WorldId));
			int count = Math.Min(worlds.Count, MaxWorlds);
			writer.Write(count);
			for (int i = 0; i < count; i++)
			{
				writer.Write(worlds[i].WorldId);
				writer.Write(worlds[i].Hash);
			}
			return stream.ToArray();
		}

		public static bool TryDecodeWorldManifest(byte[] data, out PresenceWorldManifest manifest)
		{
			manifest = null;
			if (!IsPlausible(data))
				return false;
			try
			{
				using var stream = new MemoryStream(data, false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);
				if (reader.ReadByte() != CurrentVersion)
					return false;
				int revision = reader.ReadInt32();
				int count = ReadCount(reader, MaxWorlds);
				if (revision < 0 || count < 0)
					return false;
				var result = new PresenceWorldManifest { Revision = revision };
				for (int i = 0; i < count; i++)
				{
					result.Worlds.Add(new PresenceWorldEntry
					{
						WorldId = reader.ReadInt32(),
						Hash = reader.ReadUInt64(),
					});
				}
				if (stream.Position != stream.Length)
					return false;
				manifest = result;
				return true;
			}
			catch (Exception)
			{
				manifest = null;
				return false;
			}
		}

		public static byte[] EncodeRegionManifestBatch(PresenceRegionManifestBatch batch)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
			writer.Write(CurrentVersion);
			writer.Write(batch?.Revision ?? 0);
			var worlds = batch?.Worlds ?? new List<PresenceRegionManifestEntry>();
			int worldCount = Math.Min(worlds.Count, MaxWorlds);
			writer.Write(worldCount);
			for (int i = 0; i < worldCount; i++)
			{
				var world = worlds[i] ?? new PresenceRegionManifestEntry();
				writer.Write(world.WorldId);
				writer.Write(world.PartIndex);
				writer.Write(world.TotalParts < 1 ? 1 : world.TotalParts);
				int regionCount = Math.Min(world.Regions?.Count ?? 0, MaxRegionsPerWorld);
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

		public static bool TryDecodeRegionManifestBatch(byte[] data, out PresenceRegionManifestBatch batch)
		{
			batch = null;
			if (!IsPlausible(data))
				return false;
			try
			{
				using var stream = new MemoryStream(data, false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);
				if (reader.ReadByte() != CurrentVersion)
					return false;
				int revision = reader.ReadInt32();
				int worldCount = ReadCount(reader, MaxWorlds);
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
					int regionCount = ReadCount(reader, MaxRegionsPerWorld);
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

		public static byte[] EncodeChunkManifestBatch(PresenceChunkManifestBatch batch)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
			writer.Write(CurrentVersion);
			writer.Write(batch?.Revision ?? 0);
			var regions = batch?.Regions ?? new List<PresenceChunkManifestEntry>();
			int regionCount = Math.Min(regions.Count, MaxRegionsPerWorld);
			writer.Write(regionCount);
			for (int i = 0; i < regionCount; i++)
			{
				var region = regions[i] ?? new PresenceChunkManifestEntry();
				writer.Write(region.WorldId);
				writer.Write(region.RegionX);
				writer.Write(region.RegionY);
				int chunkCount = Math.Min(region.Chunks?.Count ?? 0, MaxChunksPerRegion);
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

		public static bool TryDecodeChunkManifestBatch(byte[] data, out PresenceChunkManifestBatch batch)
		{
			batch = null;
			if (!IsPlausible(data))
				return false;
			try
			{
				using var stream = new MemoryStream(data, false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);
				if (reader.ReadByte() != CurrentVersion)
					return false;
				int revision = reader.ReadInt32();
				int regionCount = ReadCount(reader, MaxRegionsPerWorld);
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
					int chunkCount = ReadCount(reader, MaxChunksPerRegion);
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

		private static bool IsPlausible(byte[] data)
		{
			return data != null && data.Length > 0 && data.Length <= MaxBlobBytes;
		}

		private static int ReadCount(BinaryReader reader, int max)
		{
			int count = reader.ReadInt32();
			if (count < 0 || count > max)
				return -1;
			return count;
		}
	}
}
