using System.Collections.Generic;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Codecs.Radiation;
using Shared.OxySync;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.OxyRecon
{
	// One record per chunk. Clients keep the last values from the host and hold their grid at them.
	internal sealed class RadiationPresenceDomain : IReconciliationDomain<long, RadiationChunkRecord>
	{
		private const int ChunkSize = 16;
		private const float EnforceTolerance = 0.01f;

		private sealed class Target
		{
			public RadiationChunkRecord Record;
			public ulong Hash;
		}

		private readonly Dictionary<ReconChunkKey, Target> _targets = new Dictionary<ReconChunkKey, Target>();

		public ICodec<List<RadiationChunkRecord>> SnapshotCodec => RadiationChunkCodec.Instance;

		public IReadOnlyList<int> GetKnownWorldIds()
		{
			return ReconWorlds.GetKnownWorldIds();
		}

		public IReadOnlyList<RadiationChunkRecord> CaptureHostRecords()
		{
			var result = new List<RadiationChunkRecord>();
			var worlds = GetKnownWorldIds();
			for (int i = 0; i < worlds.Count; i++)
			{
				var chunks = ReconWorlds.GetWorldChunks(worlds[i]);
				for (int j = 0; j < chunks.Count; j++)
				{
					TryCaptureChunk(chunks[j], null, out var record);
					result.Add(record);
				}
			}
			return result;
		}

		public IReadOnlyList<LocalPresenceDescriptor<long>> CaptureLocalPresence()
		{
			var result = new List<LocalPresenceDescriptor<long>>(_targets.Count);
			foreach (var kvp in _targets)
			{
				result.Add(new LocalPresenceDescriptor<long>
				{
					Key = kvp.Key.ToLong(),
					Hash = kvp.Value.Hash,
					Chunks = new[] { kvp.Key },
				});
			}
			return result;
		}

		public long GetKey(RadiationChunkRecord record)
		{
			return GetChunk(record).ToLong();
		}

		public IReadOnlyList<ReconChunkKey> GetChunkKeys(RadiationChunkRecord record)
		{
			return new[] { GetChunk(record) };
		}

		public ulong HashKey(long key)
		{
			var builder = ChunkPresenceHashBuilder.Create();
			builder.AddInt((int)key);
			builder.AddInt((int)(key >> 32));
			return builder.Finish();
		}

		public ulong HashRecord(RadiationChunkRecord record)
		{
			var builder = ChunkPresenceHashBuilder.Create();
			for (int i = 0; i < record.Bands.Length; i++)
				builder.AddByte(record.Bands[i]);
			return builder.Finish();
		}

		public bool IsChunkSuppressedOnClient(ReconChunkKey chunk)
		{
			if (WorldChunkHelper.IsChunkFullyFogged(chunk.WorldId, chunk.ChunkX, chunk.ChunkY))
				return true;
			if (ClusterManager.Instance != null && ClusterManager.Instance.activeWorldId != chunk.WorldId)
				return true;
			if (!WorldStateSyncer.TryGetLocalViewport(out var viewport, ChunkSize))
				return true;

			int x = chunk.ChunkX * ChunkSize;
			int y = chunk.ChunkY * ChunkSize;
			return x + ChunkSize <= viewport.xMin || x >= viewport.xMax
				|| y + ChunkSize <= viewport.yMin || y >= viewport.yMax;
		}

		public void ApplyChunkSnapshot(ReconChunkKey chunk, IReadOnlyList<RadiationChunkRecord> records)
		{
			for (int i = 0; i < records.Count; i++)
			{
				if (GetChunk(records[i]) == chunk)
					SetTarget(records[i]);
			}
		}

		internal void SetTarget(RadiationChunkRecord record)
		{
			_targets[GetChunk(record)] = new Target { Record = record, Hash = HashRecord(record) };
		}

		internal void ClearTargets()
		{
			_targets.Clear();
		}

		// true if something changed
		internal static bool TryCaptureChunk(ReconChunkKey chunk, byte[] previous, out RadiationChunkRecord record)
		{
			byte[] bands = previous;
			for (int local = 0; local < RadiationChunkCodec.CellsPerChunk; local++)
			{
				if (!WorldTilePresenceDomain.TryGetChunkCell(chunk, local, out int cell))
					continue;
				float rads = Grid.Radiation[cell];
				if (RadiationBands.Contains(previous != null ? previous[local] : (byte)0, rads))
					continue;

				if (bands == previous)
					bands = previous != null ? (byte[])previous.Clone() : new byte[RadiationChunkCodec.CellsPerChunk];
				bands[local] = RadiationBands.FromRads(rads);
			}

			record = new RadiationChunkRecord
			{
				WorldId = chunk.WorldId,
				ChunkX = chunk.ChunkX,
				ChunkY = chunk.ChunkY,
				Bands = bands ?? new byte[RadiationChunkCodec.CellsPerChunk],
			};
			return bands != previous;
		}

		// The sim only takes deltas and applies them on its next step, so don't call this every tick.
		internal void EnforceTargets()
		{
			foreach (var kvp in _targets)
			{
				if (IsChunkSuppressedOnClient(kvp.Key))
					continue;

				byte[] bands = kvp.Value.Record.Bands;
				for (int local = 0; local < bands.Length; local++)
				{
					if (!WorldTilePresenceDomain.TryGetChunkCell(kvp.Key, local, out int cell))
						continue;
					float current = Grid.Radiation[cell];
					float target = RadiationBands.ToRads(bands[local]);
					bool close = bands[local] == 0
						? RadiationBands.Contains(0, current)
						: Mathf.Abs(current - target) <= target * EnforceTolerance;
					if (!close)
						SimMessages.ModifyRadiationOnCell(cell, target - current);
				}
			}
		}

		private static ReconChunkKey GetChunk(RadiationChunkRecord record)
		{
			return new ReconChunkKey(record.WorldId, record.ChunkX, record.ChunkY);
		}
	}
}
