using System;
using System.Collections.Generic;
using ONI_Together.DebugTools;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.OxyRecon
{
	internal struct ReconciliationEvent
	{
		public float Time;
		public bool IsHost;
		public string Category;
		public string Detail;
		public bool IsError;
		public bool HasChunk;
		public ReconChunkKey Chunk;
		public int Records;
		public int Bytes;
		public float DurationMs;
	}

	internal sealed class ReconciliationEngineDiagnostics
	{
		private const int MaxRecentEvents = 64;
		public const int HistorySize = 120;

		private readonly List<ReconciliationEvent> _events = new List<ReconciliationEvent>(MaxRecentEvents);
		private readonly float[] _snapshotApplyHistory = new float[HistorySize];
		private readonly float[] _reconcileHistory = new float[HistorySize];
		private readonly float[] _localRefreshHistory = new float[HistorySize];
		private ReconChunkKey _lastChurnChunk;
		private float _lastChurnTime = -10f;
		private int _churnStreak;
		private float _lastChurnLogTime = -10f;

		public float[] SnapshotApplyHistory => _snapshotApplyHistory;
		public float[] ReconcileHistory => _reconcileHistory;
		public float[] LocalRefreshHistory => _localRefreshHistory;

		public string DomainName { get; }

		public int HostRecordCount;
		public int HostWorldCount;
		public int HostRegionCount;
		public int HostChunkCount;
		public int HostRevision;
		public int HostManifestRevision;
		public int HostSweepCount;
		public int HostLastSweepRecords;
		public float HostLastSweepMs;
		public float HostMaxSweepMs;
		public int HostUpsertCount;
		public int HostRemoveCount;

		public int WorldManifestPublishes;
		public int WorldManifestBytes;
		public float HostWorldManifestLastMs;
		public float HostWorldManifestMaxMs;
		public int RegionManifestsSent;
		public int RegionManifestBytes;
		public float HostRegionManifestLastMs;
		public float HostRegionManifestMaxMs;
		public int ChunkManifestsSent;
		public int ChunkManifestBytes;
		public float HostChunkManifestLastMs;
		public float HostChunkManifestMaxMs;
		public int SnapshotsSent;
		public int SnapshotPartsSent;
		public int SnapshotRecordsSent;
		public int SnapshotBytesSent;
		public float SnapshotSendLastMs;
		public float SnapshotSendMaxMs;

		public int LocalRecordCount;
		public int LocalWorldCount;
		public int LocalRegionCount;
		public int LocalChunkCount;
		public int ClientAppliedRevision;
		public int LocalRefreshCount;
		public float LocalRefreshLastMs;
		public float LocalRefreshMaxMs;
		public int WorldManifestsProcessed;
		public int LastWorldMismatches;
		public float WorldManifestLastMs;
		public float WorldManifestMaxMs;
		public int RegionBatchesReceived;
		public int LastRegionMismatches;
		public int PendingRegionAccumulators;
		public float RegionManifestLastMs;
		public float RegionManifestMaxMs;
		public int ChunkBatchesReceived;
		public int LastChunkMismatches;
		public float ChunkManifestLastMs;
		public float ChunkManifestMaxMs;
		public int SnapshotPartsReceived;
		public int SnapshotPartsBytes;
		public int PendingSnapshotAccumulators;
		public int SnapshotsApplied;
		public int SnapshotStaleSkipped;
		public int SnapshotSkippedUnchanged;
		public int SnapshotSkippedFog;
		public int SuppressedChunkCount;
		public int FogRevealRequests;
		public int SnapshotRecordsApplied;
		public float SnapshotApplyLastMs;
		public float SnapshotApplyMaxMs;
		public int RequestsWorldManifest;
		public int RequestsRegionManifest;
		public int RequestsChunkManifest;
		public int RequestsChunkSnapshot;
		public int ReconcileCount;
		public int ReconcileRemoved;
		public int ReconcileSpawned;
		public int ReconcileUpdated;
		public float ReconcileLastMs;
		public float ReconcileMaxMs;
		public int MalformedCount;
		public int ErrorCount;

		public int EventCount => _events.Count;

		public ReconciliationEngineDiagnostics(string domainName)
		{
			DomainName = domainName ?? string.Empty;
		}

		public void Reset()
		{
			HostRecordCount = 0;
			HostWorldCount = 0;
			HostRegionCount = 0;
			HostChunkCount = 0;
			HostRevision = 0;
			HostManifestRevision = 0;
			HostSweepCount = 0;
			HostLastSweepRecords = 0;
			HostLastSweepMs = 0f;
			HostMaxSweepMs = 0f;
			HostUpsertCount = 0;
			HostRemoveCount = 0;

			WorldManifestPublishes = 0;
			WorldManifestBytes = 0;
			HostWorldManifestLastMs = 0f;
			HostWorldManifestMaxMs = 0f;
			RegionManifestsSent = 0;
			RegionManifestBytes = 0;
			HostRegionManifestLastMs = 0f;
			HostRegionManifestMaxMs = 0f;
			ChunkManifestsSent = 0;
			ChunkManifestBytes = 0;
			HostChunkManifestLastMs = 0f;
			HostChunkManifestMaxMs = 0f;
			SnapshotsSent = 0;
			SnapshotPartsSent = 0;
			SnapshotRecordsSent = 0;
			SnapshotBytesSent = 0;
			SnapshotSendLastMs = 0f;
			SnapshotSendMaxMs = 0f;

			LocalRecordCount = 0;
			LocalWorldCount = 0;
			LocalRegionCount = 0;
			LocalChunkCount = 0;
			ClientAppliedRevision = -1;
			LocalRefreshCount = 0;
			LocalRefreshLastMs = 0f;
			LocalRefreshMaxMs = 0f;
			WorldManifestsProcessed = 0;
			LastWorldMismatches = 0;
			WorldManifestLastMs = 0f;
			WorldManifestMaxMs = 0f;
			RegionBatchesReceived = 0;
			LastRegionMismatches = 0;
			PendingRegionAccumulators = 0;
			RegionManifestLastMs = 0f;
			RegionManifestMaxMs = 0f;
			ChunkBatchesReceived = 0;
			LastChunkMismatches = 0;
			ChunkManifestLastMs = 0f;
			ChunkManifestMaxMs = 0f;
			SnapshotPartsReceived = 0;
			SnapshotPartsBytes = 0;
			PendingSnapshotAccumulators = 0;
			SnapshotsApplied = 0;
			SnapshotStaleSkipped = 0;
			SnapshotSkippedUnchanged = 0;
			SnapshotSkippedFog = 0;
			SuppressedChunkCount = 0;
			FogRevealRequests = 0;
			SnapshotRecordsApplied = 0;
			SnapshotApplyLastMs = 0f;
			SnapshotApplyMaxMs = 0f;
			RequestsWorldManifest = 0;
			RequestsRegionManifest = 0;
			RequestsChunkManifest = 0;
			RequestsChunkSnapshot = 0;
			ReconcileCount = 0;
			ReconcileRemoved = 0;
			ReconcileSpawned = 0;
			ReconcileUpdated = 0;
			ReconcileLastMs = 0f;
			ReconcileMaxMs = 0f;
			MalformedCount = 0;
			ErrorCount = 0;
			_lastChurnChunk = default;
			_lastChurnTime = -10f;
			_churnStreak = 0;
			_lastChurnLogTime = -10f;
			_events.Clear();
			Array.Clear(_snapshotApplyHistory, 0, _snapshotApplyHistory.Length);
			Array.Clear(_reconcileHistory, 0, _reconcileHistory.Length);
			Array.Clear(_localRefreshHistory, 0, _localRefreshHistory.Length);
		}

		private static void PushHistory(float[] history, float value)
		{
			if (history == null || history.Length == 0)
				return;
			Array.Copy(history, 1, history, 0, history.Length - 1);
			history[history.Length - 1] = value;
		}

		public void ClearEvents()
		{
			_events.Clear();
		}

		public List<ReconciliationEvent> GetRecentEvents()
		{
			var copy = new List<ReconciliationEvent>(_events.Count);
			for (int i = _events.Count - 1; i >= 0; i--)
				copy.Add(_events[i]);
			return copy;
		}

		private void AddEvent(bool isHost, string category, string detail,
			bool isError = false, bool hasChunk = false, ReconChunkKey chunk = default,
			int records = 0, int bytes = 0, float durationMs = 0f)
		{
			if (_events.Count >= MaxRecentEvents)
				_events.RemoveAt(0);
			_events.Add(new ReconciliationEvent
			{
				Time = Time.unscaledTime,
				IsHost = isHost,
				Category = category,
				Detail = detail,
				IsError = isError,
				HasChunk = hasChunk,
				Chunk = chunk,
				Records = records,
				Bytes = bytes,
				DurationMs = durationMs,
			});
		}

		private static void RecordDurationM(ref float last, ref float max, float ms)
		{
			last = ms;
			if (ms > max)
				max = ms;
		}

		public void RecordHostCounts(int records, int worlds, int regions, int chunks, int revision, int manifestRevision)
		{
			HostRecordCount = records;
			HostWorldCount = worlds;
			HostRegionCount = regions;
			HostChunkCount = chunks;
			HostRevision = revision;
			HostManifestRevision = manifestRevision;
		}

		public void RecordLocalCounts(int records, int worlds, int regions, int chunks, int appliedRevision)
		{
			LocalRecordCount = records;
			LocalWorldCount = worlds;
			LocalRegionCount = regions;
			LocalChunkCount = chunks;
			ClientAppliedRevision = appliedRevision;
		}

		public void RecordRevisions(int hostRevision, int manifestRevision, int appliedRevision)
		{
			HostRevision = hostRevision;
			HostManifestRevision = manifestRevision;
			ClientAppliedRevision = appliedRevision;
		}

		public void SetPendingAccumulators(int regions, int snapshots)
		{
			PendingRegionAccumulators = regions;
			PendingSnapshotAccumulators = snapshots;
		}

		public void RecordHostUpsert()
		{
			HostUpsertCount++;
		}

		public void RecordHostRemove()
		{
			HostRemoveCount++;
		}

		public void RecordHostSweep(int records, float ms)
		{
			HostSweepCount++;
			HostLastSweepRecords = records;
			RecordDurationM(ref HostLastSweepMs, ref HostMaxSweepMs, ms);
			AddEvent(isHost: true, category: "Sweep", detail: $"scanned={records}", records: records, durationMs: ms);
		}

		public void RecordWorldManifestPublished(int bytes, float ms)
		{
			WorldManifestPublishes++;
			WorldManifestBytes += bytes;
			RecordDurationM(ref HostWorldManifestLastMs, ref HostWorldManifestMaxMs, ms);
			AddEvent(isHost: true, category: "WorldManifest", detail: "published", bytes: bytes, durationMs: ms);
		}

		public void RecordRegionManifestsSent(int parts, int bytes, float ms)
		{
			if (parts <= 0)
				return;
			RegionManifestsSent += parts;
			RegionManifestBytes += bytes;
			RecordDurationM(ref HostRegionManifestLastMs, ref HostRegionManifestMaxMs, ms);
			AddEvent(isHost: true, category: "RegionManifest", detail: $"parts={parts}", bytes: bytes, durationMs: ms);
		}

		public void RecordChunkManifestsSent(int parts, int bytes, float ms)
		{
			if (parts <= 0)
				return;
			ChunkManifestsSent += parts;
			ChunkManifestBytes += bytes;
			RecordDurationM(ref HostChunkManifestLastMs, ref HostChunkManifestMaxMs, ms);
			AddEvent(isHost: true, category: "ChunkManifest", detail: $"parts={parts}", bytes: bytes, durationMs: ms);
		}

		public void RecordSnapshotsSent(ReconChunkKey chunk, int parts, int records, int bytes, float ms)
		{
			SnapshotsSent++;
			SnapshotPartsSent += parts;
			SnapshotRecordsSent += records;
			SnapshotBytesSent += bytes;
			RecordDurationM(ref SnapshotSendLastMs, ref SnapshotSendMaxMs, ms);
			AddEvent(isHost: true, category: "SnapshotSent", detail: $"parts={parts}",
				hasChunk: true, chunk: chunk, records: records, bytes: bytes, durationMs: ms);
		}

		public void RecordLocalRefresh(int records, int worlds, int regions, int chunks, float ms)
		{
			LocalRefreshCount++;
			LocalRecordCount = records;
			LocalWorldCount = worlds;
			LocalRegionCount = regions;
			LocalChunkCount = chunks;
			RecordDurationM(ref LocalRefreshLastMs, ref LocalRefreshMaxMs, ms);
			PushHistory(_localRefreshHistory, ms);
		}

		public void RecordWorldManifestProcessed(int mismatches, float ms)
		{
			WorldManifestsProcessed++;
			LastWorldMismatches = mismatches;
			RecordDurationM(ref WorldManifestLastMs, ref WorldManifestMaxMs, ms);
			AddEvent(isHost: false, category: "WorldManifest", detail: $"mismatchedWorlds={mismatches}",
				records: mismatches, durationMs: ms);
		}

		public void RecordRegionBatchReceived(int mismatches, float ms)
		{
			RegionBatchesReceived++;
			LastRegionMismatches = mismatches;
			RecordDurationM(ref RegionManifestLastMs, ref RegionManifestMaxMs, ms);
			AddEvent(isHost: false, category: "RegionManifest", detail: $"mismatchedRegions={mismatches}",
				records: mismatches, durationMs: ms);
		}

		public void RecordChunkBatchReceived(int mismatches, float ms)
		{
			ChunkBatchesReceived++;
			LastChunkMismatches = mismatches;
			RecordDurationM(ref ChunkManifestLastMs, ref ChunkManifestMaxMs, ms);
			AddEvent(isHost: false, category: "ChunkManifest", detail: $"mismatchedChunks={mismatches}",
				records: mismatches, durationMs: ms);
		}

		public void RecordSnapshotPartReceived(int bytes)
		{
			SnapshotPartsReceived++;
			SnapshotPartsBytes += bytes;
		}

		public void RecordSnapshotStaleSkipped(ReconChunkKey chunk, int revision)
		{
			SnapshotStaleSkipped++;
			AddEvent(isHost: false, category: "SnapshotStale", detail: $"revision={revision}",
				hasChunk: true, chunk: chunk, durationMs: 0f);
		}

		public void RecordSnapshotSkippedUnchanged(ReconChunkKey chunk, int records)
		{
			SnapshotSkippedUnchanged++;
		}

		public void RecordSnapshotSkippedFog(ReconChunkKey chunk)
		{
			SnapshotSkippedFog++;
		}

		public void SetSuppressedChunkCount(int count)
		{
			SuppressedChunkCount = count;
		}

		public void RecordFogRevealRequests(int count)
		{
			if (count <= 0)
				return;
			FogRevealRequests += count;
			AddEvent(isHost: false, category: "FogReveal", detail: $"chunks={count}",
				records: count);
		}

		public void RecordSnapshotApplied(ReconChunkKey chunk, int records, int bytes, float ms)
		{
			SnapshotsApplied++;
			SnapshotRecordsApplied += records;
			RecordDurationM(ref SnapshotApplyLastMs, ref SnapshotApplyMaxMs, ms);
			PushHistory(_snapshotApplyHistory, ms);
			AddEvent(isHost: false, category: "SnapshotApplied", detail: "applied",
				hasChunk: true, chunk: chunk, records: records, bytes: bytes, durationMs: ms);
		}

		public void RecordReconcile(ReconChunkKey chunk, int expected, int removed, int spawned, int updated, float ms)
		{
			ReconcileCount++;
			ReconcileRemoved += removed;
			ReconcileSpawned += spawned;
			ReconcileUpdated += updated;
			RecordDurationM(ref ReconcileLastMs, ref ReconcileMaxMs, ms);
			PushHistory(_reconcileHistory, ms);
			AddEvent(isHost: false, category: "Reconcile",
				detail: $"exp={expected} rem={removed} spawn={spawned} upd={updated}",
				hasChunk: true, chunk: chunk, records: expected, durationMs: ms);
			if (removed > 0 || spawned > 0)
				TrackChurn(chunk, removed, spawned);
		}

		private void TrackChurn(ReconChunkKey chunk, int removed, int spawned)
		{
			float now = Time.unscaledTime;
			if (_churnStreak > 0 && chunk == _lastChurnChunk && now - _lastChurnTime < 5f)
				_churnStreak++;
			else
			{
				_lastChurnChunk = chunk;
				_churnStreak = 1;
			}
			_lastChurnTime = now;
			if (_churnStreak < 3 || now - _lastChurnLogTime < 30f)
				return;
			_lastChurnLogTime = now;
			DebugConsole.LogWarning($"[OxyRecon] {DomainName} repeatedly reconciling chunk {chunk.WorldId}:{chunk.ChunkX},{chunk.ChunkY} (removed={removed}, spawned={spawned}, streak={_churnStreak})");
		}

		public void RecordWorldManifestRequest()
		{
			RequestsWorldManifest++;
		}

		public void RecordRegionManifestRequest()
		{
			RequestsRegionManifest++;
		}

		public void RecordChunkManifestRequest()
		{
			RequestsChunkManifest++;
		}

		public void RecordChunkSnapshotRequest()
		{
			RequestsChunkSnapshot++;
		}

		public void RecordMalformed(string detail)
		{
			MalformedCount++;
			ErrorCount++;
			AddEvent(isHost: false, category: "Malformed", detail: detail, isError: true);
		}

		public void RecordError(string detail)
		{
			ErrorCount++;
			AddEvent(isHost: false, category: "Error", detail: detail, isError: true);
		}
	}

	internal static class ReconciliationDiagnostics
	{
		private static readonly Dictionary<string, ReconciliationEngineDiagnostics> _engines =
			new Dictionary<string, ReconciliationEngineDiagnostics>();

		public static int Count => _engines.Count;

		public static ReconciliationEngineDiagnostics GetOrCreate(string domainName)
		{
			if (string.IsNullOrEmpty(domainName))
				domainName = "Unknown";
			if (!_engines.TryGetValue(domainName, out var diagnostics))
			{
				diagnostics = new ReconciliationEngineDiagnostics(domainName);
				_engines[domainName] = diagnostics;
			}
			return diagnostics;
		}

		public static List<ReconciliationEngineDiagnostics> GetAll()
		{
			var list = new List<ReconciliationEngineDiagnostics>(_engines.Values);
			list.Sort((a, b) => string.CompareOrdinal(a.DomainName, b.DomainName));
			return list;
		}

		public static void ResetAll()
		{
			foreach (var diagnostics in _engines.Values)
				diagnostics.Reset();
		}

		public static void ClearEventsAll()
		{
			foreach (var diagnostics in _engines.Values)
				diagnostics.ClearEvents();
		}

		internal static void Unregister(string domainName)
		{
			if (!string.IsNullOrEmpty(domainName))
				_engines.Remove(domainName);
		}
	}
}
