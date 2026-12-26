using System;
using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Codecs.Rails;
using ONI_Together.Networking.OxySync.Components;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class RailSyncTests
	{
		private static RailItem Item(int id, float temperature = 300f)
		{
			return new RailItem { Id = id, PrefabHash = 7, ElementId = 9, Mass = 20f, Temperature = temperature, DiseaseIdx = byte.MaxValue };
		}

		private static RailCell Cell(int cell, int item, SolidConduitFlow.FlowDirection direction = SolidConduitFlow.FlowDirection.None)
		{
			return new RailCell { Cell = cell, ItemId = item, Direction = (byte)direction };
		}

		[UnitTest(name: "RailBatchCodec: large batches split, stay small and roundtrip", category: "OxySync")]
		public static UnitTestResult SplitRoundtrip()
		{
			var items = new List<RailItem>();
			var cells = new List<RailCell>();
			for (int i = 1; i <= 500; i++)
			{
				items.Add(Item(-i));
				cells.Add(Cell(200000 - i * 37, i % 3 == 0 ? 0 : -i, SolidConduitFlow.FlowDirection.Right));
			}

			var parts = RailBatchCodec.Split(items, cells, reset: true, 800);
			int itemIndex = 0, cellIndex = 0;
			for (int i = 0; i < parts.Count; i++)
			{
				var blob = RailBatchCodec.Instance.Encode(parts[i]);
				if (blob.Length > 800)
					return UnitTestResult.Fail($"Part {i} has {blob.Length} bytes");
				if (!RailBatchCodec.Instance.TryDecode(blob, out var copy))
					return UnitTestResult.Fail($"Part {i} was rejected");
				if (copy.Reset != (i == 0) || copy.IsLast != (i == parts.Count - 1))
					return UnitTestResult.Fail($"Part {i} has wrong flags");
				foreach (var item in copy.Items)
				{
					if (!item.Equals(items[itemIndex++]))
						return UnitTestResult.Fail("Item changed in the roundtrip");
				}
				foreach (var cell in copy.Cells)
				{
					if (!cell.Equals(cells[cellIndex++]))
						return UnitTestResult.Fail("Cell changed in the roundtrip");
				}
			}
			return itemIndex == items.Count && cellIndex == cells.Count
				? UnitTestResult.Pass($"500 rails and items fit in {parts.Count} parts")
				: UnitTestResult.Fail("Entries were lost while splitting");
		}

		[UnitTest(name: "RailBatchCodec: malformed blobs are rejected", category: "OxySync")]
		public static UnitTestResult Malformed()
		{
			var part = RailBatchCodec.Split(new List<RailItem> { Item(5) }, new List<RailCell> { Cell(300, 5) }, true, 800)[0];
			var blob = RailBatchCodec.Instance.Encode(part);
			for (int length = 0; length < blob.Length; length++)
			{
				var cut = new byte[length];
				Array.Copy(blob, cut, length);
				if (RailBatchCodec.Instance.TryDecode(cut, out _))
					return UnitTestResult.Fail($"Blob cut to {length} bytes was accepted");
			}
			blob[0] = 99;
			return RailBatchCodec.Instance.TryDecode(blob, out _) || RailBatchCodec.Instance.TryDecode(null, out _)
				? UnitTestResult.Fail("Wrong version or null was accepted")
				: UnitTestResult.Pass("Malformed rail batches are rejected");
		}

		[UnitTest(name: "RailViewState: only changes are sent", category: "OxySync")]
		public static UnitTestResult ViewDiff()
		{
			var view = new RailViewState();
			var items = new Dictionary<int, RailItem> { [5] = Item(5) };
			string Step(string expected, params RailCell[] visible)
			{
				var changedItems = new List<RailItem>();
				var changedCells = new List<RailCell>();
				view.Diff(new List<RailCell>(visible), items, changedItems, changedCells);
				string actual = $"{changedItems.Count} items, {changedCells.Count} cells";
				return actual == expected ? null : $"expected {expected}, got {actual}";
			}

			var right = SolidConduitFlow.FlowDirection.Right;
			string error = Step("1 items, 2 cells", Cell(10, 5), Cell(11, 0))
				?? Step("0 items, 0 cells", Cell(10, 5), Cell(11, 0))
				?? Step("0 items, 2 cells", Cell(10, 0, right), Cell(11, 5))
				?? Step("0 items, 1 cells", Cell(10, 0), Cell(11, 5));
			if (error == null)
			{
				items[5] = Item(5, 300.5f);
				error = Step("0 items, 0 cells", Cell(10, 0), Cell(11, 5));
			}
			if (error == null)
			{
				items[5] = Item(5, 302f);
				error = Step("1 items, 0 cells", Cell(10, 0), Cell(11, 5));
			}
			// out of view and back again
			error ??= Step("0 items, 0 cells", Cell(10, 0)) ?? Step("1 items, 1 cells", Cell(10, 0), Cell(11, 5));
			return error == null ? UnitTestResult.Pass("Idle rails cost nothing, moves cost two cells") : UnitTestResult.Fail(error);
		}
	}
}
