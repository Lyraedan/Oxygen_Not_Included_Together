using System;
using System.Collections.Generic;
using Shared.OxySync;
using UnityEngine;
using ONI_Together.Networking.OxySync.OxyRecon.Codecs;

namespace ONI_Together.Networking.OxySync.OxyRecon
{
	internal struct ChunkSnapshotPacket
	{
		public int Revision;
		public bool IsLast;
		public byte[] Payload;
	}

	internal sealed class ChunkReconciliationEngine<TKey, TRecord>
	{
		private const float AccumulatorTimeout = 30f;

		private sealed class RegionManifestAccumulator
		{
			public int TotalParts = 1;
			public int Revision;
			public readonly HashSet<int> Parts = new HashSet<int>();
			public readonly Dictionary<ReconRegionKey, ulong> Expected = new Dictionary<ReconRegionKey, ulong>();
			public float LastTime;
		}

		private sealed class SnapshotAccumulator
		{
			public ReconChunkKey Chunk;
			public int Revision;
			public float LastTime;
			public readonly List<TRecord> Records = new List<TRecord>();
		}

		private readonly IReconciliationDomain<TKey, TRecord> _domain;
		private readonly ChunkPresenceIndex<TKey> _hostIndex;
		private readonly ChunkPresenceIndex<TKey> _localIndex;
		private readonly Dictionary<TKey, TRecord> _hostRecords = new Dictionary<TKey, TRecord>();

		public string DomainName { get; }
		public ReconciliationEngineDiagnostics Diagnostics { get; }
		public ReconciliationEngineMonitor<TKey, TRecord> Monitor { get; }

		private readonly Dictionary<int, RegionManifestAccumulator> _regionManifestAccumulators =
			new Dictionary<int, RegionManifestAccumulator>();
		private readonly Dictionary<int, SnapshotAccumulator> _snapshotAccumulators =
			new Dictionary<int, SnapshotAccumulator>();
		private readonly HashSet<ReconChunkKey> _suppressedClientChunks = new HashSet<ReconChunkKey>();

		private int _revision;
		private int _manifestRevision;
		private int _appliedRevision = -1;

		public int Revision => _revision;
		public int AppliedRevision => _appliedRevision;

		public void ObserveAppliedRevision(int revision)
		{
			if (revision <= _appliedRevision)
				return;
			_appliedRevision = revision;
			Diagnostics.RecordRevisions(_revision, _manifestRevision, _appliedRevision);
		}

		public ChunkReconciliationEngine(IReconciliationDomain<TKey, TRecord> domain)
		{
			_domain = domain ?? throw new ArgumentNullException(nameof(domain));
			_hostIndex = new ChunkPresenceIndex<TKey>(domain.HashKey);
			_localIndex = new ChunkPresenceIndex<TKey>(domain.HashKey);
			DomainName = domain.GetType().Name;
			Diagnostics = ReconciliationDiagnostics.GetOrCreate(DomainName);
			Monitor = new ReconciliationEngineMonitor<TKey, TRecord>(
				DomainName, _hostIndex, _localIndex, chunk => _suppressedClientChunks.Contains(chunk));
		}

		private static long Timestamp()
		{
			return System.Diagnostics.Stopwatch.GetTimestamp();
		}

