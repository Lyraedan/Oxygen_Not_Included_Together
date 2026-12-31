using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Components;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class GermTests
	{
		[UnitTest(name: "Germs: roundtrip, tolerance and malformed data", category: "OxySync")]
		public static UnitTestResult Roundtrip()
		{
			var germs = new Dictionary<int, GermSyncer.Germs>
			{
				[-1234] = new GermSyncer.Germs { Disease = 1, Count = 100000 },
				[99] = new GermSyncer.Germs { Disease = 0, Count = 5 },
			};
			var copy = new Dictionary<int, GermSyncer.Germs>();
			byte[] blob = GermSyncer.Encode(germs);
			if (!GermSyncer.TryDecode(blob, copy) || copy.Count != 2 || copy[-1234].Count != 100000 || copy[99].Disease != 0)
				return UnitTestResult.Fail("The germs changed on the way");
			copy[-1234] = new GermSyncer.Germs { Disease = 1, Count = 105000 };
			if (GermSyncer.HasChanged(germs, copy))
				return UnitTestResult.Fail("A small difference was sent");
			copy[-1234] = new GermSyncer.Germs { Disease = 1, Count = 120000 };
			if (!GermSyncer.HasChanged(germs, copy))
				return UnitTestResult.Fail("A big difference was not noticed");
			if (!GermSyncer.TryDecode(GermSyncer.Encode(new Dictionary<int, GermSyncer.Germs>()), copy) || copy.Count != 0)
				return UnitTestResult.Fail("A clean colony has to clear everything");
			System.Array.Resize(ref blob, blob.Length - 1);
			if (GermSyncer.TryDecode(blob, copy) || GermSyncer.TryDecode(null, copy) || GermSyncer.TryDecode(new byte[0], copy))
				return UnitTestResult.Fail("Malformed data was accepted");
			return UnitTestResult.Pass("Germs survive the way to the client");
		}
	}
}
