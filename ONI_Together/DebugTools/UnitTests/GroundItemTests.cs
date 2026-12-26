using System.Collections.Generic;
using System.Reflection;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Codecs.GroundItems;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.OxySync.OxyRecon;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class GroundItemTests
	{
		[UnitTest(name: "GroundItemReconRecordListCodec: roundtrip and malformed rejection", category: "GroundItems")]
		public static UnitTestResult CodecRoundtrip()
		{
			var records = new List<GroundItemReconRecord>
			{
				new GroundItemReconRecord
				{
					NetId = 101,
					WorldId = 2,
					Position = new Vector3(4.5f, 6.25f, 1f),
					PrefabTag = "SandStone",
					IsSubstance = true,
					ElementId = (int)SimHashes.SandStone,
					IsActive = true,
					Mass = 400f,
					Temperature = 293.15f,
					DiseaseIdx = 3,
					DiseaseCount = 42
				},
				new GroundItemReconRecord
				{
					NetId = 202,
					WorldId = 2,
					Position = new Vector3(9f, 4f, 0f),
					PrefabTag = "Meat",
					IsSubstance = false,
					IsActive = true,
					Mass = 1000f,
					Temperature = 280f,
					DiseaseIdx = byte.MaxValue,
					DiseaseCount = 0
				}
			};

			byte[] blob = GroundItemReconRecordListCodec.Instance.Encode(records);
			if (!GroundItemReconRecordListCodec.Instance.TryDecode(blob, out var copy) || copy == null)
				return UnitTestResult.Fail("Ground item record batch failed to decode");

			if (copy.Count != 2
				|| copy[0].NetId != 101
				|| copy[0].WorldId != 2
				|| copy[0].PrefabTag != "SandStone"
				|| !copy[0].IsSubstance
				|| copy[0].ElementId != (int)SimHashes.SandStone
				|| !copy[0].IsActive
				|| Mathf.Abs(copy[0].Mass - 400f) > 0.0001f
				|| Mathf.Abs(copy[0].Temperature - 293.15f) > 0.0001f
				|| copy[0].DiseaseIdx != 3
				|| copy[0].DiseaseCount != 42
				|| copy[1].NetId != 202
				|| copy[1].PrefabTag != "Meat"
				|| copy[1].IsSubstance
				|| Mathf.Abs(copy[1].Position.x - 9f) > 0.0001f)
			{
				return UnitTestResult.Fail("Ground item record batch roundtrip changed data");
			}

			if (GroundItemReconRecordListCodec.Instance.TryDecode(null, out _))
				return UnitTestResult.Fail("Null ground item record blob should not decode");
			if (GroundItemReconRecordListCodec.Instance.TryDecode(new byte[] { 99, 0, 0 }, out _))
				return UnitTestResult.Fail("Unknown ground item record version should not decode");
			if (GroundItemReconRecordListCodec.Instance.TryDecode(new byte[] { 1, 1, 1 }, out _))
				return UnitTestResult.Fail("Truncated ground item record blob should not decode");

			var empty = GroundItemReconRecordListCodec.Instance.Encode(new List<GroundItemReconRecord>());
			if (!GroundItemReconRecordListCodec.Instance.TryDecode(empty, out var emptyCopy)
				|| emptyCopy == null || emptyCopy.Count != 0)
			{
				return UnitTestResult.Fail("Empty ground item record batch failed to decode");
			}

			return UnitTestResult.Pass("Ground item record codec roundtrips and validates input");
		}

		[UnitTest(name: "GroundItemPresenceDomain: presence hash ignores volatile fields", category: "GroundItems")]
		public static UnitTestResult PresenceHashStability()
		{
			var domain = new GroundItemPresenceDomain(null);
			var baseline = new GroundItemReconRecord
			{
				NetId = 555,
				WorldId = 1,
				Position = new Vector3(10f, 20f, 0f),
				PrefabTag = "SandStone",
				IsSubstance = true,
				ElementId = (int)SimHashes.SandStone,
				IsActive = true,
				Mass = 400f,
				Temperature = 293f,
				DiseaseIdx = byte.MaxValue,
				DiseaseCount = 0
			};

			var volatileChanged = baseline;
			volatileChanged.Mass = 25f;
			volatileChanged.Temperature = 380f;
			volatileChanged.DiseaseIdx = 4;
			volatileChanged.DiseaseCount = 1000;

			if (domain.HashRecord(baseline) != domain.HashRecord(volatileChanged))
				return UnitTestResult.Fail("Volatile ground item fields changed the presence hash");

			var differentPrefab = baseline;
			differentPrefab.PrefabTag = "Meat";
			if (domain.HashRecord(baseline) == domain.HashRecord(differentPrefab))
				return UnitTestResult.Fail("Different prefab tags should change the presence hash");

			var differentWorld = baseline;
			differentWorld.WorldId = 2;
			if (domain.HashRecord(baseline) == domain.HashRecord(differentWorld))
				return UnitTestResult.Fail("Different worlds should change the presence hash");

			if (domain.HashKey(555) == domain.HashKey(556))
				return UnitTestResult.Fail("Different NetIds hashed identically");

			return UnitTestResult.Pass("Ground item presence hashes ignore volatile simulation fields");
		}

		[UnitTest(name: "GroundItemLifecycleSyncer: sync modes and request hierarchy", category: "GroundItems")]
		public static UnitTestResult SyncModes()
		{
			var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
			var manifestField = typeof(GroundItemLifecycleSyncer).GetField("_worldManifestBlob", flags);
			if (manifestField == null)
				return UnitTestResult.Fail("GroundItemLifecycleSyncer world manifest SyncVar field missing");
			var syncVar = manifestField.GetCustomAttribute<SyncVarAttribute>();
			if (syncVar == null || syncVar.SendMode != (int)PacketSendMode.Reliable)
				return UnitTestResult.Fail("Ground item world manifest SyncVar should be Reliable");

			var snapshotPartMethod = typeof(GroundItemLifecycleSyncer).GetMethod("TargetRpcChunkSnapshotPart", flags);
			if (snapshotPartMethod == null || snapshotPartMethod.GetCustomAttribute<TargetRpcAttribute>()?.SendMode != (int)PacketSendMode.Reliable)
				return UnitTestResult.Fail("Ground item chunk snapshot TargetRpc should be Reliable");

			foreach (var methodName in new[]
			{
				"CmdRequestWorldManifest",
				"CmdRequestRegionManifests",
				"CmdRequestChunkManifests",
				"CmdRequestChunkSnapshots"
			})
			{
				var method = typeof(GroundItemLifecycleSyncer).GetMethod(methodName, flags);
				if (method == null)
					return UnitTestResult.Fail($"Missing ground item command {methodName}");
				var command = method.GetCustomAttribute<CommandAttribute>();
				if (command == null || command.SendMode != (int)PacketSendMode.Reliable)
					return UnitTestResult.Fail($"{methodName} should be Reliable");
			}

			foreach (var methodName in new[] { "RpcSpawnItem", "RpcRemoveItem" })
			{
				var method = typeof(GroundItemLifecycleSyncer).GetMethod(methodName, flags);
				if (method == null)
					return UnitTestResult.Fail($"Missing ground item client RPC {methodName}");
				var rpc = method.GetCustomAttribute<ClientRpcAttribute>();
				if (rpc == null || rpc.SendMode != (int)PacketSendMode.ReliableImmediate)
					return UnitTestResult.Fail($"{methodName} should be ReliableImmediate");
			}

			return UnitTestResult.Pass("Ground item lifecycle sync modes and request hierarchy are correct");
		}

		[UnitTest(name: "GroundItems: NetworkIdentityRegistry accessible", category: "GroundItems")]
		public static UnitTestResult RegistryAccessible()
		{
			bool found = NetworkIdentityRegistry.TryGetComponent<Pickupable>(-1, out _);
			if (found)
				return UnitTestResult.Fail("NetId -1 should not exist in registry");
			return UnitTestResult.Pass("NetworkIdentityRegistry.TryGetComponent accessible and returns false for unknown NetId");
		}

		[UnitTest(name: "ClearTool.Instance accessible (sweep relay)", category: "GroundItems")]
		public static UnitTestResult ClearToolAccessible()
		{
			if (ClearTool.Instance == null)
				return UnitTestResult.Fail("ClearTool.Instance is null");
			return UnitTestResult.Pass("ClearTool.Instance accessible");
		}
	}
}
