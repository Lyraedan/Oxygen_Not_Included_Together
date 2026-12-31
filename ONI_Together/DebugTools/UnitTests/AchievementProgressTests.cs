using System.Collections.Generic;
using System.IO;
using ONI_Together.Networking.OxySync.Components;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class AchievementProgressTests
	{
		[UnitTest(name: "Achievement progress: counters and tags roundtrip", category: "OxySync")]
		public static UnitTestResult Roundtrip()
		{
			var counts = new Dictionary<int, int> { [12] = 40, [13] = 0 };
			var tags = new HashSet<Tag> { new Tag("Hatch"), new Tag("Drecko") };
			var stream = new MemoryStream();
			var writer = new BinaryWriter(stream);
			AchievementProgressSyncer.Write(writer, counts);
			AchievementProgressSyncer.Write(writer, tags);
			writer.Flush();
			stream.Position = 0;
			var reader = new BinaryReader(stream);
			var countsCopy = AchievementProgressSyncer.ReadCounts(reader);
			if (countsCopy.Count != 2 || countsCopy[12] != 40 || countsCopy[13] != 0)
				return UnitTestResult.Fail("The counters changed on the way");
			if (!AchievementProgressSyncer.ReadTags(reader).SetEquals(tags) || stream.Position != stream.Length)
				return UnitTestResult.Fail("The tags changed on the way");
			return UnitTestResult.Pass("Progress survives the way to the client");
		}
	}
}
