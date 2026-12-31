using System;
using System.Collections.Generic;

namespace ONI_Together.Networking.OxySync.OxyRecon
{
	internal enum ReconInspectLevel
	{
		None,
		World,
		Region,
		Chunk,
	}

	internal enum ReconInspectState
	{
		Unknown,
		ManifestMismatch,
		NeedsReconciliation,
		SnapshotRequested,
		ReceivingSnapshot,
		Applying,
		Confirming,
		InSync,
		FogSuppressed,
		Stalled,
		Error,
	}

	internal struct ReconHashLevelInspection
	{
		public bool ExpectedKnown;
		public ulong ExpectedHash;
		public float ExpectedAt;
		public int ExpectedRevision;
		public bool LocalKnown;
		public ulong LocalHash;
		public int LocalRecords;
		public bool HostKnown;
		public ulong HostHash;
		public int HostRecords;
	}

	internal struct ReconChunkInspection
	{
		public ReconChunkKey Chunk;
		public ReconInspectState State;
		public ReconInspectLevel EvidenceLevel;
		public ReconHashLevelInspection World;
		public ReconHashLevelInspection Region;
		public ReconHashLevelInspection ChunkLevel;
		public int SnapshotPartsReceived;
		public float SnapshotLastPartAt;
		public float RequestedAt;
		public float SettledAt;
		public float LastErrorAt;
		public string LastError;
		public bool HostSnapshotKnown;
		public ulong HostSnapshotRecipient;
		public float HostSnapshotAt;
		public int HostSnapshotParts;
		public int HostSnapshotRecords;
		public int HostSnapshotRevision;
	}

	internal interface IReconciliationInspectionSource
	{
		string DomainName { get; }
		ReconChunkInspection Inspect(ReconChunkKey chunk);
	}

	internal static class ReconciliationInspectionRegistry
	{
		private static readonly Dictionary<string, IReconciliationInspectionSource> _sources =
			new Dictionary<string, IReconciliationInspectionSource>();

		public static void Register(IReconciliationInspectionSource source)
		{
			if (source == null || string.IsNullOrEmpty(source.DomainName))
				return;
			_sources[source.DomainName] = source;
		}

		public static void Unregister(string domainName)
		{
			if (!string.IsNullOrEmpty(domainName))
				_sources.Remove(domainName);
		}

		public static List<IReconciliationInspectionSource> GetAll()
		{
			var list = new List<IReconciliationInspectionSource>(_sources.Values);
			list.Sort((a, b) => string.CompareOrdinal(a.DomainName, b.DomainName));
			return list;
		}
	}
}
