using ONI_Together.Networking.OxySync;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class PlayerJoinReconcilerTests
	{
		[UnitTest(name: "Join reconciler: baseline and player join", category: "OxySync")]
		public static UnitTestResult BaselineAndJoin()
		{
			var reconciler = new PlayerJoinReconciler();
			var baseline = new PlayerRosterSnapshot(1, 0, 0);

			if (reconciler.Poll(baseline))
				return UnitTestResult.Fail("First poll should establish the baseline");
			if (reconciler.HasRemotePlayers)
				return UnitTestResult.Fail("Host-only roster should not report remote players");
			if (reconciler.Poll(baseline))
				return UnitTestResult.Fail("Unchanged roster should not reconcile");

			var joined = new PlayerRosterSnapshot(2, 0, 1);
			if (!reconciler.Poll(joined))
				return UnitTestResult.Fail("Player count increase should trigger reconciliation");
			if (!reconciler.HasRemotePlayers || reconciler.RemotePlayerCount != 1)
				return UnitTestResult.Fail("Remote player count was not updated");
			if (reconciler.Poll(joined))
				return UnitTestResult.Fail("Repeated poll of the same roster should not reconcile");

			return UnitTestResult.Pass("Join reconciler detects player joins once");
		}

		[UnitTest(name: "Join reconciler: ready client transition and reset", category: "OxySync")]
		public static UnitTestResult ReadyAndReset()
		{
			var reconciler = new PlayerJoinReconciler();
			var connected = new PlayerRosterSnapshot(2, 0, 1);
			reconciler.Poll(connected);

			var ready = new PlayerRosterSnapshot(2, 1, 1);
			if (!reconciler.Poll(ready))
				return UnitTestResult.Fail("Client ready transition should trigger reconciliation");
			if (reconciler.Poll(ready))
				return UnitTestResult.Fail("Repeated ready state should not reconcile");

			reconciler.Reset();
			if (reconciler.HasRemotePlayers)
				return UnitTestResult.Fail("Reset did not clear remote player state");
			if (reconciler.Poll(ready))
				return UnitTestResult.Fail("First poll after reset should establish a new baseline");

			return UnitTestResult.Pass("Join reconciler handles ready transitions and reset");
		}
	}
}