		private static float ElapsedMs(long start)
		{
			long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - start;
			return (float)(elapsed * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
		}

		private void UpdateHostCounts()
		{
			Diagnostics.RecordHostCounts(
				_hostRecords.Count,
				_hostIndex.GetWorldIds().Count,
				_hostIndex.GetRegionCount(),
				_hostIndex.ChunkCount,
				_revision,
				_manifestRevision);
		}

		private void UpdateLocalCounts(int recordCount)
		{
			Diagnostics.RecordLocalCounts(
				recordCount,
				_localIndex.GetWorldIds().Count,
				_localIndex.GetRegionCount(),
				_localIndex.ChunkCount,
				_appliedRevision);
		}

		private void UpdatePendingCounts()
		{
			Diagnostics.SetPendingAccumulators(
				_regionManifestAccumulators.Count,
				_snapshotAccumulators.Count);
		}

		// --- Host side ---

		public void ResetHostState()
		{
			_hostRecords.Clear();
			_hostIndex.Clear();
			Monitor.ResetHostState();
			_revision++;
			_manifestRevision++;
			UpdateHostCounts();
			Diagnostics.RecordRevisions(_revision, _manifestRevision, _appliedRevision);
		}

		public void RebuildHostRecords(IReadOnlyList<TRecord> records)
		{
			_hostRecords.Clear();
			_hostIndex.Clear();
			Monitor.MarkHostStateKnown();
			if (records != null)
			{
				for (int i = 0; i < records.Count; i++)
					UpsertHostRecordInternal(records[i], bumpRevision: false);
			}
			_revision++;
			_manifestRevision++;
			UpdateHostCounts();
		}

		public void UpsertHostRecord(TRecord record)
		{
			UpsertHostRecordInternal(record, bumpRevision: true);
			Diagnostics.RecordHostUpsert();
			UpdateHostCounts();
		}

		/// <summary>
		/// Replaces the stored host data (e.g. current transform position for a snapshot)
		/// without changing the presence hash/revision when the record is already known.
		/// </summary>
		public void RefreshHostRecord(TRecord record)
		{
			TKey key = _domain.GetKey(record);
			if (!_hostRecords.ContainsKey(key))
			{
				UpsertHostRecord(record);
				return;
			}

			_hostRecords[key] = record;
			_hostIndex.SetRecord(key, _domain.HashRecord(record), _domain.GetChunkKeys(record));
		}

		private void UpsertHostRecordInternal(TRecord record, bool bumpRevision)
		{
			TKey key = _domain.GetKey(record);
			var chunks = _domain.GetChunkKeys(record);
			ulong hash = _domain.HashRecord(record);
			_hostRecords[key] = record;
			_hostIndex.SetRecord(key, hash, chunks);
			if (bumpRevision)
			{
				_revision++;
				_manifestRevision++;
			}
		}

		public void RemoveHostRecord(TKey key)
		{
			if (!_hostRecords.Remove(key))
				return;
			_hostIndex.Remove(key);
			_revision++;
			_manifestRevision++;
			Diagnostics.RecordHostRemove();
			UpdateHostCounts();
		}

		public bool TryGetHostRecord(TKey key, out TRecord record)
		{
			return _hostRecords.TryGetValue(key, out record);
		}

		public byte[] BuildWorldManifestBlob()
		{
			long start = Timestamp();
			_manifestRevision++;
			var manifest = new PresenceWorldManifest { Revision = _manifestRevision };
			var worldIds = new HashSet<int>(_hostIndex.GetWorldIds());
			var knownWorlds = _domain.GetKnownWorldIds();
			if (knownWorlds != null)
			{
				for (int i = 0; i < knownWorlds.Count; i++)
					worldIds.Add(knownWorlds[i]);
			}
			if (worldIds.Count == 0)
				worldIds.Add(0);

			var sorted = new List<int>(worldIds);
			sorted.Sort();
			for (int i = 0; i < sorted.Count; i++)
			{
				manifest.Worlds.Add(new PresenceWorldEntry
				{
					WorldId = sorted[i],
					Hash = _hostIndex.GetWorldHash(sorted[i]),
				});
			}
			byte[] blob = PresenceWorldManifestCodec.Instance.Encode(manifest);
			Diagnostics.RecordWorldManifestPublished(blob.Length, ElapsedMs(start));
			Diagnostics.RecordRevisions(_revision, _manifestRevision, _appliedRevision);
			return blob;
		}

		public List<byte[]> BuildRegionManifestBlobs(int worldId, int maxBytes)
		{
			long start = Timestamp();
			var regions = _hostIndex.GetRegions(worldId);
			var allEntries = new List<PresenceRegionEntry>(regions.Count);
			for (int i = 0; i < regions.Count; i++)
			{
				var region = regions[i];
				allEntries.Add(new PresenceRegionEntry
				{
					RegionX = (byte)region.RegionX,
					RegionY = (byte)region.RegionY,
					Hash = _hostIndex.GetRegionHash(region),
				});
			}

			var result = new List<byte[]>();
			if (allEntries.Count == 0)
			{
				var empty = EncodeRegionManifestBlob(worldId, 0, 1, allEntries);
				result.Add(empty);
				Diagnostics.RecordRegionManifestsSent(1, empty.Length, ElapsedMs(start));
				return result;
			}

			var parts = new List<List<PresenceRegionEntry>>();
			var current = new List<PresenceRegionEntry>();
			for (int i = 0; i < allEntries.Count; i++)
			{
				var entry = allEntries[i];
				current.Add(entry);
				if (current.Count > 1 && EncodeRegionManifestBlob(worldId, 0, 1, current).Length > maxBytes)
				{
					current.RemoveAt(current.Count - 1);
					parts.Add(current);
					current = new List<PresenceRegionEntry> { entry };
				}
			}
			if (current.Count > 0)
				parts.Add(current);

			for (int i = 0; i < parts.Count; i++)
				result.Add(EncodeRegionManifestBlob(worldId, i, parts.Count, parts[i]));
			int totalBytes = 0;
			for (int i = 0; i < result.Count; i++)
				totalBytes += result[i].Length;
			Diagnostics.RecordRegionManifestsSent(result.Count, totalBytes, ElapsedMs(start));
			return result;
		}

		private byte[] EncodeRegionManifestBlob(int worldId, int partIndex, int totalParts, List<PresenceRegionEntry> regions)
		{
			var batch = new PresenceRegionManifestBatch { Revision = _manifestRevision };
			batch.Worlds.Add(new PresenceRegionManifestEntry
			{
				WorldId = worldId,
				PartIndex = partIndex,
				TotalParts = totalParts,
				Regions = regions,
			});
			return PresenceRegionManifestBatchCodec.Instance.Encode(batch);
		}

		public List<byte[]> BuildChunkManifestBlobs(IReadOnlyList<ReconRegionKey> regions, int maxBytes)
		{
			long start = Timestamp();
			var entries = new List<PresenceChunkManifestEntry>();
			if (regions != null)
			{
				for (int i = 0; i < regions.Count; i++)
				{
					var region = regions[i];
					var entry = new PresenceChunkManifestEntry
					{
						WorldId = region.WorldId,
						RegionX = (byte)region.RegionX,
						RegionY = (byte)region.RegionY,
					};
					var chunks = _hostIndex.GetChunks(region);
					for (int j = 0; j < chunks.Count; j++)
					{
						var chunk = chunks[j];
						entry.Chunks.Add(new PresenceChunkEntry
						{
							LocalChunkIndex = chunk.LocalIndex,
							Hash = _hostIndex.GetChunkHash(chunk),
						});
					}
					entries.Add(entry);
				}
			}

			var result = new List<byte[]>();
			if (entries.Count == 0)
				return result;

			var batchEntries = new List<PresenceChunkManifestEntry>();
			for (int i = 0; i < entries.Count; i++)
			{
				batchEntries.Add(entries[i]);
				if (batchEntries.Count > 1 && EncodeChunkManifestBlob(batchEntries).Length > maxBytes)
				{
					batchEntries.RemoveAt(batchEntries.Count - 1);
					result.Add(EncodeChunkManifestBlob(batchEntries));
					batchEntries = new List<PresenceChunkManifestEntry> { entries[i] };
				}
			}
			if (batchEntries.Count > 0)
				result.Add(EncodeChunkManifestBlob(batchEntries));
			int totalBytes = 0;
			for (int i = 0; i < result.Count; i++)
				totalBytes += result[i].Length;
			Diagnostics.RecordChunkManifestsSent(result.Count, totalBytes, ElapsedMs(start));
			return result;
		}

		private byte[] EncodeChunkManifestBlob(List<PresenceChunkManifestEntry> entries)
		{
			var batch = new PresenceChunkManifestBatch
			{
				Revision = _manifestRevision,
				Regions = entries,
			};
			return PresenceChunkManifestBatchCodec.Instance.Encode(batch);
		}

		public List<ChunkSnapshotPacket> BuildChunkSnapshotPackets(ReconChunkKey chunk, int maxBytes, ulong recipientId = 0)
		{
			long start = Timestamp();
			var keys = _hostIndex.GetKeysForChunk(chunk);
			keys.Sort((a, b) => _domain.HashKey(a).CompareTo(_domain.HashKey(b)));

			var records = new List<TRecord>(keys.Count);
			for (int i = 0; i < keys.Count; i++)
			{
				if (_hostRecords.TryGetValue(keys[i], out var record))
					records.Add(record);
			}

			if (records.Count == 0)
			{
				var emptyPayload = _domain.SnapshotCodec.Encode(new List<TRecord>());
				Diagnostics.RecordSnapshotsSent(chunk, 1, 0, emptyPayload.Length, ElapsedMs(start));
				Monitor.ObserveHostSnapshotSent(chunk, recipientId, 1, 0, _revision);
				return new List<ChunkSnapshotPacket>
				{
					new ChunkSnapshotPacket
					{
						Revision = _revision,
						IsLast = true,
						Payload = emptyPayload,
					}
				};
			}

			var result = new List<ChunkSnapshotPacket>();
			var batch = new List<TRecord>();
			for (int i = 0; i < records.Count; i++)
			{
				batch.Add(records[i]);
				if (batch.Count > 1 && _domain.SnapshotCodec.Encode(batch).Length > maxBytes)
				{
					batch.RemoveAt(batch.Count - 1);
					result.Add(new ChunkSnapshotPacket
					{
						Revision = _revision,
						IsLast = false,
						Payload = _domain.SnapshotCodec.Encode(batch),
					});
					batch = new List<TRecord> { records[i] };
				}
			}
			if (batch.Count > 0)
			{
				result.Add(new ChunkSnapshotPacket
				{
					Revision = _revision,
					IsLast = true,
					Payload = _domain.SnapshotCodec.Encode(batch),
				});
			}
			int totalBytes = 0;
			for (int i = 0; i < result.Count; i++)
				totalBytes += result[i].Payload?.Length ?? 0;
			Diagnostics.RecordSnapshotsSent(chunk, result.Count, records.Count, totalBytes, ElapsedMs(start));
			Monitor.ObserveHostSnapshotSent(chunk, recipientId, result.Count, records.Count, _revision);
			return result;
		}

		// --- Client side ---

		public void ResetClientState()
		{
			_localIndex.Clear();
			_regionManifestAccumulators.Clear();
			_snapshotAccumulators.Clear();
			_suppressedClientChunks.Clear();
			Monitor.ResetClientState();
			_appliedRevision = -1;
			Diagnostics.RecordLocalCounts(0, 0, 0, 0, _appliedRevision);
			Diagnostics.SetPendingAccumulators(0, 0);
			Diagnostics.SetSuppressedChunkCount(0);
		}

		public void RefreshLocalPresence()
		{
			long start = Timestamp();
			var descriptors = _domain.CaptureLocalPresence();
			_localIndex.Clear();
			Monitor.ObserveLocalPresenceCaptured();
			int recordCount = descriptors?.Count ?? 0;
			if (descriptors != null)
			{
				for (int i = 0; i < descriptors.Count; i++)
				{
					var d = descriptors[i];
					_localIndex.SetRecord(d.Key, d.Hash, d.Chunks);
				}
			}
			Diagnostics.RecordLocalRefresh(
				recordCount,
				_localIndex.GetWorldIds().Count,
				_localIndex.GetRegionCount(),
				_localIndex.ChunkCount,
				ElapsedMs(start));
		}

		private void AddMismatchedChunk(ReconChunkKey chunk, List<long> mismatchedChunks)
		{
			if (_domain.IsChunkSuppressedOnClient(chunk))
			{
				if (_suppressedClientChunks.Add(chunk))
					Diagnostics.SetSuppressedChunkCount(_suppressedClientChunks.Count);
				return;
			}
			mismatchedChunks?.Add(chunk.ToLong());
		}

		private ulong ComputeChunkHashFromRecords(ReconChunkKey chunk, IReadOnlyList<TRecord> records)
		{
			var entries = new List<(ulong KeyHash, ulong ValueHash)>();
			if (records != null)
			{
				ulong chunkKeyHash = ChunkPresenceHash.HashChunkKey(chunk);
				for (int i = 0; i < records.Count; i++)
				{
					var record = records[i];
					var chunks = _domain.GetChunkKeys(record);
					bool contains = false;
					if (chunks != null)
					{
						for (int j = 0; j < chunks.Count; j++)
						{
							if (chunks[j] == chunk)
							{
								contains = true;
								break;
							}
						}
					}
					if (!contains)
						continue;

					ulong keyHash = ChunkPresenceHash.Mix(chunkKeyHash ^ _domain.HashKey(_domain.GetKey(record)));
					entries.Add((keyHash, _domain.HashRecord(record)));
				}
			}
			return ChunkPresenceHash.CombineKeyed(entries);
		}

		public void CollectRevealedSuppressedChunks(List<long> revealedChunks)
		{
			revealedChunks?.Clear();
			if (_suppressedClientChunks.Count == 0)
				return;

			List<ReconChunkKey> revealed = null;
			foreach (var chunk in _suppressedClientChunks)
			{
				if (!_domain.IsChunkSuppressedOnClient(chunk))
				{
					revealed ??= new List<ReconChunkKey>();
					revealed.Add(chunk);
				}
			}
			if (revealed == null)
				return;

			for (int i = 0; i < revealed.Count; i++)
			{
				_suppressedClientChunks.Remove(revealed[i]);
				revealedChunks?.Add(revealed[i].ToLong());
			}
			Diagnostics.SetSuppressedChunkCount(_suppressedClientChunks.Count);
			Diagnostics.RecordFogRevealRequests(revealed.Count);
		}

		public bool ProcessWorldManifestBlob(byte[] blob, List<int> mismatchedWorlds)
		{
			long start = Timestamp();
			mismatchedWorlds?.Clear();
			if (!PresenceWorldManifestCodec.Instance.TryDecode(blob, out var manifest))
			{
				Diagnostics.RecordMalformed("World manifest");
				return false;
			}

			RefreshLocalPresence();
			Monitor.ObserveWorldManifest(manifest);

			var expected = new Dictionary<int, ulong>();
			if (manifest.Worlds != null)
			{
				for (int i = 0; i < manifest.Worlds.Count; i++)
					expected[manifest.Worlds[i].WorldId] = manifest.Worlds[i].Hash;
			}

			var mismatches = new HashSet<int>();
			foreach (var kvp in expected)
			{
				if (_localIndex.GetWorldHash(kvp.Key) != kvp.Value)
					mismatches.Add(kvp.Key);
			}
			var localWorlds = _localIndex.GetWorldIds();
			for (int i = 0; i < localWorlds.Count; i++)
			{
				if (!expected.ContainsKey(localWorlds[i]))
					mismatches.Add(localWorlds[i]);
			}

			if (mismatchedWorlds != null && mismatches.Count > 0)
			{
				mismatchedWorlds.AddRange(mismatches);
				mismatchedWorlds.Sort();
			}
			Diagnostics.RecordWorldManifestProcessed(mismatchedWorlds?.Count ?? 0, ElapsedMs(start));
			return true;
		}

		public bool AccumulateRegionManifestBlob(byte[] blob, List<long> mismatchedRegions)
		{
			long start = Timestamp();
			if (!PresenceRegionManifestBatchCodec.Instance.TryDecode(blob, out var batch))
			{
				Diagnostics.RecordMalformed("Region manifest");
				return false;
			}
			int beforeCount = mismatchedRegions?.Count ?? 0;

			for (int i = 0; i < batch.Worlds.Count; i++)
			{
				var world = batch.Worlds[i];
				if (!_regionManifestAccumulators.TryGetValue(world.WorldId, out var accumulator))
				{
					accumulator = new RegionManifestAccumulator();
					_regionManifestAccumulators[world.WorldId] = accumulator;
				}
				accumulator.TotalParts = world.TotalParts;
				accumulator.Revision = batch.Revision;
				accumulator.Parts.Add(world.PartIndex);
				accumulator.LastTime = Time.unscaledTime;
				for (int j = 0; j < world.Regions.Count; j++)
				{
					var entry = world.Regions[j];
					accumulator.Expected[new ReconRegionKey(world.WorldId, entry.RegionX, entry.RegionY)] = entry.Hash;
				}

				if (accumulator.Parts.Count < accumulator.TotalParts)
					continue;

				_regionManifestAccumulators.Remove(world.WorldId);
				Monitor.ObserveRegionManifest(world.WorldId, accumulator.Expected, accumulator.Revision);
				CompareRegionManifest(world.WorldId, accumulator.Expected, mismatchedRegions);
			}
			mismatchedRegions?.Sort();
			int added = (mismatchedRegions?.Count ?? 0) - beforeCount;
			Diagnostics.RecordRegionBatchReceived(added, ElapsedMs(start));
			UpdatePendingCounts();
			return true;
		}

		private void CompareRegionManifest(int worldId, Dictionary<ReconRegionKey, ulong> expected, List<long> mismatchedRegions)
		{
			var allRegions = new HashSet<ReconRegionKey>(expected.Keys);
			var localRegions = _localIndex.GetRegions(worldId);
			for (int i = 0; i < localRegions.Count; i++)
				allRegions.Add(localRegions[i]);

			foreach (var region in allRegions)
			{
				ulong expectedHash = expected.TryGetValue(region, out var value) ? value : 0UL;
				if (_localIndex.GetRegionHash(region) != expectedHash)
					mismatchedRegions?.Add(region.ToLong());
			}
		}

		public bool AccumulateChunkManifestBlob(byte[] blob, List<long> mismatchedChunks)
		{
			long start = Timestamp();
			if (!PresenceChunkManifestBatchCodec.Instance.TryDecode(blob, out var batch))
			{
				Diagnostics.RecordMalformed("Chunk manifest");
				return false;
			}
			int beforeCount = mismatchedChunks?.Count ?? 0;

			for (int i = 0; i < batch.Regions.Count; i++)
			{
				var regionEntry = batch.Regions[i];
				var region = new ReconRegionKey(regionEntry.WorldId, regionEntry.RegionX, regionEntry.RegionY);
				var expected = new Dictionary<byte, ulong>();
				for (int j = 0; j < regionEntry.Chunks.Count; j++)
				{
					var entry = regionEntry.Chunks[j];
					expected[entry.LocalChunkIndex] = entry.Hash;
				}
				Monitor.ObserveChunkManifest(region, expected, batch.Revision);

				var localChunks = _localIndex.GetChunks(region);
				var seenLocal = new HashSet<byte>();
				for (int j = 0; j < localChunks.Count; j++)
				{
					var chunk = localChunks[j];
					byte localIndex = chunk.LocalIndex;
					seenLocal.Add(localIndex);
					ulong expectedHash = expected.TryGetValue(localIndex, out var value) ? value : 0UL;
					if (_localIndex.GetChunkHash(chunk) != expectedHash)
						AddMismatchedChunk(chunk, mismatchedChunks);
				}

				foreach (var kvp in expected)
				{
					if (seenLocal.Contains(kvp.Key) || kvp.Value == 0UL)
						continue;
					var chunk = new ReconChunkKey(
						region.WorldId,
						region.RegionX * 2 + (kvp.Key % 2),
						region.RegionY * 2 + (kvp.Key / 2));
					AddMismatchedChunk(chunk, mismatchedChunks);
				}
			}
			mismatchedChunks?.Sort();
			int added = (mismatchedChunks?.Count ?? 0) - beforeCount;
			Diagnostics.RecordChunkBatchReceived(added, ElapsedMs(start));
			UpdatePendingCounts();
			return true;
		}

		public bool AccumulateChunkSnapshotPart(long chunkKeyValue, int snapshotId, int revision, bool isLast, byte[] blob)
		{
			long start = Timestamp();
			int blobBytes = blob?.Length ?? 0;
			var chunk = ReconChunkKey.FromLong(chunkKeyValue);
			Diagnostics.RecordSnapshotPartReceived(blobBytes);
			if (_domain.IsChunkSuppressedOnClient(chunk))
			{
				if (_suppressedClientChunks.Add(chunk))
					Diagnostics.SetSuppressedChunkCount(_suppressedClientChunks.Count);
				Diagnostics.RecordSnapshotSkippedFog(chunk);
				return true;
			}
			if (revision < _appliedRevision)
			{
				Diagnostics.RecordSnapshotStaleSkipped(chunk, revision);
				return true;
			}
			if (!_domain.SnapshotCodec.TryDecode(blob, out var partRecords))
			{
				Diagnostics.RecordMalformed("Chunk snapshot");
				Monitor.RecordError(chunk, "Malformed snapshot part");
				return false;
			}

			if (!_snapshotAccumulators.TryGetValue(snapshotId, out var accumulator))
			{
				accumulator = new SnapshotAccumulator
				{
					Chunk = chunk,
					Revision = revision,
				};
				_snapshotAccumulators[snapshotId] = accumulator;
			}
			if (accumulator.Chunk != chunk)
			{
				Diagnostics.RecordMalformed("Snapshot chunk mismatch");
				Monitor.RecordError(chunk, "Snapshot chunk mismatch");
				return false;
			}

			accumulator.LastTime = Time.unscaledTime;
			accumulator.Revision = Math.Max(accumulator.Revision, revision);
			if (partRecords != null && partRecords.Count > 0)
				accumulator.Records.AddRange(partRecords);
			Monitor.ObserveSnapshotPartReceived(chunk);
			UpdatePendingCounts();

			if (!isLast)
				return true;

			_snapshotAccumulators.Remove(snapshotId);
			Monitor.ObserveSnapshotCompleted(accumulator.Chunk);
			UpdatePendingCounts();
			if (accumulator.Revision < _appliedRevision)
			{
				Diagnostics.RecordSnapshotStaleSkipped(accumulator.Chunk, accumulator.Revision);
				return true;
			}

			_suppressedClientChunks.Remove(accumulator.Chunk);
			Diagnostics.SetSuppressedChunkCount(_suppressedClientChunks.Count);

			ulong localChunkHash = _localIndex.GetChunkHash(accumulator.Chunk);
			ulong snapshotChunkHash = ComputeChunkHashFromRecords(accumulator.Chunk, accumulator.Records);
			if (localChunkHash == snapshotChunkHash)
			{
				_appliedRevision = accumulator.Revision;
				Monitor.ObserveSnapshotSettled(accumulator.Chunk);
				Diagnostics.RecordSnapshotSkippedUnchanged(accumulator.Chunk, accumulator.Records.Count);
				Diagnostics.RecordRevisions(_revision, _manifestRevision, _appliedRevision);
				return true;
			}

			long applyStart = Timestamp();
			Monitor.BeginApply(accumulator.Chunk);
			try
			{
				_domain.ApplyChunkSnapshot(accumulator.Chunk, accumulator.Records);
			}
			catch (System.Exception ex)
			{
				Diagnostics.RecordError($"Apply failed: {ex.Message}");
				Monitor.RecordError(accumulator.Chunk, $"Apply failed: {ex.Message}");
				throw;
			}
			finally
			{
				Monitor.EndApply();
			}
			float applyMs = ElapsedMs(applyStart);
			_appliedRevision = accumulator.Revision;
			Monitor.ObserveSnapshotSettled(accumulator.Chunk);
			Diagnostics.RecordSnapshotApplied(accumulator.Chunk, accumulator.Records.Count, blobBytes, applyMs);
			RefreshLocalPresence();
			Diagnostics.RecordRevisions(_revision, _manifestRevision, _appliedRevision);
			return true;
		}

		public void Prune(float now)
		{
			float cutoff = now - AccumulatorTimeout;
			List<int> staleSnapshots = null;
			foreach (var kvp in _snapshotAccumulators)
			{
				if (kvp.Value.LastTime < cutoff)
				{
					staleSnapshots ??= new List<int>();
					staleSnapshots.Add(kvp.Key);
				}
			}
			if (staleSnapshots != null)
			{
				for (int i = 0; i < staleSnapshots.Count; i++)
				{
					int id = staleSnapshots[i];
					if (_snapshotAccumulators.TryGetValue(id, out var stale))
						Monitor.ObserveSnapshotTimeout(stale.Chunk);
					_snapshotAccumulators.Remove(id);
				}
			}

			List<int> staleRegions = null;
			foreach (var kvp in _regionManifestAccumulators)
			{
				if (kvp.Value.LastTime < cutoff)
				{
					staleRegions ??= new List<int>();
					staleRegions.Add(kvp.Key);
				}
			}
			if (staleRegions != null)
			{
				for (int i = 0; i < staleRegions.Count; i++)
					_regionManifestAccumulators.Remove(staleRegions[i]);
			}
			UpdatePendingCounts();
		}

	}
}
