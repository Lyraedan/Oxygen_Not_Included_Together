using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Components;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class MinionSkillSyncTests
	{
		[UnitTest(name: "MinionSkillSyncer: resume blob roundtrip", category: "OxySync")]
		public static UnitTestResult ResumeBlobRoundtrip()
		{
			var original = new MinionSkillSyncer.ResumeState
			{
				MasteredSkillIds = new List<string> { "Athletics2", "Cooking1" },
				GrantedSkillIds = new List<string> { "Swimming" },
				AptitudesBySkillGroup = new Dictionary<int, float>
				{
					[12345] = 1f,
					[67890] = -0.5f
				},
				CurrentHat = "hat_role_cook_1",
				TargetHat = "hat_role_cook_2"
			};

			byte[] blob = MinionSkillSyncer.EncodeState(original);
			if (!MinionSkillSyncer.TryDecodeState(blob, out var copy) || copy == null)
				return UnitTestResult.Fail("MinionSkillSyncer could not decode its own blob");

			if (copy.MasteredSkillIds.Count != 2
				|| copy.MasteredSkillIds[0] != "Athletics2"
				|| copy.MasteredSkillIds[1] != "Cooking1"
				|| copy.GrantedSkillIds.Count != 1
				|| copy.GrantedSkillIds[0] != "Swimming"
				|| copy.CurrentHat != original.CurrentHat
				|| copy.TargetHat != original.TargetHat)
			{
				return UnitTestResult.Fail("MinionSkillSyncer roundtrip changed skill or hat state");
			}

			if (copy.AptitudesBySkillGroup.Count != 2
				|| !copy.AptitudesBySkillGroup.TryGetValue(12345, out float first)
				|| first != 1f
				|| !copy.AptitudesBySkillGroup.TryGetValue(67890, out float second)
				|| second != -0.5f)
			{
				return UnitTestResult.Fail("MinionSkillSyncer roundtrip changed aptitude state");
			}

			return UnitTestResult.Pass("MinionSkillSyncer resume blob roundtrip OK");
		}

		[UnitTest(name: "MinionSkillSyncer: rejects malformed blob", category: "OxySync")]
		public static UnitTestResult MalformedBlobRejected()
		{
			if (MinionSkillSyncer.TryDecodeState(null, out _))
				return UnitTestResult.Fail("Null blob should not decode");
			if (MinionSkillSyncer.TryDecodeState(new byte[] { 99 }, out _))
				return UnitTestResult.Fail("Unknown blob version should not decode");
			if (MinionSkillSyncer.TryDecodeState(new byte[] { 1, 255, 255, 255, 127 }, out _))
				return UnitTestResult.Fail("Oversized entry count should not decode");

			return UnitTestResult.Pass("MinionSkillSyncer rejects malformed blobs");
		}
	}
}
