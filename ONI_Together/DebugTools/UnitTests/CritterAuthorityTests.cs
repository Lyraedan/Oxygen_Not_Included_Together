using ONI_Together.Misc;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class CritterAuthorityTests
	{
		[UnitTest(name: "Critter authority: critter prefab classification", category: "Critters")]
		public static UnitTestResult CritterPrefabClassification()
		{
			var hatch = Assets.GetPrefab("Hatch");
			var egg = Assets.GetPrefab("HatchEgg");
			if (hatch == null)
				return UnitTestResult.Fail("Hatch prefab not found");

			if (!CritterSpawnGuard.IsCritter(hatch))
				return UnitTestResult.Fail("Hatch prefab was not classified as a critter");

			if (egg != null && CritterSpawnGuard.IsCritter(egg))
				return UnitTestResult.Fail("HatchEgg prefab was incorrectly classified as a critter");

			if (CritterSpawnGuard.IsCritter(null))
				return UnitTestResult.Fail("Null prefab was classified as a critter");

			return UnitTestResult.Pass("Critter prefab classification distinguishes live critters from eggs and null");
		}
	}
}
