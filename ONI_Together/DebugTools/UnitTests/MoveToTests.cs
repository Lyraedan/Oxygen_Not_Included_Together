using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components.Tools;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Patches.ToolPatches.Move;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class MoveToTests
	{
		[UnitTest(name: "MoveTo: re-mark guard truth table", category: "MoveTo")]
		public static UnitTestResult RemarkGuardTruthTable()
		{
			if (MovableMoveToPatches.Movable_MoveToLocation_Patch.DecideGuard(false, false)
				!= MovableMoveToPatches.Movable_MoveToLocation_Patch.MoveToLocationGuard.Run)
				return UnitTestResult.Fail("Unmarked movable should run vanilla move");

			if (MovableMoveToPatches.Movable_MoveToLocation_Patch.DecideGuard(true, true)
				!= MovableMoveToPatches.Movable_MoveToLocation_Patch.MoveToLocationGuard.Ignore)
				return UnitTestResult.Fail("Already marked movable with a live marker should keep the existing move");

			if (MovableMoveToPatches.Movable_MoveToLocation_Patch.DecideGuard(true, false)
				!= MovableMoveToPatches.Movable_MoveToLocation_Patch.MoveToLocationGuard.ClearStaleAndRun)
				return UnitTestResult.Fail("Stale marked movable without a live marker should clear and move");

			return UnitTestResult.Pass("MoveTo guard truth table matches intent");
		}

		[UnitTest(name: "MoveTo: re-mark already marked movable does not throw", category: "MoveTo")]
		public static UnitTestResult RemarkAlreadyMarkedMovableDoesNotThrow()
		{
			var selected = SelectTool.Instance?.selected;
			if (selected == null)
				return UnitTestResult.Pass("Select a movable object, then run again");

			if (!selected.TryGetComponent(out Movable movable) || movable == null)
				return UnitTestResult.Pass("Selected object has no Movable");

			if (movable.IsMarkedForMove)
				return UnitTestResult.Pass("Selected object is already marked for move; cancel it and run again");

			int origin = Grid.PosToCell(selected);
			int targetCell = Grid.InvalidCell;
			for (int dx = -4; dx <= 4 && targetCell == Grid.InvalidCell; dx++)
			{
				for (int dy = -4; dy <= 4; dy++)
				{
					if (dx == 0 && dy == 0)
						continue;

					int cell = Grid.OffsetCell(origin, dx, dy);
					if (!Grid.IsValidCell(cell) || !movable.CanMoveTo(cell))
						continue;
					if (Grid.Objects[cell, (int)ObjectLayer.MovePlacer] != null)
						continue;

					targetCell = cell;
					break;
				}
			}

			if (targetCell == Grid.InvalidCell)
				return UnitTestResult.Fail("Could not find an empty destination cell near the selected object");

			movable.MoveToLocation(targetCell);
			try
			{
				if (!movable.IsMarkedForMove)
					return UnitTestResult.Fail("First MoveToLocation did not mark the movable");

				movable.MoveToLocation(targetCell);

				if (!movable.IsMarkedForMove)
					return UnitTestResult.Fail("Re-marking cleared the existing move");
			}
			finally
			{
				var proxy = movable.StorageProxy;
				if (proxy != null && proxy.TryGetComponent(out CancellableMove cancellableMove) && cancellableMove != null)
					cancellableMove.OnCancel(movable);
				if (movable != null && movable.IsMarkedForMove)
					movable.ClearMove();
			}

			return UnitTestResult.Pass("Re-marking an already marked movable kept the existing marker without throwing");
		}

		[UnitTest(name: "MoveTo: critter resolves to the Movable branch", category: "MoveTo")]
		public static UnitTestResult CritterUsesMovableBranch()
		{
			var selected = SelectTool.Instance?.selected;
			if (selected == null)
				return UnitTestResult.Pass("Select a capturable critter, then run again");

			if (selected.GetSMI<MoveToLocationMonitor.Instance>() != null)
				return UnitTestResult.Pass("Selected object is a duplicant-like mover, not a critter");

			if (!selected.TryGetComponent(out Movable movable) || movable == null)
				return UnitTestResult.Fail("Selected object has no Movable; it has no Move To target at all");

			if (!selected.TryGetComponent(out Navigator navigator) || navigator == null)
				return UnitTestResult.Fail("Selected critter has no Navigator; test does not cover the dispatch conflict");

			var kind = MoveToLocationToolSyncer.ResolveMoveTargetKind(navigator, movable, out _);
			if (kind != MoveToLocationToolSyncer.MoveTargetKind.Movable)
				return UnitTestResult.Fail($"Critter resolved to {kind}; a Navigator without a MoveToLocationMonitor must fall through to Movable");

			return UnitTestResult.Pass("Critter has a Navigator without a monitor and resolves to the Movable branch");
		}

		[UnitTest(name: "MoveTo: duplicant resolves to the Navigator branch", category: "MoveTo")]
		public static UnitTestResult DuplicantUsesNavigatorBranch()
		{
			var selected = SelectTool.Instance?.selected;
			if (selected == null)
				return UnitTestResult.Pass("Select a duplicant, then run again");

			if (!selected.TryGetComponent(out Navigator navigator) || navigator == null)
				return UnitTestResult.Fail("Selected object has no Navigator");

			var moveMonitor = navigator.GetSMI<MoveToLocationMonitor.Instance>();
			if (moveMonitor == null)
				return UnitTestResult.Pass("Selected object has no MoveToLocationMonitor, not a duplicant-like mover");

			selected.TryGetComponent(out Movable movable);
			var kind = MoveToLocationToolSyncer.ResolveMoveTargetKind(navigator, movable, out var resolvedMonitor);
			if (kind != MoveToLocationToolSyncer.MoveTargetKind.Navigator || resolvedMonitor != moveMonitor)
				return UnitTestResult.Fail($"Duplicant resolved to {kind}; the owned monitor must win over any Movable");

			return UnitTestResult.Pass("Duplicant with a MoveToLocationMonitor resolves to the Navigator branch");
		}

		[UnitTest(name: "MoveTo: client marker removal clears movable state", category: "MoveTo")]
		public static UnitTestResult ClientMarkerRemovalClearsMovable()
		{
			var selected = SelectTool.Instance?.selected;
			if (selected == null)
				return UnitTestResult.Pass("Select a capturable critter, then run again");

			if (!selected.TryGetComponent(out Movable movable) || movable == null)
				return UnitTestResult.Pass("Selected object has no Movable");

			if (movable.IsMarkedForMove)
				return UnitTestResult.Pass("Selected object is already marked for move; cancel it and run again");

			int origin = Grid.PosToCell(selected);
			int targetCell = Grid.InvalidCell;
			for (int dx = -4; dx <= 4 && targetCell == Grid.InvalidCell; dx++)
			{
				for (int dy = -4; dy <= 4; dy++)
				{
					if (dx == 0 && dy == 0)
						continue;

					int cell = Grid.OffsetCell(origin, dx, dy);
					if (!Grid.IsValidCell(cell) || Grid.Objects[cell, (int)ObjectLayer.MovePlacer] != null)
						continue;
					if (!movable.CanMoveTo(cell))
						continue;

					targetCell = cell;
					break;
				}
			}

			if (targetCell == Grid.InvalidCell)
				return UnitTestResult.Fail("Could not find an empty destination cell near the selected object");

			movable.MoveToLocation(targetCell);
			GameObject marker = Grid.Objects[targetCell, (int)ObjectLayer.MovePlacer];
			if (marker == null)
				return UnitTestResult.Fail("MoveToLocation did not create a marker");
			if (!marker.TryGetComponent(out CancellableMove cancellableMove) || cancellableMove == null)
				return UnitTestResult.Fail("MoveToLocation marker has no CancellableMove");

			var identity = marker.GetComponent<NetworkIdentity>() ?? marker.AddOrGet<NetworkIdentity>();
			if (identity.NetId == 0)
				identity.RegisterIdentity();
			if (identity.NetId == 0)
				return UnitTestResult.Fail("Move-to marker has no NetId");

			bool oldIsHost = MultiplayerSession.IsHost;
			try
			{
				MultiplayerSession.IsHost = false;
				new EntityRemovalPacket { NetId = identity.NetId }.OnDispatched();
			}
			finally
			{
				MultiplayerSession.IsHost = oldIsHost;
			}

			if (movable.IsMarkedForMove)
				return UnitTestResult.Fail("Movable is still marked for move after client marker removal");
			if (selected.HasTag(GameTags.MarkedForMove))
				return UnitTestResult.Fail("MarkedForMove tag is still present after client marker removal");

			return UnitTestResult.Pass("Client marker removal cleared the movable state");
		}
	}
}
