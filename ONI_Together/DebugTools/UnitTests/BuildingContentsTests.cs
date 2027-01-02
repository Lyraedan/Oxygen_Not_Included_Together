using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Components;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class BuildingContentsTests
	{
		[UnitTest(name: "Building contents: only real changes are sent", category: "OxySync")]
		public static UnitTestResult Changes()
		{
			var water = (0, new Tag("Water"));
			var sent = new Dictionary<(int, Tag), float> { [water] = 100f };
			if (BuildingContentsSyncer.HasChanged(sent, new Dictionary<(int, Tag), float> { [water] = 95f }))
				return UnitTestResult.Fail("A small change was sent");
			if (!BuildingContentsSyncer.HasChanged(sent, new Dictionary<(int, Tag), float> { [water] = 80f }))
				return UnitTestResult.Fail("A big change was missed");
			if (!BuildingContentsSyncer.HasChanged(sent, new Dictionary<(int, Tag), float> { [(1, new Tag("Water"))] = 100f }))
				return UnitTestResult.Fail("A move to another storage was missed");
			if (!BuildingContentsSyncer.HasChanged(sent, new Dictionary<(int, Tag), float>()))
				return UnitTestResult.Fail("An emptied storage was missed");
			return UnitTestResult.Pass("Only real changes are sent");
		}
	}
}
