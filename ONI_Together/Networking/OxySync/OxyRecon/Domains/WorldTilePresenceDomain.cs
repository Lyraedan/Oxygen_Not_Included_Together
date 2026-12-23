using System;
using System.Collections.Generic;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Codecs.Tiles;
using ONI_Together.Networking.OxySync.Components;
using Shared.OxySync;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.OxyRecon
{
	internal struct WorldTileApplyResult
	{
		public int Expected;
		public int Removed;
		public int Spawned;
		public int Updated;
		public int Skipped;
	}

	internal sealed class WorldTilePresenceDomain : IReconciliationDomain<int, WorldTileCellRecord>
	{
		private const int ChunkSize = 16;

		public IReadOnlyList<int> GetKnownWorldIds()
		{
			return ReconWorlds.GetKnownWorldIds();
		}

		public IReadOnlyList<WorldTileCellRecord> CaptureHostRecords()
		{
			var result = new List<WorldTileCellRecord>();
			if (Grid.WidthInCells <= 0 || Grid.HeightInCells <= 0)
				return result;

			for (int cell = 0; cell < Grid.CellCount; cell++)
			{
				if (!TryGetNaturalCell(cell, out int worldId))
					continue;
				result.Add(CaptureCellRecord(cell, worldId));
			}
			return result;
		}

		public IReadOnlyList<LocalPresenceDescriptor<int>> CaptureLocalPresence()
		{
			var result = new List<LocalPresenceDescriptor<int>>();
			if (Grid.WidthInCells <= 0 || Grid.HeightInCells <= 0)
				return result;

			for (int cell = 0; cell < Grid.CellCount; cell++)
			{
				if (!TryGetNaturalCell(cell, out int worldId))
					continue;
				var record = CaptureCellRecord(cell, worldId);
				result.Add(new LocalPresenceDescriptor<int>
				{
					Key = record.Cell,
					Hash = HashRecord(record),
					Chunks = GetChunkKeys(record),
				});
			}
			return result;
		}

		public int GetKey(WorldTileCellRecord record)
		{
			return record.Cell;
		}

		public IReadOnlyList<ReconChunkKey> GetChunkKeys(WorldTileCellRecord record)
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

		public ulong HashRecord(WorldTileCellRecord record)
		{
			var builder = ChunkPresenceHashBuilder.Create();
			builder.AddInt(record.WorldId);
			builder.AddInt(record.Cell);
			builder.AddInt(record.ElementIdx);
			return builder.Finish();
		}

		public ICodec<List<WorldTileCellRecord>> SnapshotCodec => WorldTileChunkCodec.Instance;

		public bool IsChunkSuppressedOnClient(ReconChunkKey chunk)
		{
			if (WorldChunkHelper.IsChunkFullyFogged(chunk.WorldId, chunk.ChunkX, chunk.ChunkY))
				return true;
			if (ClusterManager.Instance != null && ClusterManager.Instance.activeWorldId != chunk.WorldId)
				return true;
			if (!WorldStateSyncer.TryGetLocalViewport(out var viewport, 16))
				return true;

			int x0 = chunk.ChunkX * ChunkSize;
			int y0 = chunk.ChunkY * ChunkSize;
			int x1 = x0 + ChunkSize;
			int y1 = y0 + ChunkSize;
			return x1 <= viewport.xMin || x0 >= viewport.xMax
				|| y1 <= viewport.yMin || y0 >= viewport.yMax;
		}

		public void ApplyChunkSnapshot(ReconChunkKey chunk, IReadOnlyList<WorldTileCellRecord> records)
		{
			long start = System.Diagnostics.Stopwatch.GetTimestamp();
			int expected = 0, removed = 0, spawned = 0, updated = 0;
			var present = new bool[ChunkSize * ChunkSize];
			var elements = new ushort[ChunkSize * ChunkSize];
			var masses = new float[ChunkSize * ChunkSize];
			var temperatures = new float[ChunkSize * ChunkSize];
			var diseaseIdx = new byte[ChunkSize * ChunkSize];
			var diseaseCount = new int[ChunkSize * ChunkSize];

			if (records != null)
			{
				for (int i = 0; i < records.Count; i++)
				{
					var record = records[i];
					if (!record.Present || record.WorldId != chunk.WorldId)
						continue;
					int local = GetLocalIndex(record.Cell, chunk);
					if (local < 0 || local >= ChunkSize * ChunkSize)
						continue;
					present[local] = true;
					elements[local] = record.ElementIdx;
					masses[local] = record.Mass;
					temperatures[local] = record.Temperature;
					diseaseIdx[local] = record.DiseaseIdx;
					diseaseCount[local] = record.DiseaseCount;
					expected++;
				}
			}

			bool previousApplying = WorldTileLifecycleSyncer.IsApplyingReconciliation;
			WorldTileLifecycleSyncer.IsApplyingReconciliation = true;
			try
			{
				for (int local = 0; local < ChunkSize * ChunkSize; local++)
				{
					if (!TryGetChunkCell(chunk, local, out int cell))
						continue;
					if (IsBuildingOwnedCell(cell))
						continue;

					bool localPresent = IsNaturalSolidTile(cell, chunk.WorldId);
					if (present[local])
					{
						if (!localPresent)
						{
							if (ApplySolid(cell, elements[local], masses[local], temperatures[local], diseaseIdx[local], diseaseCount[local]))
								spawned++;
						}
						else if (Grid.ElementIdx[cell] != elements[local])
						{
							if (ApplySolid(cell, elements[local], masses[local], temperatures[local], diseaseIdx[local], diseaseCount[local]))
								updated++;
						}
					}
					else if (localPresent)
					{
						RemoveSolid(cell);
						removed++;
					}
				}
			}
			finally
			{
				WorldTileLifecycleSyncer.IsApplyingReconciliation = previousApplying;
			}

			float elapsedMs = (float)((System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0
				/ System.Diagnostics.Stopwatch.Frequency);
			ReconciliationDiagnostics.GetOrCreate(nameof(WorldTilePresenceDomain))
				.RecordReconcile(chunk, expected, removed, spawned, updated, elapsedMs);
		}

		public WorldTileApplyResult ApplyCellChanges(ReconChunkKey chunk, IReadOnlyList<WorldTileCellRecord> changes)
		{
			var result = new WorldTileApplyResult();
			if (changes == null)
				return result;

			bool previousApplying = WorldTileLifecycleSyncer.IsApplyingReconciliation;
			WorldTileLifecycleSyncer.IsApplyingReconciliation = true;
			try
			{
				for (int i = 0; i < changes.Count; i++)
				{
					var record = changes[i];
					if (record.WorldId != chunk.WorldId)
						continue;
					int cell = record.Cell;
					if (!Grid.IsValidCellInWorld(cell, chunk.WorldId))
						continue;
					if (IsBuildingOwnedCell(cell))
					{
						result.Skipped++;
						continue;
					}

					bool localPresent = IsNaturalSolidTile(cell, chunk.WorldId);
					if (record.Present)
					{
						result.Expected++;
						if (!localPresent)
						{
							if (ApplySolid(cell, record.ElementIdx, record.Mass, record.Temperature, record.DiseaseIdx, record.DiseaseCount))
								result.Spawned++;
						}
						else if (Grid.ElementIdx[cell] != record.ElementIdx)
						{
							if (ApplySolid(cell, record.ElementIdx, record.Mass, record.Temperature, record.DiseaseIdx, record.DiseaseCount))
								result.Updated++;
						}
					}
					else if (localPresent)
					{
						RemoveSolid(cell);
						result.Removed++;
					}
				}
			}
			finally
			{
				WorldTileLifecycleSyncer.IsApplyingReconciliation = previousApplying;
			}
			return result;
		}

		internal static bool IsNaturalSolidTile(int cell, int worldId)
		{
			if (worldId < 0 || !Grid.IsValidCellInWorld(cell, worldId))
				return false;
			if (!Grid.IsSolidCell(cell))
				return false;
			if (Grid.Element == null)
				return false;
			Element element = Grid.Element[cell];
			if (element == null || !element.IsSolid)
				return false;
			return !IsBuildingOwnedCell(cell);
		}

		internal static bool IsNaturalSolidTile(int cell)
		{
			if (!Grid.IsValidCell(cell) || Grid.WorldIdx == null)
				return false;
			int worldId = Grid.WorldIdx[cell];
			if (worldId < 0 || worldId == byte.MaxValue)
				return false;
			return IsNaturalSolidTile(cell, worldId);
		}

		internal static int GetStructuralState(int cell)
		{
			if (!IsNaturalSolidTile(cell))
				return 0;
			return Grid.ElementIdx[cell] + 1;
		}

		internal static bool IsBuildingOwnedCell(int cell)
		{
			if (!Grid.IsValidCell(cell))
				return false;
			if (Grid.Foundation[cell] || Grid.HasDoor[cell])
				return true;
			return HasSolidOccupier(Grid.Objects[cell, (int)ObjectLayer.Building])
				|| HasSolidOccupier(Grid.Objects[cell, (int)ObjectLayer.FoundationTile]);
		}

		private static bool HasSolidOccupier(GameObject go)
		{
			if (go == null)
				return false;
			return go.TryGetComponent<SimCellOccupier>(out var occupier)
				&& occupier != null
				&& occupier.IsVisuallySolid;
		}

		internal static bool TryGetChunkCell(ReconChunkKey chunk, int localIndex, out int cell)
		{
			cell = -1;
			if (localIndex < 0 || localIndex >= ChunkSize * ChunkSize)
				return false;
			if (Grid.WidthInCells <= 0 || Grid.HeightInCells <= 0)
				return false;

			int x = chunk.ChunkX * ChunkSize + (localIndex & 15);
			int y = chunk.ChunkY * ChunkSize + (localIndex >> 4);
			if (x < 0 || y < 0 || x >= Grid.WidthInCells || y >= Grid.HeightInCells)
				return false;

			cell = Grid.XYToCell(x, y);
			return Grid.IsValidCellInWorld(cell, chunk.WorldId);
		}

		internal static int GetLocalIndex(int cell, ReconChunkKey chunk)
		{
			if (!Grid.IsValidCellInWorld(cell, chunk.WorldId))
				return -1;
			Grid.CellToXY(cell, out int x, out int y);
			int lx = x - chunk.ChunkX * ChunkSize;
			int ly = y - chunk.ChunkY * ChunkSize;
			if (lx < 0 || lx >= ChunkSize || ly < 0 || ly >= ChunkSize)
				return -1;
			return ly * ChunkSize + lx;
		}

		internal static WorldTileCellRecord CaptureCellRecord(int cell, int worldId)
		{
			return new WorldTileCellRecord
			{
				WorldId = worldId,
				Cell = cell,
				ElementIdx = Grid.ElementIdx[cell],
				Mass = Grid.Mass[cell],
				Temperature = Grid.Temperature[cell],
				DiseaseIdx = Grid.DiseaseIdx[cell],
				DiseaseCount = Grid.DiseaseCount[cell],
				Present = true,
			};
		}

		private static bool TryGetNaturalCell(int cell, out int worldId)
		{
			worldId = -1;
			if (!Grid.IsValidCell(cell) || Grid.WorldIdx == null)
				return false;
			worldId = Grid.WorldIdx[cell];
			if (worldId < 0 || worldId == byte.MaxValue)
				return false;
			if (!IsNaturalSolidTile(cell, worldId))
			{
				worldId = -1;
				return false;
			}
			return true;
		}

		private static bool ApplySolid(int cell, ushort elementIdx, float mass, float temperature, byte diseaseIdx, int diseaseCount)
		{
			if (elementIdx == ushort.MaxValue
				|| ElementLoader.elements == null
				|| elementIdx >= ElementLoader.elements.Count)
				return false;

			Element element = ElementLoader.elements[elementIdx];
			if (element == null || !element.IsSolid)
				return false;

			if (!IsFinite(mass) || mass < 0f)
				return false;

			if (mass > 0f)
			{
				if (!IsFinite(temperature) || temperature <= 1f)
				{
					float defaultTemperature = element.defaultValues.temperature;
					temperature = IsFinite(defaultTemperature) && defaultTemperature > 1f ? defaultTemperature : 293.15f;
				}
			}
			else
			{
				temperature = 0f;
			}

			SimMessages.ModifyCell(
				cell,
				elementIdx,
				temperature,
				mass,
				diseaseIdx,
				Math.Max(0, diseaseCount),
				SimMessages.ReplaceType.Replace);
			return true;
		}

		private static void RemoveSolid(int cell)
		{
			SimMessages.Dig(cell, -1, skipEvent: true);
		}

		private static bool IsFinite(float value)
		{
			return !float.IsNaN(value) && !float.IsInfinity(value);
		}
	}
}
