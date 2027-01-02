using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Codecs.ConduitContents;

namespace ONI_Together.Networking.OxySync.ConduitContents
{
	// Captures and applies the canonical pipe-content state. Client simulations do not
	// run ConduitFlow, so applying here is the only writer on clients.
	internal static class ConduitContentsApplier
	{
		public static bool IsApplying { get; private set; }

		public static ConduitFlow GetFlow(byte conduitType)
		{
			if (Game.Instance == null)
				return null;
			return conduitType == ConduitContentsConstants.Gas
				? Game.Instance.gasConduitFlow
				: Game.Instance.liquidConduitFlow;
		}

		public static int GetLayer(byte conduitType)
		{
			return conduitType == ConduitContentsConstants.Gas
				? (int)ObjectLayer.GasConduit
				: (int)ObjectLayer.LiquidConduit;
		}

		public static int GetCellWorldId(int cell)
		{
			if (!Grid.IsValidCell(cell) || Grid.WorldIdx == null)
				return -1;
			int worldId = Grid.WorldIdx[cell];
			return worldId < 0 || worldId == byte.MaxValue ? -1 : worldId;
		}

		public static bool HasPipe(int cell, byte conduitType)
		{
			if (!Grid.IsValidCell(cell))
				return false;
			return Grid.Objects[cell, GetLayer(conduitType)] != null;
		}

		public static void AppendHostFlowRecords(ConduitFlow flow, byte conduitType, List<ConduitContentsRecord> output)
		{
			if (flow == null || output == null || flow.soaInfo == null)
				return;

			int count = flow.soaInfo.NumEntries;
			for (int i = 0; i < count; i++)
			{
				var conduit = flow.soaInfo.GetConduit(i);
				int cell = conduit.GetCell(flow);
				if (cell < 0 || !Grid.IsValidCell(cell) || !flow.HasConduit(cell))
					continue;
				int worldId = GetCellWorldId(cell);
				if (worldId < 0)
					continue;
				output.Add(CaptureRecord(flow, cell, conduitType, worldId, 0));
			}
		}

		public static ConduitContentsRecord CaptureRecord(ConduitFlow flow, int cell, byte conduitType, int worldId, int version)
		{
			var record = new ConduitContentsRecord
			{
				WorldId = worldId,
				Cell = cell,
				ConduitType = conduitType,
				Version = version,
			};

			var contents = flow.GetContents(cell);
			int massUnits = ConduitContentsConstants.MassToUnits(contents.mass);
			if (massUnits <= 0 || contents.element == SimHashes.Vacuum)
			{
				NormalizeEmptyContents(record);
			}
			else
			{
				record.Element = (int)contents.element;
				record.MassUnits = massUnits;
				record.TemperatureUnits = ConduitContentsConstants.TemperatureToUnits(contents.temperature);
				if (contents.diseaseCount > 0 && contents.diseaseIdx != byte.MaxValue)
				{
					record.DiseaseIdx = contents.diseaseIdx;
					record.DiseaseCount = contents.diseaseCount;
				}
				else
				{
					record.DiseaseIdx = byte.MaxValue;
					record.DiseaseCount = 0;
				}
			}

			var conduit = flow.GetConduit(cell);
			var flowInfo = conduit.idx != -1
				? conduit.GetLastFlowInfo(flow)
				: ConduitFlow.ConduitFlowInfo.DEFAULT;
			int flowMassUnits = ConduitContentsConstants.MassToUnits(flowInfo.contents.mass);
			if (flowInfo.direction == ConduitFlow.FlowDirections.None
				|| flowMassUnits <= 0
				|| flowInfo.contents.element == SimHashes.Vacuum)
			{
				NormalizeEmptyFlow(record);
			}
			else
			{
				record.FlowDirection = (byte)flowInfo.direction;
				record.FlowElement = (int)flowInfo.contents.element;
				record.FlowMassUnits = flowMassUnits;
				record.FlowTemperatureUnits = ConduitContentsConstants.TemperatureToUnits(flowInfo.contents.temperature);
				if (record.FlowTemperatureUnits <= 0)
					record.FlowTemperatureUnits = record.TemperatureUnits;
				if (flowInfo.contents.diseaseCount > 0 && flowInfo.contents.diseaseIdx != byte.MaxValue)
				{
					record.FlowDiseaseIdx = flowInfo.contents.diseaseIdx;
					record.FlowDiseaseCount = flowInfo.contents.diseaseCount;
				}
				else
				{
					record.FlowDiseaseIdx = record.DiseaseIdx;
					record.FlowDiseaseCount = record.DiseaseCount;
				}
			}
			return record;
		}

