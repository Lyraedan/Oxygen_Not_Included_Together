using System.IO;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class DisconnectSnapshotTests
	{
		[UnitTest(name: "Disconnect snapshot: path stays beside active save", category: "Save")]
		public static UnitTestResult PathStaysBesideActiveSave()
		{
			string active = Path.Combine("save_files", "Colony A", "Colony A.sav");
			string expected = Path.Combine("save_files", "Colony A", "Colony A - Disconnect Snapshot.sav");
			string actual = SaveHelper.GetDisconnectSnapshotPath(active, " - Disconnect Snapshot");
			if (actual != expected)
				return UnitTestResult.Fail($"Unexpected snapshot path: {actual}");

			return UnitTestResult.Pass("Snapshot path uses colony folder and snapshot suffix");
		}

		[UnitTest(name: "Disconnect snapshot: sanitizes suffix and rejects active save", category: "Save")]
		public static UnitTestResult SanitizesAndRejectsActiveSave()
		{
			string active = Path.Combine("save_files", "Colony A", "Colony A.sav");
			string sanitized = SaveHelper.GetDisconnectSnapshotPath(active, " - Bad/Name");
			if (sanitized == null || sanitized.Contains("/Name") || sanitized == active)
				return UnitTestResult.Fail($"Invalid suffix was not sanitized: {sanitized}");

			string colliding = SaveHelper.GetDisconnectSnapshotPath(active, string.Empty);
			if (colliding != null)
				return UnitTestResult.Fail("Empty suffix should not produce a snapshot path");

			return UnitTestResult.Pass("Snapshot suffix is sanitized and collisions are rejected");
		}
	}
}
