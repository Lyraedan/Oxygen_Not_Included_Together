using System.Collections.Generic;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Codecs.ConduitContents;
using ONI_Together.Networking.OxySync.ConduitContents;
using Shared.OxySync;

namespace ONI_Together.Networking.OxySync.OxyRecon
{
	internal sealed class ConduitContentsDomain : IReconciliationDomain<ConduitContentsKey, ConduitContentsRecord>
	{
		private const int ChunkSize = 16;

		private readonly Dictionary<ConduitContentsKey, ConduitContentsRecord> _targets =
			new Dictionary<ConduitContentsKey, ConduitContentsRecord>();
		private readonly HashSet<ConduitContentsKey> _pendingKeys = new HashSet<ConduitContentsKey>();
		private readonly List<ConduitContentsKey> _removeBuffer = new List<ConduitContentsKey>();
		private readonly List<ConduitContentsKey> _retryBuffer = new List<ConduitContentsKey>();
		private readonly HashSet<ConduitContentsKey> _incomingBuffer = new HashSet<ConduitContentsKey>();

		public IReadOnlyList<int> GetKnownWorldIds()
		{
			return ReconWorlds.GetKnownWorldIds();
		}

		public IReadOnlyList<ConduitContentsRecord> CaptureHostRecords()
		{
			var result = new List<ConduitContentsRecord>();
			if (Game.Instance == null)
				return result;

			ConduitContentsApplier.AppendHostFlowRecords(
				Game.Instance.gasConduitFlow, ConduitContentsConstants.Gas, result);
			ConduitContentsApplier.AppendHostFlowRecords(
				Game.Instance.liquidConduitFlow, ConduitContentsConstants.Liquid, result);
			return result;
		}

		public IReadOnlyList<LocalPresenceDescriptor<ConduitContentsKey>> CaptureLocalPresence()
		{
			var result = new List<LocalPresenceDescriptor<ConduitContentsKey>>(_targets.Count);
			foreach (var kvp in _targets)
			{
				var record = kvp.Value;
				if (record == null)
					continue;
				result.Add(new LocalPresenceDescriptor<ConduitContentsKey>
				{
					Key = record.Key,
					Hash = HashRecord(record),
					Chunks = GetChunkKeys(record),
				});
			}
			return result;
		}

		public ConduitContentsKey GetKey(ConduitContentsRecord record)
		{
			return record.Key;
		}

		public IReadOnlyList<ReconChunkKey> GetChunkKeys(ConduitContentsRecord record)
		{
			int worldId = record.WorldId < 0 ? 0 : record.WorldId;
			if (record.Cell >= 0 && Grid.IsValidCell(record.Cell))
				return new[] { ReconChunkKey.FromCell(worldId, record.Cell) };
			return new[] { new ReconChunkKey(worldId, 0, 0) };
		}

		public ulong HashKey(ConduitContentsKey key)
		{
			var builder = ChunkPresenceHashBuilder.Create();
			builder.AddInt(key.WorldId);
			builder.AddInt(key.Cell);
			builder.AddByte(key.ConduitType);
			return builder.Finish();
		}

		public ulong HashRecord(ConduitContentsRecord record)
		{
			// Version is deliberately excluded: it is an ordering token, not state.
			var builder = ChunkPresenceHashBuilder.Create();
			builder.AddInt(record.WorldId);
			builder.AddInt(record.Cell);
			builder.AddByte(record.ConduitType);
			builder.AddInt(record.Element);
			builder.AddInt(record.MassUnits);
			builder.AddInt(record.TemperatureUnits);
			builder.AddByte(record.DiseaseIdx);
			builder.AddInt(record.DiseaseCount);
			builder.AddByte(record.FlowDirection);
			builder.AddInt(record.FlowElement);
			builder.AddInt(record.FlowMassUnits);
			builder.AddInt(record.FlowTemperatureUnits);
			builder.AddByte(record.FlowDiseaseIdx);
			builder.AddInt(record.FlowDiseaseCount);
			return builder.Finish();
		}

		public ICodec<List<ConduitContentsRecord>> SnapshotCodec => ConduitContentsSnapshotCodec.Instance;

