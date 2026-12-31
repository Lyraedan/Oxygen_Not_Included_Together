using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Components;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class GeyserTuningTests
	{
		[UnitTest(name: "Geyser tuning: roundtrip and malformed data", category: "OxySync")]
		public static UnitTestResult Roundtrip()
		{
			var tuning = new List<Geyser.GeyserModification>
			{
				new Geyser.GeyserModification { originID = "GeoTuner_1", massPerCycleModifier = 0.2f, temperatureModifier = 10f, modifyElement = true, newElement = SimHashes.Steam },
				new Geyser.GeyserModification { originID = "GeoTuner_2", maxPressureModifier = -1f }
			};
			var data = GeyserTuningSyncer.Encode(tuning);
			if (!GeyserTuningSyncer.TryDecode(data, out var decoded) || decoded.Count != 2 || !decoded[0].Equals(tuning[0]) || !decoded[1].Equals(tuning[1]))
				return UnitTestResult.Fail("Tuning changed on the way");
			if (GeyserTuningSyncer.TryDecode(null, out _) || GeyserTuningSyncer.TryDecode(new byte[0], out _) || GeyserTuningSyncer.TryDecode(new byte[] { 3, 1 }, out _))
				return UnitTestResult.Fail("Malformed data was accepted");
			return UnitTestResult.Pass("Two geotuners arrive unchanged");
		}
	}
}
