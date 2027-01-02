using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Components;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class ArtifactTests
	{
		[UnitTest(name: "Artifacts: roundtrip and malformed data", category: "OxySync")]
		public static UnitTestResult Roundtrip()
		{
			var ids = new List<string> { "artifact_officemug", "artifact_sandstone" };
			if (!ArtifactSyncer.TryDecode(ArtifactSyncer.Encode(1, 4, ids), out int terrestrial, out int space, out var copy)
				|| terrestrial != 1 || space != 4 || string.Join(",", copy) != string.Join(",", ids))
				return UnitTestResult.Fail("The artifacts changed on the way");
			if (!ArtifactSyncer.TryDecode(ArtifactSyncer.Encode(0, 0, new List<string>()), out _, out _, out copy) || copy.Count != 0)
				return UnitTestResult.Fail("A colony without artifacts was not accepted");
			if (ArtifactSyncer.TryDecode("", out _, out _, out _) || ArtifactSyncer.TryDecode("a\nb", out _, out _, out _))
				return UnitTestResult.Fail("Malformed data was accepted");
			return UnitTestResult.Pass("Artifacts survive the way to the client");
		}
	}
}
