using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Components;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class AttributeLevelTests
	{
		[UnitTest(name: "Attribute levels: roundtrip and malformed data", category: "OxySync")]
		public static UnitTestResult Roundtrip()
		{
			var entries = new List<AttributeLevelSyncer.Entry>
			{
				new AttributeLevelSyncer.Entry { Attribute = -123456, Level = 0, Percent = 100 },
				new AttributeLevelSyncer.Entry { Attribute = 654321, Level = 20, Percent = 7 },
			};
			byte[] blob = AttributeLevelSyncer.Encode(entries);
			if (!AttributeLevelSyncer.TryDecode(blob, out var copy) || copy.Count != entries.Count)
				return UnitTestResult.Fail("Valid levels were rejected");
			for (int i = 0; i < entries.Count; i++)
			{
				if (!entries[i].Equals(copy[i]))
					return UnitTestResult.Fail($"Entry {i} changed on the way");
			}
			if (AttributeLevelSyncer.TryDecode(new byte[blob.Length - 1], out _) || AttributeLevelSyncer.TryDecode(null, out _))
				return UnitTestResult.Fail("Malformed data was accepted");
			return UnitTestResult.Pass("Levels survive the way to the client");
		}
	}
}
