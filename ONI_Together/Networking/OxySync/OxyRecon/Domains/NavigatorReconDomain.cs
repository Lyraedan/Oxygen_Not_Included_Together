using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Codecs.Navigation;
using ONI_Together.Networking.OxySync.Components;
using Shared.OxySync;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.OxyRecon
{
	internal sealed class NavigatorReconDomain : IReconciliationDomain<int, NavigatorStateData>
	{
		private readonly NavigatorReconciliationSyncer _owner;

		public NavigatorReconDomain(NavigatorReconciliationSyncer owner)
		{
			_owner = owner;
		}

		public IReadOnlyList<int> GetKnownWorldIds()
		{
			return ReconWorlds.GetKnownWorldIds();
		}

		public IReadOnlyList<NavigatorStateData> CaptureHostRecords()
		{
			return _owner.CaptureHostRecords();
		}

		public IReadOnlyList<LocalPresenceDescriptor<int>> CaptureLocalPresence()
		{
			return _owner.CaptureLocalPresence();
		}

		public int GetKey(NavigatorStateData record)
		{
			return record.NetId;
		}

		public IReadOnlyList<ReconChunkKey> GetChunkKeys(NavigatorStateData record)
		{
			int worldId = record.WorldId < 0 ? 0 : record.WorldId;
			if (record.Cell >= 0 && Grid.WidthInCells > 0 && Grid.HeightInCells > 0)
				return new[] { ReconChunkKey.FromCell(worldId, record.Cell) };
			return new[] { new ReconChunkKey(worldId, 0, 0) };
		}

		public ulong HashKey(int key)
		{
			var builder = ChunkPresenceHashBuilder.Create();
			builder.AddInt(key);
			return builder.Finish();
		}

		public ulong HashRecord(NavigatorStateData record)
		{
			var builder = ChunkPresenceHashBuilder.Create();
			builder.AddInt(record.NetId);
			builder.AddInt(record.WorldId);
			if (!(record.State == NavigatorSyncStateKind.Moving && record.HasTransition))
				builder.AddInt(record.Cell);
			builder.AddInt(record.State);
			builder.AddInt(record.NavType);
			builder.AddInt(record.Facing);
			builder.AddInt(record.HasTransition ? 1 : 0);
			if (record.HasTransition)
			{
				builder.AddInt(record.TransitionX);
				builder.AddInt(record.TransitionY);
				builder.AddInt(record.StartNavType);
				builder.AddInt(record.EndNavType);
				builder.AddInt(record.AnimHash);
				int targetCell = Grid.PosToCell(record.TargetPosition);
				builder.AddInt(targetCell);
			}
			return builder.Finish();
		}

		public ICodec<List<NavigatorStateData>> SnapshotCodec => NavigatorReconRecordListCodec.Instance;

		public bool IsChunkSuppressedOnClient(ReconChunkKey chunk)
		{
			return false;
		}

		public void ApplyChunkSnapshot(ReconChunkKey chunk, IReadOnlyList<NavigatorStateData> records)
		{
			_owner?.ReconcileRecords(records);
		}
	}
}
