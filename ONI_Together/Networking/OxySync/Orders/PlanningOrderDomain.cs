using System.Collections.Generic;
using ONI_Together.Networking.OxySync.OxyRecon;
using Shared.OxySync;

namespace ONI_Together.Networking.OxySync.Orders
{
	internal sealed class PlanningOrderDomain : IReconciliationDomain<PlanningOrderKey, PlanningOrderRecord>
	{
		public IReadOnlyList<int> GetKnownWorldIds()
		{
			return ReconWorlds.GetKnownWorldIds();
		}

		public IReadOnlyList<PlanningOrderRecord> CaptureHostRecords()
		{
			return PlanningOrderSyncer.Instance != null
				? PlanningOrderSyncer.Instance.CaptureHostRecords()
				: new List<PlanningOrderRecord>();
		}

		public IReadOnlyList<LocalPresenceDescriptor<PlanningOrderKey>> CaptureLocalPresence()
		{
			return PlanningOrderSyncer.Instance != null
				? PlanningOrderSyncer.Instance.CaptureConfirmedPresence()
				: new List<LocalPresenceDescriptor<PlanningOrderKey>>();
		}

		public PlanningOrderKey GetKey(PlanningOrderRecord record)
		{
			return record.Key;
		}

		public IReadOnlyList<ReconChunkKey> GetChunkKeys(PlanningOrderRecord record)
		{
			if (record == null)
				return new List<ReconChunkKey>();

			var chunk = Grid.IsValidCell(record.Cell)
				? ReconChunkKey.FromCell(record.WorldId, record.Cell)
				: new ReconChunkKey(record.WorldId, 0, 0);
			return new List<ReconChunkKey> { chunk };
		}

		public ulong HashKey(PlanningOrderKey key)
		{
			return PlanningOrderPresenceHash.HashKey(key);
		}

		public ulong HashRecord(PlanningOrderRecord record)
		{
			return PlanningOrderPresenceHash.HashRecord(record);
		}

		public ICodec<List<PlanningOrderRecord>> SnapshotCodec => PlanningOrderSnapshotCodec.Instance;

		public bool IsChunkSuppressedOnClient(ReconChunkKey chunk)
		{
			return WorldChunkHelper.IsChunkFullyFogged(chunk.WorldId, chunk.ChunkX, chunk.ChunkY);
		}

		public void ApplyChunkSnapshot(ReconChunkKey chunk, IReadOnlyList<PlanningOrderRecord> records)
		{
			PlanningOrderSyncer.Instance?.ApplyChunkSnapshot(chunk, records);
		}
	}
}
