namespace ONI_Together.Networking.OxySync
{
	internal static class NavigatorSyncDiagnostics
	{
		internal static long MotionPublishes { get; private set; }
		internal static long MotionHeartbeats { get; private set; }
		internal static long KeyframesSent { get; private set; }
		internal static long KeyframesDeferred { get; private set; }
		internal static long KeyframesFlushed { get; private set; }
		internal static long StateRequestsSent { get; private set; }
		internal static long StateRequestsDeferred { get; private set; }
		internal static long ManifestsPublished { get; private set; }
		internal static long ManifestsDeferred { get; private set; }
		internal static long RegionManifestRequestsDeferred { get; private set; }
		internal static long ChunkManifestRequestsDeferred { get; private set; }
		internal static long ChunkSnapshotRequestsDeferred { get; private set; }
		internal static long ChunkSnapshotBatchesRequested { get; private set; }
		internal static long ChunkSnapshotChunksRequested { get; private set; }
		internal static long ChunkSnapshotChunksSent { get; private set; }
		internal static long WorldManifestRequestsSent { get; private set; }

		internal static void RecordMotionPublish(bool heartbeat)
		{
			MotionPublishes++;
			if (heartbeat)
				MotionHeartbeats++;
		}

		internal static void RecordKeyframeSent() => KeyframesSent++;
		internal static void RecordKeyframeDeferred() => KeyframesDeferred++;
		internal static void RecordKeyframeFlushed() => KeyframesFlushed++;
		internal static void RecordStateRequestSent() => StateRequestsSent++;
		internal static void RecordStateRequestDeferred() => StateRequestsDeferred++;
		internal static void RecordManifestPublished() => ManifestsPublished++;
		internal static void RecordManifestDeferred() => ManifestsDeferred++;
		internal static void RecordRegionManifestRequestDeferred() => RegionManifestRequestsDeferred++;
		internal static void RecordChunkManifestRequestDeferred() => ChunkManifestRequestsDeferred++;
		internal static void RecordChunkSnapshotRequestDeferred() => ChunkSnapshotRequestsDeferred++;
		internal static void RecordWorldManifestRequestSent() => WorldManifestRequestsSent++;

		internal static void RecordChunkSnapshotBatchRequested(int chunks)
		{
			ChunkSnapshotBatchesRequested++;
			ChunkSnapshotChunksRequested += chunks;
		}

		internal static void RecordChunkSnapshotChunksSent(int chunks)
		{
			ChunkSnapshotChunksSent += chunks;
		}

		internal static void Reset()
		{
			MotionPublishes = 0;
			MotionHeartbeats = 0;
			KeyframesSent = 0;
			KeyframesDeferred = 0;
			KeyframesFlushed = 0;
			StateRequestsSent = 0;
			StateRequestsDeferred = 0;
			ManifestsPublished = 0;
			ManifestsDeferred = 0;
			RegionManifestRequestsDeferred = 0;
			ChunkManifestRequestsDeferred = 0;
			ChunkSnapshotRequestsDeferred = 0;
			ChunkSnapshotBatchesRequested = 0;
			ChunkSnapshotChunksRequested = 0;
			ChunkSnapshotChunksSent = 0;
			WorldManifestRequestsSent = 0;
		}
	}
}
