using System.Collections.Generic;
using System.Reflection;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Codecs.Entities;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.OxySync.OxyRecon;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class EntityReconciliationTests
	{
		[UnitTest(name: "EntityReconRecordListCodec: roundtrip and malformed rejection", category: "OxySync")]
		public static UnitTestResult RecordCodecRoundtrip()
		{
			var records = new List<EntityReconRecord>
			{
				new EntityReconRecord
				{
					NetId = 101,
					WorldId = 2,
					Position = new Vector3(4.5f, 6.25f, -1f),
					Kind = EntityReconKind.Duplicant,
					PrefabTag = "Minion",
					PersonalityHash = 0x1234567,
					Name = "Meep",
					NameStringKey = "MEEP",
					GenderStringKey = "M",
					StickerType = "sticker_basic",
					VoiceIdx = 2,
					ArrivalTime = 12.5f,
					Mass = 30f,
					Temperature = 293.15f,
					DiseaseIdx = 3,
					DiseaseCount = 42
				},
				new EntityReconRecord
				{
					NetId = 202,
					WorldId = 2,
					Position = new Vector3(9f, 4f, 0f),
					Kind = EntityReconKind.Critter,
					PrefabTag = "Hatch",
					DiseaseIdx = byte.MaxValue
				},
				new EntityReconRecord
				{
					NetId = 303,
					WorldId = 5,
					Position = new Vector3(1f, 2f, 0f),
					Kind = EntityReconKind.Egg,
					PrefabTag = "HatchEgg",
					DiseaseIdx = byte.MaxValue
				}
			};

			byte[] blob = EntityReconRecordListCodec.Instance.Encode(records);
			if (!EntityReconRecordListCodec.Instance.TryDecode(blob, out var copy) || copy == null)
				return UnitTestResult.Fail("Entity record batch failed to decode");

			if (copy.Count != 3
				|| copy[0].NetId != 101
				|| copy[0].WorldId != 2
				|| copy[0].Kind != EntityReconKind.Duplicant
				|| copy[0].PrefabTag != "Minion"
				|| copy[0].PersonalityHash != 0x1234567
				|| copy[0].Name != "Meep"
				|| copy[0].NameStringKey != "MEEP"
				|| copy[0].GenderStringKey != "M"
				|| copy[0].StickerType != "sticker_basic"
				|| copy[0].VoiceIdx != 2
				|| Mathf.Abs(copy[0].ArrivalTime - 12.5f) > 0.0001f
				|| Mathf.Abs(copy[0].Position.x - 4.5f) > 0.0001f
				|| copy[0].DiseaseIdx != 3
				|| copy[0].DiseaseCount != 42
				|| copy[1].NetId != 202
				|| copy[1].Kind != EntityReconKind.Critter
				|| copy[1].PrefabTag != "Hatch"
				|| copy[2].NetId != 303
				|| copy[2].Kind != EntityReconKind.Egg
				|| copy[2].PrefabTag != "HatchEgg")
			{
				return UnitTestResult.Fail("Entity record batch roundtrip changed data");
			}

			if (EntityReconRecordListCodec.Instance.TryDecode(null, out _))
				return UnitTestResult.Fail("Null entity record blob should not decode");
			if (EntityReconRecordListCodec.Instance.TryDecode(new byte[] { 99, 0, 0 }, out _))
				return UnitTestResult.Fail("Unknown entity record version should not decode");
			if (EntityReconRecordListCodec.Instance.TryDecode(new byte[] { 1, 1, 1 }, out _))
				return UnitTestResult.Fail("Oversized entity record count should not decode");
			if (EntityReconRecordListCodec.Instance.TryDecode(new byte[] { 1, 1, 0, 1 }, out _))
				return UnitTestResult.Fail("Truncated entity record blob should not decode");

			var empty = EntityReconRecordListCodec.Instance.Encode(new List<EntityReconRecord>());
			if (!EntityReconRecordListCodec.Instance.TryDecode(empty, out var emptyCopy)
				|| emptyCopy == null || emptyCopy.Count != 0)
			{
				return UnitTestResult.Fail("Empty entity record batch failed to decode");
			}

			return UnitTestResult.Pass("Entity record codec roundtrips and validates input");
		}

		[UnitTest(name: "EntityPresenceDomain: presence hash ignores volatile fields", category: "OxySync")]
		public static UnitTestResult PresenceHashStability()
		{
			var domain = new EntityPresenceDomain(null);
			var baseline = new EntityReconRecord
			{
				NetId = 555,
				WorldId = 1,
				Position = new Vector3(10f, 20f, 0f),
				Kind = EntityReconKind.Duplicant,
				PrefabTag = "Minion",
				PersonalityHash = 77,
				Name = "Nails",
				NameStringKey = "NAILS",
				GenderStringKey = "F",
				StickerType = "sticker_basic",
				VoiceIdx = 1,
				ArrivalTime = 3f,
				Mass = 20f,
				Temperature = 300f,
				DiseaseIdx = byte.MaxValue
			};

			var moved = baseline;
			moved.Position = new Vector3(999f, -4f, 0f);
			moved.Name = "Renamed";
			moved.Mass = 99f;
			moved.Temperature = 250f;
			moved.VoiceIdx = 3;
			moved.ArrivalTime = 99f;
			moved.DiseaseIdx = 4;
			moved.DiseaseCount = 1000;

			if (domain.HashRecord(baseline) != domain.HashRecord(moved))
				return UnitTestResult.Fail("Volatile entity fields changed the presence hash");

			var differentPrefab = baseline;
			differentPrefab.PrefabTag = "BionicMinion";
			if (domain.HashRecord(baseline) != domain.HashRecord(differentPrefab))
				return UnitTestResult.Fail("Presence hash should depend only on entity existence (NetId)");

			var differentPersonality = baseline;
			differentPersonality.PersonalityHash = 78;
			if (domain.HashRecord(baseline) != domain.HashRecord(differentPersonality))
				return UnitTestResult.Fail("Presence hash should ignore personality identity");

			var chunks = domain.GetChunkKeys(baseline);
			if (chunks == null || chunks.Count != 1
				|| chunks[0].WorldId != 1 || chunks[0].ChunkX != 0 || chunks[0].ChunkY != 0)
			{
				return UnitTestResult.Fail("Entity presence did not use the per-world sentinel chunk");
			}

			if (domain.HashKey(555) == domain.HashKey(556))
				return UnitTestResult.Fail("Different NetIds hashed identically");

			return UnitTestResult.Pass("Entity presence hashes stable identity only");
		}

		[UnitTest(name: "EntityLifecycleSyncer: sync modes and request hierarchy", category: "OxySync")]
		public static UnitTestResult SyncModes()
		{
			var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
			var manifestField = typeof(EntityLifecycleSyncer).GetField("_worldManifestBlob", flags);
			if (manifestField == null)
				return UnitTestResult.Fail("EntityLifecycleSyncer world manifest SyncVar field missing");
			var syncVar = manifestField.GetCustomAttribute<SyncVarAttribute>();
			if (syncVar == null || syncVar.SendMode != (int)PacketSendMode.Reliable)
				return UnitTestResult.Fail("Entity world manifest SyncVar should be Reliable");

			var snapshotPartMethod = typeof(EntityLifecycleSyncer).GetMethod("TargetRpcChunkSnapshotPart", flags);
			if (snapshotPartMethod == null || snapshotPartMethod.GetCustomAttribute<TargetRpcAttribute>()?.SendMode != (int)PacketSendMode.Reliable)
				return UnitTestResult.Fail("Entity chunk snapshot TargetRpc should be Reliable");

			foreach (var methodName in new[]
			{
				"CmdRequestWorldManifest",
				"CmdRequestRegionManifests",
				"CmdRequestChunkManifests",
				"CmdRequestChunkSnapshots",
				"CmdRequestEntityState"
			})
			{
				var method = typeof(EntityLifecycleSyncer).GetMethod(methodName, flags);
				if (method == null)
					return UnitTestResult.Fail($"Missing entity command {methodName}");
				var command = method.GetCustomAttribute<CommandAttribute>();
				if (command == null || command.SendMode != (int)PacketSendMode.Reliable)
					return UnitTestResult.Fail($"{methodName} should be Reliable");
			}

			return UnitTestResult.Pass("Entity lifecycle sync modes and request hierarchy are correct");
		}
	}
}
