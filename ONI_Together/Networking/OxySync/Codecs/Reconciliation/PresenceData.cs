using System.Collections.Generic;

namespace ONI_Together.Networking.OxySync.Codecs.Reconciliation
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
}
