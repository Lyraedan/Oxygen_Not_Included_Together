using System;
using System.Collections.Generic;
using UnityEngine;
using ONI_Together.Networking.OxySync.OxyRecon.Codecs;

namespace ONI_Together.Networking.OxySync.OxyRecon
{
	internal sealed class ReconciliationEngineMonitor<TKey, TRecord> : IReconciliationInspectionSource
	{
		private const float SnapshotRequestStallSeconds = 8f;

		private struct HostSnapshotSend
		{
			public ulong Recipient;
			public float Time;
			public int Parts;
			public int Records;
			public int Revision;
		}

		private struct ActiveSnapshot
		{
			public int Parts;
			public float LastPartAt;
		}

		private readonly ChunkPresenceIndex<TKey> _hostIndex;
		private readonly ChunkPresenceIndex<TKey> _localIndex;
		private readonly Func<ReconChunkKey, bool> _isFogSuppressed;

		private readonly Dictionary<int, ulong> _expectedWorldHashes = new Dictionary<int, ulong>();
		private readonly Dictionary<ReconRegionKey, ulong> _expectedRegionHashes = new Dictionary<ReconRegionKey, ulong>();
		private readonly Dictionary<ReconChunkKey, ulong> _expectedChunkHashes = new Dictionary<ReconChunkKey, ulong>();
		private readonly HashSet<int> _expectedRegionWorlds = new HashSet<int>();
		private readonly HashSet<ReconRegionKey> _expectedChunkRegions = new HashSet<ReconRegionKey>();
		private readonly Dictionary<int, float> _regionManifestAt = new Dictionary<int, float>();
		private readonly Dictionary<int, int> _regionManifestRevision = new Dictionary<int, int>();
		private readonly Dictionary<int, int> _regionManifestVersion = new Dictionary<int, int>();
		private readonly Dictionary<ReconRegionKey, float> _chunkManifestAt = new Dictionary<ReconRegionKey, float>();
		private readonly Dictionary<ReconRegionKey, int> _chunkManifestRevision = new Dictionary<ReconRegionKey, int>();
		private readonly Dictionary<ReconRegionKey, int> _chunkManifestVersion = new Dictionary<ReconRegionKey, int>();
		private readonly Dictionary<ReconChunkKey, float> _snapshotRequestedAt = new Dictionary<ReconChunkKey, float>();
		private readonly Dictionary<ReconChunkKey, float> _snapshotSettledAt = new Dictionary<ReconChunkKey, float>();
		private readonly Dictionary<ReconChunkKey, int> _snapshotSettledVersion = new Dictionary<ReconChunkKey, int>();
		private readonly Dictionary<ReconChunkKey, string> _chunkErrors = new Dictionary<ReconChunkKey, string>();
		private readonly Dictionary<ReconChunkKey, float> _chunkErrorAt = new Dictionary<ReconChunkKey, float>();
		private readonly Dictionary<ReconChunkKey, HostSnapshotSend> _hostLastSnapshotSends =
			new Dictionary<ReconChunkKey, HostSnapshotSend>();
		private readonly Dictionary<ReconChunkKey, ActiveSnapshot> _activeSnapshots =
			new Dictionary<ReconChunkKey, ActiveSnapshot>();

		private bool _hasWorldManifest;
		private float _worldManifestAt;
		private int _worldManifestRevision;
		private int _worldManifestVersion;
		private bool _hasLocalPresence;
		private bool _hasHostState;
		private ReconChunkKey? _applyingChunk;
		private int _observationVersion;

		public string DomainName { get; }

		public ReconciliationEngineMonitor(
			string domainName,
			ChunkPresenceIndex<TKey> hostIndex,
			ChunkPresenceIndex<TKey> localIndex,
			Func<ReconChunkKey, bool> isFogSuppressed)
		{
			DomainName = domainName ?? string.Empty;
			_hostIndex = hostIndex ?? throw new ArgumentNullException(nameof(hostIndex));
			_localIndex = localIndex ?? throw new ArgumentNullException(nameof(localIndex));
			_isFogSuppressed = isFogSuppressed ?? throw new ArgumentNullException(nameof(isFogSuppressed));
			ReconciliationInspectionRegistry.Register(this);
		}

		public void MarkHostStateKnown()
		{
			_hasHostState = true;
		}

		public void ResetHostState()
		{
			_hostLastSnapshotSends.Clear();
			_hasHostState = true;
		}

