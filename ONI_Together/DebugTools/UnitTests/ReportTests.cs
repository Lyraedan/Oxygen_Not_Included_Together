using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Components;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class ReportTests
	{
		[UnitTest(name: "Daily report: roundtrip and malformed data", category: "OxySync")]
		public static UnitTestResult Roundtrip()
		{
			var child = new ReportSyncer.Line { Type = 3, Context = "Meep", Total = 2f, Positive = 5f, Negative = -3f };
			child.Notes.Add(new ReportManager.ReportEntry.Note(5f, "Oxygen"));
			var line = new ReportSyncer.Line { Type = 3, Context = "", Total = 2f, Positive = 5f, Negative = -3f };
			line.Children.Add(child);

			byte[] blob = ReportSyncer.Encode(new List<ReportSyncer.Line> { line });
			if (!ReportSyncer.TryDecode(blob, out var copy) || copy.Count != 1 || copy[0].Children.Count != 1)
				return UnitTestResult.Fail("The report could not be read");
			var result = copy[0].Children[0];
			if (result.Context != "Meep" || result.Positive != 5f || result.Negative != -3f || result.Notes.Count != 1 || result.Notes[0].note != "Oxygen")
				return UnitTestResult.Fail("The report changed on the way");
			if (ReportSyncer.TryDecode(new byte[] { 1, 2, 3 }, out _) || ReportSyncer.TryDecode(null, out _))
				return UnitTestResult.Fail("Malformed data was accepted");
			return UnitTestResult.Pass("The report survives the way to the client");
		}
	}
}
