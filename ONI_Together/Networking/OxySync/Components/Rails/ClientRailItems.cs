using System.Collections.Generic;
using ONI_Together.DebugTools;
using ONI_Together.Networking.OxySync.Codecs.Rails;
using ONI_Together.Scripts.Creatures;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// Items on the rails of a client. They have no NetId, or the ground item sync would find them
	// when the real item drops off the rail.
	internal sealed class ClientRailItems
	{
		private sealed class Copy
		{
			public Pickupable Pickupable;
			public HandleVector<int>.Handle Handle;
		}

		private readonly Dictionary<int, RailCell> _cells = new Dictionary<int, RailCell>();
		private readonly Dictionary<int, RailItem> _items = new Dictionary<int, RailItem>();
		private readonly Dictionary<int, int> _cellOfItem = new Dictionary<int, int>();
		private readonly Dictionary<int, Copy> _copies = new Dictionary<int, Copy>();
		private readonly HashSet<HandleVector<int>.Handle> _copyHandles = new HashSet<HandleVector<int>.Handle>();
		private readonly HashSet<int> _incomingCells = new HashSet<int>();
		private readonly List<int> _scratch = new List<int>();

		private static SolidConduitFlow Flow => Game.Instance.solidConduitFlow;

		// the objects are already gone with the old world
		public void Clear()
		{
			_cells.Clear();
			_items.Clear();
			_cellOfItem.Clear();
			_copies.Clear();
			_copyHandles.Clear();
			_incomingCells.Clear();
		}

		public void Apply(List<RailItem> items, List<RailCell> cells)
		{
			for (int i = 0; i < items.Count; i++)
			{
				_items[items[i].Id] = items[i];
				if (_copies.TryGetValue(items[i].Id, out var copy) && copy.Pickupable != null)
					ApplyData(copy.Pickupable, items[i], addDisease: false);
			}

			for (int i = 0; i < cells.Count; i++)
				_cells[cells[i].Cell] = cells[i];
			for (int i = 0; i < cells.Count; i++)
				ClaimItem(cells[i]);

			Repair();
			ApplyDirections(cells);
		}

		// The item may still be listed on a rail that is out of view.
		private void ClaimItem(RailCell cell)
		{
			if (cell.ItemId == 0)
				return;
			if (_cellOfItem.TryGetValue(cell.ItemId, out int old) && old != cell.Cell
				&& _cells.TryGetValue(old, out var stale) && stale.ItemId == cell.ItemId)
			{
				stale.ItemId = 0;
				_cells[old] = stale;
			}
			_cellOfItem[cell.ItemId] = cell.Cell;
		}

		// Also runs without new data, in case a rail was built late or an item got destroyed.
		public void Repair()
		{
			var flow = Flow;
			foreach (var cell in _cells.Values)
				Lift(flow, cell);
			DestroyUnused(flow);
			foreach (var cell in _cells.Values)
				Place(flow, cell);
		}

		// The host drops the item, it comes back as a ground item.
		public void OnRailRemoved(int cell)
		{
			_cells.Remove(cell);
			_incomingCells.Remove(cell);
			var flow = Flow;
			var handle = flow.grid[cell].contents.pickupableHandle;
			if (!handle.IsValid())
				return;
			var pickupable = flow.GetPickupable(handle);
			SetHandle(flow, cell, HandleVector<int>.InvalidHandle);
			foreach (var kvp in _copies)
			{
				if (kvp.Value.Handle != handle)
					continue;
				_copies.Remove(kvp.Key);
				break;
			}
			Destroy(flow, handle, pickupable);
		}

		private void Lift(SolidConduitFlow flow, RailCell cell)
		{
			if (!Grid.IsValidCell(cell.Cell))
				return;
			var current = flow.grid[cell.Cell].contents.pickupableHandle;
			if (!current.IsValid())
				return;
			if (cell.ItemId != 0 && _copies.TryGetValue(cell.ItemId, out var wanted)
				&& wanted.Handle == current && wanted.Pickupable != null)
				return;

			var pickupable = flow.GetPickupable(current);
			SetHandle(flow, cell.Cell, HandleVector<int>.InvalidHandle);
			// not one of ours, it came with the save
			if (!_copyHandles.Contains(current))
				Destroy(flow, current, pickupable);
		}

		private void DestroyUnused(SolidConduitFlow flow)
		{
			_scratch.Clear();
			foreach (int id in _items.Keys)
			{
				bool used = _cellOfItem.TryGetValue(id, out int cell)
					&& _cells.TryGetValue(cell, out var state) && state.ItemId == id;
				if (!used || (_copies.TryGetValue(id, out var copy) && copy.Pickupable == null))
					_scratch.Add(id);
			}

			for (int i = 0; i < _scratch.Count; i++)
			{
				int id = _scratch[i];
				bool used = _cellOfItem.TryGetValue(id, out int cell)
					&& _cells.TryGetValue(cell, out var state) && state.ItemId == id;
				if (_copies.TryGetValue(id, out var copy))
				{
					_copies.Remove(id);
					Destroy(flow, copy.Handle, copy.Pickupable);
				}
				if (used)
					continue;
				_items.Remove(id);
				_cellOfItem.Remove(id);
			}
		}

		private void Place(SolidConduitFlow flow, RailCell cell)
		{
			if (cell.ItemId == 0 || !Grid.IsValidCell(cell.Cell) || !flow.HasConduit(cell.Cell))
				return;
			if (_copies.TryGetValue(cell.ItemId, out var copy))
			{
				if (flow.grid[cell.Cell].contents.pickupableHandle != copy.Handle)
					flow.SetContents(cell.Cell, new SolidConduitFlow.ConduitContents(copy.Handle));
				return;
			}

			if (!_items.TryGetValue(cell.ItemId, out var item))
				return;
			var pickupable = Spawn(item, cell.Cell);
			if (pickupable == null)
				return;
			flow.AddPickupable(cell.Cell, pickupable);
			var handle = flow.grid[cell.Cell].contents.pickupableHandle;
			_copies[item.Id] = new Copy { Pickupable = pickupable, Handle = handle };
			_copyHandles.Add(handle);
		}

		private void ApplyDirections(List<RailCell> cells)
		{
			var flow = Flow;
			var soa = flow.soaInfo;
			for (int i = 0; i < cells.Count; i++)
			{
				var cell = cells[i];
				if (!Grid.IsValidCell(cell.Cell))
					continue;
				var conduit = flow.GetConduit(cell.Cell);
				if (conduit.idx == -1)
					continue;
				var direction = (SolidConduitFlow.FlowDirection)cell.Direction;
				soa.SetLastFlowInfo(conduit.idx, direction);
				// the overlay draws moving items at the rail they came from
				int shown = direction == SolidConduitFlow.FlowDirection.None
					? cell.Cell
					: SolidConduitFlow.GetCellFromDirection(cell.Cell, direction);
				soa.initialContents[conduit.idx] = Grid.IsValidCell(shown)
					? flow.GetContents(shown)
					: SolidConduitFlow.ConduitContents.EmptyContents();
				if (direction != SolidConduitFlow.FlowDirection.None && Grid.IsValidCell(shown))
					_incomingCells.Add(shown);
			}

			// Keep destination cells empty in initialContents while a neighbor flows into them
			// so SolidConduitFlowVisualizer does not draw an extra static box alongside the moving one.
			_scratch.Clear();
			foreach (int target in _incomingCells)
			{
				if (!Grid.IsValidCell(target))
				{
					_scratch.Add(target);
					continue;
				}
				var conduit = flow.GetConduit(target);
				if (conduit.idx == -1)
				{
					_scratch.Add(target);
					continue;
				}
				if (HasIncomingFlow(flow, soa, target))
				{
					if (soa.GetLastFlowInfo(conduit.idx).direction == SolidConduitFlow.FlowDirection.None)
						soa.initialContents[conduit.idx] = SolidConduitFlow.ConduitContents.EmptyContents();
				}
				else
				{
					_scratch.Add(target);
					if (soa.GetLastFlowInfo(conduit.idx).direction == SolidConduitFlow.FlowDirection.None)
						soa.initialContents[conduit.idx] = flow.GetContents(target);
				}
			}
			for (int i = 0; i < _scratch.Count; i++)
				_incomingCells.Remove(_scratch[i]);

			// restarts the movement in RenderEveryTick
			flow.lastUpdateTime = Time.time;
		}

		private static bool HasIncomingFlow(SolidConduitFlow flow, SolidConduitFlow.SOAInfo soa, int targetCell)
		{
			for (int d = 1; d <= 4; d++)
			{
				var dir = (SolidConduitFlow.FlowDirection)d;
				int neighbor = SolidConduitFlow.GetCellFromDirection(targetCell, dir);
				if (!Grid.IsValidCell(neighbor))
					continue;
				var conduit = flow.GetConduit(neighbor);
				if (conduit.idx != -1 && soa.GetLastFlowInfo(conduit.idx).direction == SolidConduitFlow.InverseFlow(dir))
					return true;
			}
			return false;
		}

		private static void SetHandle(SolidConduitFlow flow, int cell, HandleVector<int>.Handle handle)
		{
			flow.grid[cell].contents = new SolidConduitFlow.ConduitContents(handle);
			int idx = flow.grid[cell].conduitIdx;
			if (idx != -1)
				flow.soaInfo.initialContents[idx] = flow.grid[cell].contents;
		}

		private void Destroy(SolidConduitFlow flow, HandleVector<int>.Handle handle, Pickupable pickupable)
		{
			// The game frees these in BeginFrame, which doesn't run on clients.
			if (handle.IsValid())
			{
				_copyHandles.Remove(handle);
				flow.conveyorPickupables.Free(handle);
			}
			if (pickupable != null)
				Util.KDestroyGameObject(pickupable.gameObject);
		}

		private static Pickupable Spawn(RailItem item, int cell)
		{
			var prefab = Assets.GetPrefab(new Tag(item.PrefabHash));
			if (prefab == null)
			{
				DebugConsole.LogWarning($"[RailSyncer] No prefab for item {item.PrefabHash} at cell {cell}");
				return null;
			}

			var go = GameUtil.KInstantiate(prefab, Grid.CellToPosCCC(cell, Grid.SceneLayer.SolidConduitContents), Grid.SceneLayer.SolidConduitContents);
			if (!go.TryGetComponent<Pickupable>(out var pickupable) || !go.TryGetComponent<KPrefabID>(out var prefabId))
			{
				Util.KDestroyGameObject(go);
				return null;
			}
			// without this it counts as a ground item and falls down
			prefabId.AddTag(GameTags.Stored);
			if (go.TryGetComponent<CreatureMultiplayerInitializer>(out var initializer))
				initializer.MarkHostSpawned();
			go.SetActive(true);
			ApplyData(pickupable, item, addDisease: true);
			return pickupable;
		}

		private static void ApplyData(Pickupable pickupable, RailItem item, bool addDisease)
		{
			var element = pickupable.PrimaryElement;
			if (element == null)
				return;
			if ((int)element.ElementID != item.ElementId)
				element.SetElement((SimHashes)item.ElementId);
			element.Mass = item.Mass;
			element.Temperature = item.Temperature;
			if (addDisease)
			{
				if (item.DiseaseIdx != byte.MaxValue && item.DiseaseCount > 0)
					element.AddDisease(item.DiseaseIdx, item.DiseaseCount, "Multiplayer Sync");
			}
			else if (element.DiseaseIdx == item.DiseaseIdx && item.DiseaseIdx != byte.MaxValue)
			{
				element.ModifyDiseaseCount(item.DiseaseCount - element.DiseaseCount, "Multiplayer Sync");
			}
		}
	}
}