		public void ObserveLocalPresenceCaptured()
		{
			_hasLocalPresence = true;
		}

		public void ResetClientState()
		{
			_expectedWorldHashes.Clear();
			_expectedRegionHashes.Clear();
			_expectedChunkHashes.Clear();
			_expectedRegionWorlds.Clear();
			_expectedChunkRegions.Clear();
			_regionManifestAt.Clear();
			_regionManifestRevision.Clear();
			_regionManifestVersion.Clear();
			_chunkManifestAt.Clear();
			_chunkManifestRevision.Clear();
			_chunkManifestVersion.Clear();
			_snapshotRequestedAt.Clear();
			_snapshotSettledAt.Clear();
			_snapshotSettledVersion.Clear();
			_chunkErrors.Clear();
			_chunkErrorAt.Clear();
			_activeSnapshots.Clear();
			_hasWorldManifest = false;
			_worldManifestAt = 0f;
			_worldManifestRevision = 0;
			_worldManifestVersion = 0;
			_hasLocalPresence = false;
			_applyingChunk = null;
			_observationVersion++;
		}

		public void ObserveWorldManifest(PresenceWorldManifest manifest)
		{
			_expectedWorldHashes.Clear();
			if (manifest.Worlds != null)
			{
				for (int i = 0; i < manifest.Worlds.Count; i++)
					_expectedWorldHashes[manifest.Worlds[i].WorldId] = manifest.Worlds[i].Hash;
			}
			_hasWorldManifest = true;
			_worldManifestAt = Time.unscaledTime;
			_worldManifestRevision = manifest.Revision;
			_worldManifestVersion = ++_observationVersion;
		}

		public void ObserveRegionManifest(int worldId, Dictionary<ReconRegionKey, ulong> expected, int revision)
		{
			var stale = new List<ReconRegionKey>();
			foreach (var key in _expectedRegionHashes.Keys)
			{
				if (key.WorldId == worldId)
					stale.Add(key);
			}
			for (int i = 0; i < stale.Count; i++)
				_expectedRegionHashes.Remove(stale[i]);

			foreach (var kvp in expected)
				_expectedRegionHashes[kvp.Key] = kvp.Value;

			_expectedRegionWorlds.Add(worldId);
			_regionManifestAt[worldId] = Time.unscaledTime;
			_regionManifestRevision[worldId] = revision;
			_regionManifestVersion[worldId] = ++_observationVersion;
		}

		public void ObserveChunkManifest(ReconRegionKey region, Dictionary<byte, ulong> expected, int revision)
		{
			var stale = new List<ReconChunkKey>();
			foreach (var key in _expectedChunkHashes.Keys)
			{
				if (key.Region == region)
					stale.Add(key);
			}
			for (int i = 0; i < stale.Count; i++)
				_expectedChunkHashes.Remove(stale[i]);

			foreach (var kvp in expected)
			{
				var chunk = new ReconChunkKey(
					region.WorldId,
					region.RegionX * 2 + (kvp.Key % 2),
					region.RegionY * 2 + (kvp.Key / 2));
				_expectedChunkHashes[chunk] = kvp.Value;
			}
			_expectedChunkRegions.Add(region);
			_chunkManifestAt[region] = Time.unscaledTime;
			_chunkManifestRevision[region] = revision;
			_chunkManifestVersion[region] = ++_observationVersion;
		}

		public void MarkSnapshotsRequested(IReadOnlyList<long> chunkKeys)
		{
			if (chunkKeys == null)
				return;
			float now = Time.unscaledTime;
			for (int i = 0; i < chunkKeys.Count; i++)
			{
				var chunk = ReconChunkKey.FromLong(chunkKeys[i]);
				_snapshotRequestedAt[chunk] = now;
				_chunkErrors.Remove(chunk);
				_chunkErrorAt.Remove(chunk);
			}
		}

		public void ObserveSnapshotPartReceived(ReconChunkKey chunk)
		{
			_activeSnapshots.TryGetValue(chunk, out var active);
			active.Parts++;
			active.LastPartAt = Time.unscaledTime;
			_activeSnapshots[chunk] = active;
		}

		public void ObserveSnapshotCompleted(ReconChunkKey chunk)
		{
			_activeSnapshots.Remove(chunk);
		}

		public void ObserveSnapshotSettled(ReconChunkKey chunk)
		{
			_activeSnapshots.Remove(chunk);
			_snapshotRequestedAt.Remove(chunk);
			_snapshotSettledAt[chunk] = Time.unscaledTime;
			_snapshotSettledVersion[chunk] = ++_observationVersion;
		}

