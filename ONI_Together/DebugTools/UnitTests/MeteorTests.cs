using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Components;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class MeteorTests
	{
		[UnitTest(name: "Meteor showers: roundtrip and malformed data", category: "OxySync")]
		public static UnitTestResult Roundtrip()
		{
			var shower = new MeteorSyncer.Shower { EventId = "MeteorShowerIronEvent", WorldId = 3, Phase = MeteorSyncer.Bombarding, TravelTime = -1f, RunTime = 600f, BombardTime = 12.5f, SnoozeTime = 0f };
			byte[] blob = MeteorSyncer.Encode(new List<MeteorSyncer.Shower> { shower });
			if (!MeteorSyncer.TryDecode(blob, out var copy) || copy.Count != 1 || !copy[0].Equals(shower))
				return UnitTestResult.Fail("The shower changed on the way");
			System.Array.Resize(ref blob, blob.Length - 1);
			if (MeteorSyncer.TryDecode(blob, out _) || MeteorSyncer.TryDecode(null, out _))
				return UnitTestResult.Fail("Malformed data was accepted");
			return UnitTestResult.Pass("Showers survive the way to the client");
		}
	}
}
