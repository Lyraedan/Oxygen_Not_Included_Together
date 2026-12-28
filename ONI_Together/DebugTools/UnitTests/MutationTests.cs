using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Components;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class MutationTests
	{
		[UnitTest(name: "Mutations: catalog roundtrip and malformed data", category: "OxySync")]
		public static UnitTestResult Roundtrip()
		{
			var entries = new List<MutationSyncer.Entry>
			{
				new MutationSyncer.Entry { Species = "MealWood", Mutations = new[] { "bountiful" }, Identified = true },
				new MutationSyncer.Entry { Species = "MealWood", Mutations = new[] { "blooming", "rottenHeaps" } },
			};
			byte[] blob = MutationSyncer.Encode(entries);
			if (!MutationSyncer.TryDecode(blob, out var copy) || copy.Count != 2)
				return UnitTestResult.Fail("The catalog could not be read");
			for (int i = 0; i < copy.Count; i++)
				if (copy[i].Species != entries[i].Species || copy[i].Identified != entries[i].Identified || string.Join(",", copy[i].Mutations) != string.Join(",", entries[i].Mutations))
					return UnitTestResult.Fail($"Entry {i} changed on the way");
			System.Array.Resize(ref blob, blob.Length - 1);
			if (MutationSyncer.TryDecode(blob, out _) || MutationSyncer.TryDecode(null, out _))
				return UnitTestResult.Fail("Malformed data was accepted");
			return UnitTestResult.Pass("Mutations survive the way to the client");
		}
	}
}
