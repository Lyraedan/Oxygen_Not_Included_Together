using ONI_Together.Networking.OxySync.Components;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class IncubatorTests
	{
		[UnitTest(name: "Incubator: state roundtrip and malformed data", category: "OxySync")]
		public static UnitTestResult Roundtrip()
		{
			var state = new IncubatorSyncer.State { OccupantNetId = -42, OccupantPrefab = 7, RequestedTag = int.MinValue, Ordered = true };
			byte[] blob = IncubatorSyncer.Encode(state);
			if (!IncubatorSyncer.TryDecode(blob, out var copy) || !copy.Equals(state))
				return UnitTestResult.Fail("The state changed on the way");
			if (IncubatorSyncer.TryDecode(new byte[blob.Length - 1], out _) || IncubatorSyncer.TryDecode(null, out _))
				return UnitTestResult.Fail("Malformed data was accepted");
			return UnitTestResult.Pass("Occupant and order survive the way to the client");
		}
	}
}