		public void ObserveSnapshotTimeout(ReconChunkKey chunk)
		{
			_activeSnapshots.Remove(chunk);
			_snapshotRequestedAt.Remove(chunk);
			RecordError(chunk, "Snapshot accumulator timed out");
		}

		public void BeginApply(ReconChunkKey chunk)
		{
			_applyingChunk = chunk;
		}

		public void EndApply()
		{
			_applyingChunk = null;
		}

		public void RecordError(ReconChunkKey chunk, string message)
		{
			_chunkErrors[chunk] = message;
			_chunkErrorAt[chunk] = Time.unscaledTime;
		}

		public void ObserveHostSnapshotSent(ReconChunkKey chunk, ulong recipientId, int parts, int records, int revision)
		{
			if (recipientId == 0)
				return;
			_hostLastSnapshotSends[chunk] = new HostSnapshotSend
			{
				Recipient = recipientId,
				Time = Time.unscaledTime,
				Parts = parts,
				Records = records,
				Revision = revision,
			};
		}

		public ReconChunkInspection Inspect(ReconChunkKey chunk)
		{
			var result = new ReconChunkInspection { Chunk = chunk };
			var region = chunk.Region;
			int worldId = chunk.WorldId;

			result.World.LocalKnown = _hasLocalPresence;
			result.World.LocalHash = _hasLocalPresence ? _localIndex.GetWorldHash(worldId) : 0UL;
			result.World.HostKnown = _hasHostState;
			result.World.HostHash = _hasHostState ? _hostIndex.GetWorldHash(worldId) : 0UL;
			if (_hasWorldManifest)
			{
				result.World.ExpectedKnown = true;
				result.World.ExpectedHash = _expectedWorldHashes.TryGetValue(worldId, out var worldHash) ? worldHash : 0UL;
				result.World.ExpectedAt = _worldManifestAt;
				result.World.ExpectedRevision = _worldManifestRevision;
			}

			result.Region.LocalKnown = _hasLocalPresence;
			result.Region.LocalHash = _hasLocalPresence ? _localIndex.GetRegionHash(region) : 0UL;
			result.Region.HostKnown = _hasHostState;
			result.Region.HostHash = _hasHostState ? _hostIndex.GetRegionHash(region) : 0UL;
			if (_expectedRegionWorlds.Contains(worldId))
			{
				result.Region.ExpectedKnown = true;
				result.Region.ExpectedHash = _expectedRegionHashes.TryGetValue(region, out var regionHash) ? regionHash : 0UL;
				if (_regionManifestAt.TryGetValue(worldId, out var regionAt))
					result.Region.ExpectedAt = regionAt;
				if (_regionManifestRevision.TryGetValue(worldId, out var regionRevision))
					result.Region.ExpectedRevision = regionRevision;
			}

			result.ChunkLevel.LocalKnown = _hasLocalPresence;
			result.ChunkLevel.LocalHash = _hasLocalPresence ? _localIndex.GetChunkHash(chunk) : 0UL;
			result.ChunkLevel.LocalRecords = _hasLocalPresence ? _localIndex.GetRecordCountForChunk(chunk) : 0;
			result.ChunkLevel.HostKnown = _hasHostState;
			result.ChunkLevel.HostHash = _hasHostState ? _hostIndex.GetChunkHash(chunk) : 0UL;
			result.ChunkLevel.HostRecords = _hasHostState ? _hostIndex.GetRecordCountForChunk(chunk) : 0;
			if (_expectedChunkRegions.Contains(region))
			{
				result.ChunkLevel.ExpectedKnown = true;
				result.ChunkLevel.ExpectedHash = _expectedChunkHashes.TryGetValue(chunk, out var chunkHash) ? chunkHash : 0UL;
				if (_chunkManifestAt.TryGetValue(region, out var chunkAt))
					result.ChunkLevel.ExpectedAt = chunkAt;
				if (_chunkManifestRevision.TryGetValue(region, out var chunkRevision))
					result.ChunkLevel.ExpectedRevision = chunkRevision;
			}

			result.RequestedAt = _snapshotRequestedAt.TryGetValue(chunk, out var requestedAt) ? requestedAt : 0f;
			result.SettledAt = _snapshotSettledAt.TryGetValue(chunk, out var settledAt) ? settledAt : 0f;
			if (_chunkErrors.TryGetValue(chunk, out var error))
				result.LastError = error;
			if (_chunkErrorAt.TryGetValue(chunk, out var errorAt))
				result.LastErrorAt = errorAt;
			if (_hostLastSnapshotSends.TryGetValue(chunk, out var send))
			{
				result.HostSnapshotKnown = true;
				result.HostSnapshotRecipient = send.Recipient;
				result.HostSnapshotAt = send.Time;
				result.HostSnapshotParts = send.Parts;
				result.HostSnapshotRecords = send.Records;
				result.HostSnapshotRevision = send.Revision;
			}

			bool receiving = _activeSnapshots.TryGetValue(chunk, out var active);
			result.SnapshotPartsReceived = receiving ? active.Parts : 0;
			result.SnapshotLastPartAt = receiving ? active.LastPartAt : 0f;

			var evidenceLevel = ReconInspectLevel.None;
			int bestRevision = int.MinValue;
			bool bestMatch = false;
			ConsiderEvidence(ref evidenceLevel, ref bestRevision, ref bestMatch, ReconInspectLevel.World,
				result.World.ExpectedKnown, result.World.LocalKnown,
				result.World.ExpectedHash, result.World.LocalHash, result.World.ExpectedRevision);
			ConsiderEvidence(ref evidenceLevel, ref bestRevision, ref bestMatch, ReconInspectLevel.Region,
				result.Region.ExpectedKnown, result.Region.LocalKnown,
				result.Region.ExpectedHash, result.Region.LocalHash, result.Region.ExpectedRevision);
			ConsiderEvidence(ref evidenceLevel, ref bestRevision, ref bestMatch, ReconInspectLevel.Chunk,
				result.ChunkLevel.ExpectedKnown, result.ChunkLevel.LocalKnown,
				result.ChunkLevel.ExpectedHash, result.ChunkLevel.LocalHash, result.ChunkLevel.ExpectedRevision);
			result.EvidenceLevel = evidenceLevel;

			float now = Time.unscaledTime;
			if (_applyingChunk.HasValue && _applyingChunk.Value == chunk)
			{
				result.State = ReconInspectState.Applying;
			}
			else if (_isFogSuppressed(chunk))
			{
				result.State = ReconInspectState.FogSuppressed;
			}
			else if (receiving)
			{
				result.State = ReconInspectState.ReceivingSnapshot;
			}
			else if (!string.IsNullOrEmpty(error))
			{
				result.State = ReconInspectState.Error;
			}
			else if (result.RequestedAt > 0f)
			{
				result.State = now - result.RequestedAt > SnapshotRequestStallSeconds
					? ReconInspectState.Stalled
					: ReconInspectState.SnapshotRequested;
			}
			else
			{
				int latestManifestVersion = _worldManifestVersion;
				if (_regionManifestVersion.TryGetValue(worldId, out var regionVersion)
					&& regionVersion > latestManifestVersion)
					latestManifestVersion = regionVersion;
				if (_chunkManifestVersion.TryGetValue(region, out var chunkVersion)
					&& chunkVersion > latestManifestVersion)
					latestManifestVersion = chunkVersion;
				int settledVersion = _snapshotSettledVersion.TryGetValue(chunk, out var chunkSettledVersion)
					? chunkSettledVersion : 0;
				if (settledVersion > latestManifestVersion)
				{
					result.State = ReconInspectState.Confirming;
				}
				else if (evidenceLevel == ReconInspectLevel.None)
				{
					result.State = ReconInspectState.Unknown;
				}
				else if (bestMatch)
				{
					result.State = ReconInspectState.InSync;
				}
				else if (evidenceLevel == ReconInspectLevel.Chunk)
				{
					result.State = ReconInspectState.NeedsReconciliation;
				}
				else
				{
					result.State = ReconInspectState.ManifestMismatch;
				}
			}

			return result;
		}

		private static void ConsiderEvidence(
			ref ReconInspectLevel bestLevel,
			ref int bestRevision,
			ref bool bestMatch,
			ReconInspectLevel candidate,
			bool expectedKnown,
			bool localKnown,
			ulong expectedHash,
			ulong localHash,
			int revision)
		{
			if (!expectedKnown || !localKnown)
				return;
			if (bestLevel != ReconInspectLevel.None && revision < bestRevision)
				return;
			if (bestLevel != ReconInspectLevel.None && revision == bestRevision && candidate < bestLevel)
				return;
			bestLevel = candidate;
			bestRevision = revision;
			bestMatch = expectedHash == localHash;
		}
	}
}
