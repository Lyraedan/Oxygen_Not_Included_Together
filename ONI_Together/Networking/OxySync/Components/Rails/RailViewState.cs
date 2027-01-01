using System;
using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Codecs.Rails;

namespace ONI_Together.Networking.OxySync.Components
{
	// What a player already knows about the rails in view, so only changes are sent.
	internal sealed class RailViewState
	{
		private Dictionary<int, RailCell> _cells = new Dictionary<int, RailCell>();
		private Dictionary<int, RailItem> _items = new Dictionary<int, RailItem>();

		public bool NeedsReset = true;

		public void Diff(List<RailCell> visible, Dictionary<int, RailItem> items, List<RailItem> changedItems, List<RailCell> changedCells)
		{
			var nextCells = new Dictionary<int, RailCell>(visible.Count);
			var nextItems = new Dictionary<int, RailItem>();
			for (int i = 0; i < visible.Count; i++)
			{
				var cell = visible[i];
				nextCells[cell.Cell] = cell;
				if (!_cells.TryGetValue(cell.Cell, out var known) || !known.SameState(cell))
					changedCells.Add(cell);

				if (cell.ItemId == 0)
					continue;
				var item = items[cell.ItemId];
				if (_items.TryGetValue(item.Id, out var sent) && !IsWorthSending(sent, item))
				{
					nextItems[item.Id] = sent;
					continue;
				}
				nextItems[item.Id] = item;
				changedItems.Add(item);
			}
			_cells = nextCells;
			_items = nextItems;
		}

		private static bool IsWorthSending(RailItem sent, RailItem now)
		{
			return sent.PrefabHash != now.PrefabHash
				|| sent.ElementId != now.ElementId
				|| sent.DiseaseIdx != now.DiseaseIdx
				|| Math.Abs(sent.Mass - now.Mass) > 0.01f
				|| Math.Abs(sent.Temperature - now.Temperature) > 1f
				|| Math.Abs((long)sent.DiseaseCount - now.DiseaseCount) > Math.Max(100, sent.DiseaseCount / 10);
		}
	}
}
