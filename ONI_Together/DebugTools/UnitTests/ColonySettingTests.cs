using ONI_Together.Networking.OxySync.Components;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class ColonySettingTests
	{
		[UnitTest(name: "Colony settings: malformed data is rejected", category: "OxySync")]
		public static UnitTestResult MalformedIsRejected()
		{
			// disinfect on, limit 10000, two errand types
			if (!ColonySettingSyncer.IsValid(new byte[] { 1, 0x10, 0x27, 0, 0, 3, 5 }, 2))
				return UnitTestResult.Fail("Valid settings were rejected");
			if (ColonySettingSyncer.IsValid(null, 2) || ColonySettingSyncer.IsValid(new byte[] { 1, 0, 0, 0, 0, 3 }, 2))
				return UnitTestResult.Fail("Wrong length was accepted");
			if (ColonySettingSyncer.IsValid(new byte[] { 1, 0, 0, 0, 0, 3, 6 }, 2))
				return UnitTestResult.Fail("Priority 6 was accepted");
			if (ColonySettingSyncer.IsValid(new byte[] { 1, 0, 0, 0, 0x80, 3, 5 }, 2) || ColonySettingSyncer.IsValid(new byte[] { 1, 0x41, 0x42, 0x0F, 0, 3, 5 }, 2))
				return UnitTestResult.Fail("A limit outside of the slider was accepted");
			return UnitTestResult.Pass("Only valid settings are accepted");
		}
	}
}