		public bool IsChunkSuppressedOnClient(ReconChunkKey chunk)
		{
			if (WorldChunkHelper.IsChunkFullyFogged(chunk.WorldId, chunk.ChunkX, chunk.ChunkY))
				return true;
			if (ClusterManager.Instance != null && ClusterManager.Instance.activeWorldId != chunk.WorldId)
				return true;
			if (!WorldStateSyncer.TryGetLocalViewport(out var viewport, ChunkSize))
				return true;

			int x0 = chunk.ChunkX * ChunkSize;
			int y0 = chunk.ChunkY * ChunkSize;
			int x1 = x0 + ChunkSize;
			int y1 = y0 + ChunkSize;
			return x1 <= viewport.xMin || x0 >= viewport.xMax
				|| y1 <= viewport.yMin || y0 >= viewport.yMax;
		}

		public void ApplyChunkSnapshot(ReconChunkKey chunk, IReadOnlyList<ConduitContentsRecord> records)
		{
			_incomingBuffer.Clear();
			if (records != null)
			{
				for (int i = 0; i < records.Count; i++)
				{
					var record = records[i];
					if (record == null || record.WorldId != chunk.WorldId)
						continue;
					if (record.Cell < 0 || !Grid.IsValidCell(record.Cell))
						continue;
					if (ReconChunkKey.FromCell(chunk.WorldId, record.Cell) != chunk)
						continue;
					if (!_incomingBuffer.Add(record.Key))
						continue;
					UpsertTarget(record);
				}
			}

			_removeBuffer.Clear();
			foreach (var kvp in _targets)
			{
				if (kvp.Key.WorldId != chunk.WorldId || _incomingBuffer.Contains(kvp.Key))
					continue;
				if (kvp.Key.Cell >= 0 && Grid.IsValidCell(kvp.Key.Cell)
					&& ReconChunkKey.FromCell(kvp.Key.WorldId, kvp.Key.Cell) == chunk)
				{
					_removeBuffer.Add(kvp.Key);
				}
			}
			for (int i = 0; i < _removeBuffer.Count; i++)
			{
				var key = _removeBuffer[i];
				_targets.Remove(key);
				_pendingKeys.Remove(key);
				ConduitContentsApplier.Clear(key);
			}
		}

		public void ApplyDelta(ConduitContentsDelta delta)
		{
			if (delta?.Ops == null)
				return;

			for (int i = 0; i < delta.Ops.Count; i++)
			{
				var op = delta.Ops[i];
				if (op?.Record == null)
					continue;
				var key = op.Record.Key;
				if (op.Kind == ConduitContentsOpKind.Remove)
				{
					if (_targets.TryGetValue(key, out var existing) && existing.Version > op.Record.Version)
						continue;
					_targets.Remove(key);
					_pendingKeys.Remove(key);
					ConduitContentsApplier.Clear(key);
				}
				else
				{
					UpsertTarget(op.Record);
				}
			}
		}

		public void RetryPendingTargets()
		{
			if (_pendingKeys.Count == 0)
				return;
			_retryBuffer.Clear();
			foreach (var key in _pendingKeys)
				_retryBuffer.Add(key);

			for (int i = 0; i < _retryBuffer.Count; i++)
			{
				var key = _retryBuffer[i];
				if (!_targets.TryGetValue(key, out var record) || record == null)
				{
					_pendingKeys.Remove(key);
					continue;
				}
				if (ConduitContentsApplier.TryApply(record))
					_pendingKeys.Remove(key);
			}
		}

		public void ClearTargets()
		{
			_targets.Clear();
			_pendingKeys.Clear();
			_incomingBuffer.Clear();
			_removeBuffer.Clear();
			_retryBuffer.Clear();
		}

		internal bool TryGetTarget(ConduitContentsKey key, out ConduitContentsRecord record)
		{
			return _targets.TryGetValue(key, out record);
		}

		private void UpsertTarget(ConduitContentsRecord record)
		{
			var key = record.Key;
			if (_targets.TryGetValue(key, out var existing) && existing.Version > record.Version)
				return;

			_targets[key] = record;
			if (!ConduitContentsApplier.TryApply(record))
				_pendingKeys.Add(key);
			else
				_pendingKeys.Remove(key);
		}
	}
}
