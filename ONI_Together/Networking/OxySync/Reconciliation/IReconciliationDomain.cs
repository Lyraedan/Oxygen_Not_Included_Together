using System.Collections.Generic;

using Shared.OxySync;

namespace ONI_Together.Networking.OxySync.Reconciliation
{
	internal struct LocalPresenceDescriptor<TKey>
	{
		public TKey Key;
		public ulong Hash;
		public IReadOnlyList<ReconChunkKey> Chunks;
	}

	internal interface IReconciliationDomain<TKey, TRecord>
	{
		IReadOnlyList<int> GetKnownWorldIds();
		IReadOnlyList<TRecord> CaptureHostRecords();
		IReadOnlyList<LocalPresenceDescriptor<TKey>> CaptureLocalPresence();
		TKey GetKey(TRecord record);
		IReadOnlyList<ReconChunkKey> GetChunkKeys(TRecord record);
		ulong HashKey(TKey key);
		ulong HashRecord(TRecord record);
		ICodec<List<TRecord>> SnapshotCodec { get; }
		bool IsChunkSuppressedOnClient(ReconChunkKey chunk);
		void ApplyChunkSnapshot(ReconChunkKey chunk, IReadOnlyList<TRecord> records);
	}
}
