using ONI_Together.Networking.OxySync.Components.Tools;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class MoveToTests
	{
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
	}
}
