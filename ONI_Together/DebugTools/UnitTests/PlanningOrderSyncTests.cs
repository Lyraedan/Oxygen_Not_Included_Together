using System;
using System.Collections.Generic;
using System.Reflection;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Orders;
using ONI_Together.Networking.OxySync.OxyRecon;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class PlanningOrderSyncTests
	{
		private static PlanningOrderRecord SampleRecord()
		{
			return new PlanningOrderRecord
			{
				WorldId = 0,
				TargetNetId = 0,
				Cell = 1234,
				Kind = PlanningOrderKind.Dig,
				Version = 7,
				Flags = 3,
				HasPriority = true,
				PriorityClass = 2,
				PriorityValue = 7,
				HasOwner = true,
				OwnerId = 76561198000000001UL,
				OwnerColor = new Color(0.2f, 0.4f, 0.6f, 1f),
			};
		}

		[UnitTest(name: "Planning order codecs round-trip state and commands", category: "OxySync")]
		public static UnitTestResult CodecRoundTrip()
		{
			var record = SampleRecord();
			var entityRecord = SampleRecord();
			entityRecord.TargetNetId = 4242;
			entityRecord.Cell = 0;
			entityRecord.Kind = PlanningOrderKind.Deconstruct;

			var delta = new PlanningOrderDelta { Revision = 12 };
			delta.Ops.Add(PlanningOrderOp.Upsert(record));
			delta.Ops.Add(PlanningOrderOp.Remove(entityRecord.Key, 9));
			byte[] deltaBlob = PlanningOrderDeltaCodec.Instance.Encode(delta);
			if (!PlanningOrderDeltaCodec.Instance.TryDecode(deltaBlob, out var deltaCopy)
				|| deltaCopy.Revision != 12 || deltaCopy.Ops.Count != 2)
				return UnitTestResult.Fail("Delta codec failed to round-trip");

			var upsert = deltaCopy.Ops[0].Record;
			if (upsert.Cell != 1234 || upsert.Kind != PlanningOrderKind.Dig || upsert.Version != 7 || upsert.Flags != 3
				|| !upsert.HasPriority || upsert.PriorityClass != 2 || upsert.PriorityValue != 7
				|| !upsert.HasOwner || upsert.OwnerId != 76561198000000001UL)
				return UnitTestResult.Fail("Delta upsert lost fields");

			if (deltaCopy.Ops[1].Kind != PlanningOrderOpKind.Remove
				|| deltaCopy.Ops[1].Record.TargetNetId != 4242
				|| deltaCopy.Ops[1].Record.Version != 9
				|| deltaCopy.Ops[1].Record.Key != entityRecord.Key)
				return UnitTestResult.Fail("Delta remove lost key");

			var snapshot = new List<PlanningOrderRecord> { record, entityRecord };
			byte[] snapshotBlob = PlanningOrderSnapshotCodec.Instance.Encode(snapshot);
			if (!PlanningOrderSnapshotCodec.Instance.TryDecode(snapshotBlob, out var snapshotCopy)
				|| snapshotCopy.Count != 2)
				return UnitTestResult.Fail("Snapshot codec failed to round-trip");
			if (snapshotCopy[0].Key != record.Key || snapshotCopy[1].Key != entityRecord.Key)
				return UnitTestResult.Fail("Snapshot codec changed keys");

			var negativeEntity = SampleRecord();
			negativeEntity.TargetNetId = -821402006;
			negativeEntity.Cell = 0;
			negativeEntity.Kind = PlanningOrderKind.Capture;
			var negativeSnapshot = new List<PlanningOrderRecord> { negativeEntity };
			byte[] negativeBlob = PlanningOrderSnapshotCodec.Instance.Encode(negativeSnapshot);
			if (!PlanningOrderSnapshotCodec.Instance.TryDecode(negativeBlob, out var negativeCopy)
				|| negativeCopy.Count != 1 || negativeCopy[0].TargetNetId != -821402006)
				return UnitTestResult.Fail("Negative NetId snapshot failed to round-trip");

			var negativeDelta = new PlanningOrderDelta { Revision = 13 };
			negativeDelta.Ops.Add(PlanningOrderOp.Upsert(negativeEntity));
			negativeDelta.Ops.Add(PlanningOrderOp.Remove(negativeEntity.Key, 14));
			byte[] negativeDeltaBlob = PlanningOrderDeltaCodec.Instance.Encode(negativeDelta);
			if (!PlanningOrderDeltaCodec.Instance.TryDecode(negativeDeltaBlob, out var negativeDeltaCopy)
				|| negativeDeltaCopy.Ops.Count != 2
				|| negativeDeltaCopy.Ops[0].Record.TargetNetId != -821402006
				|| negativeDeltaCopy.Ops[1].Record.TargetNetId != -821402006)
				return UnitTestResult.Fail("Negative NetId delta failed to round-trip");

			var batch = new PlanningOrderCommandBatch
			{
				ClientEpoch = 77,
				ClientSeq = 5,
				Ops = new List<PlanningOrderOp> { PlanningOrderOp.Upsert(record), PlanningOrderOp.Remove(entityRecord.Key) },
			};
			byte[] commandBlob = PlanningOrderCommandCodec.Instance.Encode(batch);
			if (!PlanningOrderCommandCodec.Instance.TryDecode(commandBlob, out var batchCopy)
				|| batchCopy.ClientEpoch != 77 || batchCopy.ClientSeq != 5 || batchCopy.Ops.Count != 2)
				return UnitTestResult.Fail("Command codec failed to round-trip");

			return UnitTestResult.Pass("Planning order codecs round-trip");
		}

		[UnitTest(name: "Planning order presence hash tracks order fields, not target cell movement", category: "OxySync")]
		public static UnitTestResult PresenceHashSemantics()
		{
			var record = SampleRecord();
			ulong hash = PlanningOrderPresenceHash.HashRecord(record);
			if (hash == 0)
				return UnitTestResult.Fail("Presence hash should be non-zero");

			var moved = SampleRecord();
			moved.Cell = 9999;
			if (PlanningOrderPresenceHash.HashRecord(moved) != hash)
				return UnitTestResult.Fail("Presence hash should ignore cell movement");

			var priorityChanged = SampleRecord();
			priorityChanged.PriorityValue = 8;
			if (PlanningOrderPresenceHash.HashRecord(priorityChanged) == hash)
				return UnitTestResult.Fail("Presence hash did not change with priority");

			var ownerChanged = SampleRecord();
			ownerChanged.OwnerId = 99UL;
			if (PlanningOrderPresenceHash.HashRecord(ownerChanged) == hash)
				return UnitTestResult.Fail("Presence hash did not change with owner");

			var kindChanged = SampleRecord();
			kindChanged.Kind = PlanningOrderKind.Mop;
			if (PlanningOrderPresenceHash.HashRecord(kindChanged) == hash)
				return UnitTestResult.Fail("Presence hash did not change with order kind");

			if (!PlanningOrderComparer.RecordsEqual(record, moved, ignoreCell: true))
				return UnitTestResult.Fail("Comparer should ignore cell when requested");
			if (PlanningOrderComparer.RecordsEqual(record, priorityChanged))
				return UnitTestResult.Fail("Comparer should detect priority changes");
			return UnitTestResult.Pass("Planning order presence hash semantics hold");
		}

		[UnitTest(name: "Planning order domain maps records to a single chunk", category: "OxySync")]
		public static UnitTestResult DomainChunkMapping()
		{
			var record = SampleRecord();
			record.Cell = 80;
			var domain = new PlanningOrderDomain();
			var chunks = domain.GetChunkKeys(record);
			var expected = ReconChunkKey.FromCell(record.WorldId, record.Cell);
			if (chunks == null || chunks.Count != 1 || chunks[0] != expected)
				return UnitTestResult.Fail("Planning order record did not map to its cell chunk");
			var entity = SampleRecord();
			entity.TargetNetId = 55;
			entity.Cell = 81;
			if (domain.GetKey(entity) != entity.Key)
				return UnitTestResult.Fail("Planning order domain key mismatch");
			var chunks2 = domain.GetChunkKeys(entity);
			if (chunks2.Count != 1 || chunks2[0] != ReconChunkKey.FromCell(entity.WorldId, entity.Cell))
				return UnitTestResult.Fail("Entity order did not map to its current cell chunk");
			return UnitTestResult.Pass("Planning order chunk mapping is correct");
		}

		[UnitTest(name: "Planning order syncer wiring uses reliable transport and recon", category: "OxySync")]
		public static UnitTestResult SyncerWiring()
		{
			var type = typeof(PlanningOrderSyncer);
			if (type.GetCustomAttribute<OxyReconSourceAttribute>() == null)
				return UnitTestResult.Fail("PlanningOrderSyncer missing OxyReconSource");

			var flags = BindingFlags.Instance | BindingFlags.NonPublic;
			var manifestField = type.GetField("_worldManifestBlob", flags);
			if (manifestField == null)
				return UnitTestResult.Fail("PlanningOrderSyncer world manifest SyncVar missing");
			var syncVar = manifestField.GetCustomAttribute<SyncVarAttribute>();
			if (syncVar == null || syncVar.SendMode != (int)PacketSendMode.Reliable)
				return UnitTestResult.Fail("World manifest should use Reliable SyncVar");

			var deltaMethod = type.GetMethod("RpcApplyDelta", flags);
			var deltaAttr = deltaMethod?.GetCustomAttribute<ClientRpcAttribute>();
			if (deltaAttr == null || deltaAttr.SendMode != (int)PacketSendMode.Reliable)
				return UnitTestResult.Fail("RpcApplyDelta should use Reliable ClientRpc");
			foreach (var methodName in new[] { "TargetRpcAckOps", "TargetRpcChunkSnapshotPart" })
			{
				var method = type.GetMethod(methodName, flags);
				if (method == null)
					return UnitTestResult.Fail("Missing RPC " + methodName);
				var attr = method.GetCustomAttribute<TargetRpcAttribute>();
				if (attr == null || attr.SendMode != (int)PacketSendMode.Reliable)
					return UnitTestResult.Fail(methodName + " should use Reliable TargetRpc");
			}

			var command = type.GetMethod("CmdApplyOrderOps", flags);
			if (command == null || command.GetCustomAttribute<CommandAttribute>() == null)
				return UnitTestResult.Fail("CmdApplyOrderOps command missing");
			return UnitTestResult.Pass("Planning order syncer wiring is correct");
		}
	}
}
