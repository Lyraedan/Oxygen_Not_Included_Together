using System.IO;
using ONI_Together.Networking.Packets.Social;
using ONI_Together.Networking.Packets.World;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class MinnowPacketTests
	{
		[UnitTest(name: "MinnowSpawnPacket: serialization roundtrip", category: "Networking")]
		public static UnitTestResult PacketRoundtrip()
		{
			var original = new MinnowSpawnPacket
			{
				NetId = 424242,
				Pos = new UnityEngine.Vector3(12.5f, 34.25f, -1f),
				ArrivalTime = -2075.5f,
				SkillPoints = 3,
				EntityData = new ImmigrantOptionEntry
				{
					EntryType = 0,
					Name = "Minnow",
					PersonalityId = "MINNOW",
					TraitIds = new System.Collections.Generic.List<string> { "AncientKnowledge" },
					SkillAptitudes = new System.Collections.Generic.Dictionary<string, float>(),
					StartingLevels = new System.Collections.Generic.Dictionary<string, int> { ["Construction"] = 7 }
				}
			};

			using var ms = new MemoryStream();
			using var writer = new BinaryWriter(ms);
			original.Serialize(writer);
			ms.Position = 0;
			using var reader = new BinaryReader(ms);
			var copy = new MinnowSpawnPacket();
			copy.Deserialize(reader);

			if (copy.NetId != original.NetId
				|| copy.Pos != original.Pos
				|| copy.ArrivalTime != original.ArrivalTime
				|| copy.SkillPoints != original.SkillPoints
				|| copy.EntityData.Name != original.EntityData.Name
				|| copy.EntityData.PersonalityId != original.EntityData.PersonalityId
				|| copy.EntityData.StartingLevels["Construction"] != 7)
			{
				return UnitTestResult.Fail("MinnowSpawnPacket did not roundtrip");
			}

			return UnitTestResult.Pass("MinnowSpawnPacket roundtrip OK");
		}
	}
}