		private static void NormalizeEmptyContents(ConduitContentsRecord record)
		{
			record.Element = (int)SimHashes.Vacuum;
			record.MassUnits = 0;
			record.TemperatureUnits = 0;
			record.DiseaseIdx = byte.MaxValue;
			record.DiseaseCount = 0;
		}

		private static void NormalizeEmptyFlow(ConduitContentsRecord record)
		{
			record.FlowDirection = (byte)ConduitFlow.FlowDirections.None;
			record.FlowElement = (int)SimHashes.Vacuum;
			record.FlowMassUnits = 0;
			record.FlowTemperatureUnits = 0;
			record.FlowDiseaseIdx = byte.MaxValue;
			record.FlowDiseaseCount = 0;
		}

		public static bool TryApply(ConduitContentsRecord record)
		{
			if (record == null || Game.Instance == null || !Grid.IsValidCell(record.Cell))
				return false;
			if (!ConduitContentsConstants.IsValidConduitType(record.ConduitType))
				return false;

			var flow = GetFlow(record.ConduitType);
			if (flow == null || !HasPipe(record.Cell, record.ConduitType))
				return false;
			if (Grid.WorldIdx != null && Grid.WorldIdx[record.Cell] != record.WorldId)
				return false;

			bool previousApplying = IsApplying;
			IsApplying = true;
			try
			{
				var current = CaptureRecord(flow, record.Cell, record.ConduitType, record.WorldId, 0);
				if (ConduitContentsComparer.CanonicalEquals(current, record))
					return true;

				var syncedContents = new ConduitFlow.ConduitContents(
					(SimHashes)record.Element,
					ConduitContentsConstants.UnitsToMass(record.MassUnits),
					ConduitContentsConstants.UnitsToTemperature(record.TemperatureUnits),
					record.DiseaseIdx,
					record.DiseaseCount);
				flow.SetContents(record.Cell, syncedContents);

				// ConduitFlowVisualizer reads SOA initialContents/lastFlowInfo, not only
				// the grid/node contents. Keep both sides of the visualizer state aligned.
				// Decomp: ConduitFlow.SetContents / ConduitFlowVisualizer.RunItem.
				var conduit = flow.GetConduit(record.Cell);
				if (conduit.idx != -1)
				{
					var soa = flow.soaInfo;
					soa.initialContents[conduit.idx] = syncedContents;
					soa.ResetLastFlowInfo(conduit.idx);
					if (record.FlowDirection != (byte)ConduitFlow.FlowDirections.None
						&& record.FlowMassUnits > 0)
					{
						float flowTemp = record.FlowTemperatureUnits > 0
							? ConduitContentsConstants.UnitsToTemperature(record.FlowTemperatureUnits)
							: syncedContents.temperature;
						byte flowDiseaseIdx = record.FlowDiseaseIdx != byte.MaxValue && record.FlowDiseaseCount > 0
							? record.FlowDiseaseIdx
							: syncedContents.diseaseIdx;
						int flowDiseaseCount = record.FlowDiseaseIdx != byte.MaxValue && record.FlowDiseaseCount > 0
							? record.FlowDiseaseCount
							: syncedContents.diseaseCount;
						var movedContents = new ConduitFlow.ConduitContents(
							(SimHashes)record.FlowElement,
							ConduitContentsConstants.UnitsToMass(record.FlowMassUnits),
							flowTemp,
							flowDiseaseIdx,
							flowDiseaseCount);
						soa.SetLastFlowInfo(conduit.idx, (ConduitFlow.FlowDirections)record.FlowDirection, ref movedContents);
					}
				}
				return true;
			}
			catch
			{
				return false;
			}
			finally
			{
				IsApplying = previousApplying;
			}
		}

		public static void Clear(ConduitContentsKey key)
		{
			if (Game.Instance == null || !Grid.IsValidCell(key.Cell))
				return;
			var flow = GetFlow(key.ConduitType);
			if (flow == null || !HasPipe(key.Cell, key.ConduitType))
				return;

			bool previousApplying = IsApplying;
			IsApplying = true;
			try
			{
				flow.SetContents(key.Cell, ConduitFlow.ConduitContents.Empty);
				var conduit = flow.GetConduit(key.Cell);
				if (conduit.idx != -1)
				{
					var soa = flow.soaInfo;
					soa.initialContents[conduit.idx] = ConduitFlow.ConduitContents.Empty;
					soa.ResetLastFlowInfo(conduit.idx);
				}
			}
			catch
			{
				// Leave the client's previous visual state intact on failure.
			}
			finally
			{
				IsApplying = previousApplying;
			}
		}
	}
}
