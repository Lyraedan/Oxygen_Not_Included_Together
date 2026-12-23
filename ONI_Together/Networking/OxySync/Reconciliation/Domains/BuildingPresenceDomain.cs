using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Building;
using ONI_Together.Networking.OxySync.Codecs.Building;
using ONI_Together.Networking.OxySync.Codecs.Reconciliation;
using Shared.OxySync;

namespace ONI_Together.Networking.OxySync.Reconciliation
{
	internal sealed class BuildingPresenceDomain : IReconciliationDomain<BuildingLifecycleKey, BuildingLifecycleRecord>
	{
		public IReadOnlyList<int> GetKnownWorldIds()
		{
			var ids = new List<int>();
			if (ClusterManager.Instance != null)
			{
				var containers = ClusterManager.Instance.WorldContainers;
				for (int i = 0; i < containers.Count; i++)
				{
					var world = containers[i];
					if (world != null)
						ids.Add(world.id);
				}
			}
			return ids;
		}

		public IReadOnlyList<BuildingLifecycleRecord> CaptureHostRecords()
		{
			return BuildingLifecycleApplier.CaptureAllRecords();
		}

		public IReadOnlyList<LocalPresenceDescriptor<BuildingLifecycleKey>> CaptureLocalPresence()
		{
			var records = BuildingLifecycleApplier.CaptureAllRecords();
			var result = new List<LocalPresenceDescriptor<BuildingLifecycleKey>>(records.Count);
			for (int i = 0; i < records.Count; i++)
			{
				var record = records[i];
				if (record == null)
					continue;
				result.Add(new LocalPresenceDescriptor<BuildingLifecycleKey>
				{
					Key = record.Key,
					Hash = BuildingLifecyclePresenceHash.HashRecord(record),
					Chunks = GetChunkKeys(record),
				});
			}
			return result;
		}

		public BuildingLifecycleKey GetKey(BuildingLifecycleRecord record)
		{
			return record.Key;
		}

		public IReadOnlyList<ReconChunkKey> GetChunkKeys(BuildingLifecycleRecord record)
		{
			var buildingChunks = BuildingLifecycleChunks.GetChunkKeys(record);
			if (buildingChunks == null || buildingChunks.Count == 0)
				return new[] { new ReconChunkKey(record.WorldId, 0, 0) };

			var result = new List<ReconChunkKey>(buildingChunks.Count);
			for (int i = 0; i < buildingChunks.Count; i++)
			{
				var chunk = buildingChunks[i];
				result.Add(new ReconChunkKey(chunk.WorldId, chunk.ChunkX, chunk.ChunkY));
			}
			return result;
		}

		public ulong HashKey(BuildingLifecycleKey key)
		{
			return BuildingLifecyclePresenceHash.HashKey(key);
		}

		public ulong HashRecord(BuildingLifecycleRecord record)
		{
			return BuildingLifecyclePresenceHash.HashRecord(record);
		}

		public ICodec<List<BuildingLifecycleRecord>> SnapshotCodec => BuildingLifecycleRecordListCodec.Instance;

		public bool IsChunkSuppressedOnClient(ReconChunkKey chunk)
		{
			return WorldChunkHelper.IsChunkFullyFogged(chunk.WorldId, chunk.ChunkX, chunk.ChunkY);
		}

		public void ApplyChunkSnapshot(ReconChunkKey chunk, IReadOnlyList<BuildingLifecycleRecord> records)
		{
			bool previous = BuildingLifecycleSyncer.IsApplyingLifecycle;
			BuildingLifecycleSyncer.IsApplyingLifecycle = true;
			try
			{
				var list = new List<BuildingLifecycleRecord>(records?.Count ?? 0);
				if (records != null)
				{
					for (int i = 0; i < records.Count; i++)
						list.Add(records[i]);
				}
				var snapshot = new BuildingLifecycleSnapshot { Records = list };
				BuildingLifecycleApplier.ApplyChunkSnapshot(
					new BuildingChunkKey(chunk.WorldId, chunk.ChunkX, chunk.ChunkY), snapshot);
			}
			finally
			{
				BuildingLifecycleSyncer.IsApplyingLifecycle = previous;
			}
		}
	}
}
