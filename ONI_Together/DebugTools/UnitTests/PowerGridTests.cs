using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Components;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class PowerGridTests
	{
		[UnitTest(name: "Power grid: load roundtrip and malformed data", category: "OxySync")]
		public static UnitTestResult Roundtrip()
		{
			var load = new Dictionary<int, float> { [1234] = 960f, [99] = 0.5f };
			var copy = new Dictionary<int, float>();
			byte[] blob = PowerGridSyncer.Encode(load);
			if (!PowerGridSyncer.TryDecode(blob, copy) || PowerGridSyncer.HasChanged(load, copy))
				return UnitTestResult.Fail("The load changed on the way");
			copy[1234] = 1200f;
			if (!PowerGridSyncer.HasChanged(load, copy))
				return UnitTestResult.Fail("A new load was not noticed");
			System.Array.Resize(ref blob, blob.Length - 1);
			if (PowerGridSyncer.TryDecode(blob, copy) || PowerGridSyncer.TryDecode(null, copy))
				return UnitTestResult.Fail("Malformed data was accepted");
			return UnitTestResult.Pass("The load survives the way to the client");
		}
	}
}
