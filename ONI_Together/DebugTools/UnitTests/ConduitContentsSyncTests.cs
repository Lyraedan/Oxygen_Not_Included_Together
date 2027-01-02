using System;
using System.Collections.Generic;
using System.Reflection;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync;
using ONI_Together.Networking.OxySync.Codecs.ConduitContents;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.OxySync.OxyRecon;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class ConduitContentsSyncTests
	{
		private static ConduitContentsRecord SampleRecord(int cell = 80, int version = 1)
		{
			return new ConduitContentsRecord
			{
				WorldId = 0,
				Cell = cell,
				ConduitType = ConduitContentsConstants.Liquid,
				Element = (int)SimHashes.Water,
				MassUnits = 1000,
				TemperatureUnits = 586,
				DiseaseIdx = 1,
				DiseaseCount = 25,
				FlowDirection = (byte)ConduitFlow.FlowDirections.Right,
				FlowElement = (int)SimHashes.Water,
				FlowMassUnits = 500,
				FlowTemperatureUnits = 586,
				FlowDiseaseIdx = 1,
				FlowDiseaseCount = 10,
				Version = version,
			};
		}

		[UnitTest(name: "Conduit contents codecs round-trip snapshots and deltas", category: "OxySync")]
		public static UnitTestResult CodecRoundTrip()
		{
			var record = SampleRecord();
			var snapshotBlob = ConduitContentsSnapshotCodec.Instance.Encode(new List<ConduitContentsRecord> { record });
			if (!ConduitContentsSnapshotCodec.Instance.TryDecode(snapshotBlob, out var snapshot)
				|| snapshot.Count != 1 || snapshot[0].Cell != record.Cell
				|| snapshot[0].MassUnits != record.MassUnits
				|| snapshot[0].FlowDiseaseCount != record.FlowDiseaseCount
				|| snapshot[0].Version != record.Version)
				return UnitTestResult.Fail("Conduit contents snapshot did not round-trip");

			var delta = new ConduitContentsDelta { Revision = 7 };
			delta.Ops.Add(ConduitContentsOp.Upsert(record));
			delta.Ops.Add(ConduitContentsOp.Remove(record.Key, 8));
			var deltaBlob = ConduitContentsDeltaCodec.Instance.Encode(delta);
			if (!ConduitContentsDeltaCodec.Instance.TryDecode(deltaBlob, out var decoded)
				|| decoded.Revision != 7 || decoded.Ops.Count != 2
				|| decoded.Ops[0].Kind != ConduitContentsOpKind.Upsert
				|| decoded.Ops[1].Kind != ConduitContentsOpKind.Remove)
				return UnitTestResult.Fail("Conduit contents delta did not round-trip");

			return UnitTestResult.Pass("Conduit contents codecs round-tripped");
		}

		[UnitTest(name: "Conduit contents codecs accept negative SimHashes", category: "OxySync")]
		public static UnitTestResult CodecAcceptsNegativeSimHashes()
		{
			var record = SampleRecord();
			record.ConduitType = ConduitContentsConstants.Gas;
			record.Element = (int)SimHashes.CarbonGas;
			record.FlowElement = (int)SimHashes.ChlorineGas;

			var snapshotBlob = ConduitContentsSnapshotCodec.Instance.Encode(new List<ConduitContentsRecord> { record });
			if (!ConduitContentsSnapshotCodec.Instance.TryDecode(snapshotBlob, out var decoded)
				|| decoded.Count != 1 || decoded[0].Element != record.Element
				|| decoded[0].FlowElement != record.FlowElement)
				return UnitTestResult.Fail("Snapshot rejected negative SimHashes");

			var delta = new ConduitContentsDelta { Revision = 1 };
			delta.Ops.Add(ConduitContentsOp.Upsert(record));
			var deltaBlob = ConduitContentsDeltaCodec.Instance.Encode(delta);
			if (!ConduitContentsDeltaCodec.Instance.TryDecode(deltaBlob, out var decodedDelta)
				|| decodedDelta.Ops.Count != 1
				|| decodedDelta.Ops[0].Record.Element != record.Element
				|| decodedDelta.Ops[0].Record.FlowElement != record.FlowElement)
				return UnitTestResult.Fail("Delta rejected negative SimHashes");

			return UnitTestResult.Pass("Negative SimHashes values round-tripped");
		}

		[UnitTest(name: "Conduit contents codecs reject malformed blobs", category: "OxySync")]
		public static UnitTestResult CodecRejectsMalformed()
		{
			if (ConduitContentsSnapshotCodec.Instance.TryDecode(null, out _))
				return UnitTestResult.Fail("Null snapshot should not decode");
			if (ConduitContentsDeltaCodec.Instance.TryDecode(new byte[] { 1 }, out _))
				return UnitTestResult.Fail("Truncated delta should not decode");
			if (ConduitContentsSnapshotCodec.Instance.TryDecode(new byte[] { 99, 0, 0, 0, 0 }, out _))
				return UnitTestResult.Fail("Wrong-version snapshot should not decode");

			var good = ConduitContentsDeltaCodec.Instance.Encode(new ConduitContentsDelta());
			var truncated = new byte[good.Length - 1];
			Array.Copy(good, truncated, truncated.Length);
			if (ConduitContentsDeltaCodec.Instance.TryDecode(truncated, out _))
				return UnitTestResult.Fail("Truncated delta should not decode");
			return UnitTestResult.Pass("Malformed conduit contents blobs were rejected");
		}

		[UnitTest(name: "Conduit contents quantization and presence hash are stable", category: "OxySync")]
		public static UnitTestResult QuantizationAndHash()
		{
			if (ConduitContentsConstants.MassToUnits(0.004f) != 0
				|| ConduitContentsConstants.MassToUnits(0.006f) != 1
				|| ConduitContentsConstants.TemperatureToUnits(0.24f) != 0
				|| ConduitContentsConstants.TemperatureToUnits(0.26f) != 1)
				return UnitTestResult.Fail("Expected quantized mass/temperature units");

			var domain = new ConduitContentsDomain();
			var a = SampleRecord();
			var b = SampleRecord();
			b.Version = 99;
			if (domain.HashRecord(a) != domain.HashRecord(b))
				return UnitTestResult.Fail("Hash should ignore record version");

			b.MassUnits++;
			if (domain.HashRecord(a) == domain.HashRecord(b))
				return UnitTestResult.Fail("Hash did not change when canonical contents changed");

			b = SampleRecord();
			b.FlowDiseaseCount++;
			if (domain.HashRecord(a) == domain.HashRecord(b))
				return UnitTestResult.Fail("Hash did not change when flow disease changed");

			return UnitTestResult.Pass("Quantization and hash semantics hold");
		}

		[UnitTest(name: "Conduit contents domain has no reconcile churn after snapshot", category: "OxySync")]
		public static UnitTestResult NoChurnAfterSnapshot()
		{
			if (Grid.WidthInCells <= 0)
				return UnitTestResult.Pass("Grid unavailable; skipped conduit reconciliation test");
			var record = SampleRecord(cell: 80);
			var hostDomain = new ConduitContentsDomain();
			var host = new ChunkReconciliationEngine<ConduitContentsKey, ConduitContentsRecord>(hostDomain);
			host.RebuildHostRecords(new List<ConduitContentsRecord> { record });
			var manifest = host.BuildWorldManifestBlob();

			var clientDomain = new ConduitContentsDomain();
			var client = new ChunkReconciliationEngine<ConduitContentsKey, ConduitContentsRecord>(clientDomain);
			var chunk = ReconChunkKey.FromCell(record.WorldId, record.Cell);
			var mismatches = new List<int>();
			client.ProcessWorldManifestBlob(manifest, mismatches);
			if (mismatches.Count == 0)
				return UnitTestResult.Fail("Missing pipe content record did not flag a mismatch");

			clientDomain.ApplyChunkSnapshot(chunk, new List<ConduitContentsRecord> { record });
			client.RefreshLocalPresence();
			client.ProcessWorldManifestBlob(manifest, mismatches);
			if (mismatches.Count > 0)
				return UnitTestResult.Fail("Applied pipe content snapshot still caused a mismatch");

			return UnitTestResult.Pass("Snapshot application settles reconciliation");
		}

		[UnitTest(name: "Conduit contents domain version-gates deltas and removals", category: "OxySync")]
		public static UnitTestResult VersionGating()
		{
			if (Grid.WidthInCells <= 0)
				return UnitTestResult.Pass("Grid unavailable; skipped conduit delta version test");
			var domain = new ConduitContentsDomain();
			var cell = 80;
			var chunk = ReconChunkKey.FromCell(0, cell);
			var v2 = SampleRecord(cell, 2);
			domain.ApplyChunkSnapshot(chunk, new List<ConduitContentsRecord> { v2 });

			var v1 = SampleRecord(cell, 1);
			v1.MassUnits = 1;
			var oldDelta = new ConduitContentsDelta { Revision = 1 };
			oldDelta.Ops.Add(ConduitContentsOp.Upsert(v1));
			domain.ApplyDelta(oldDelta);
			if (!domain.TryGetTarget(v2.Key, out var stored) || stored.Version != 2)
				return UnitTestResult.Fail("Older upsert overwrote newer target");

			var removeOld = new ConduitContentsDelta { Revision = 2 };
			removeOld.Ops.Add(ConduitContentsOp.Remove(v2.Key, 1));
			domain.ApplyDelta(removeOld);
			if (!domain.TryGetTarget(v2.Key, out _))
				return UnitTestResult.Fail("Older remove deleted newer target");

			var v3 = SampleRecord(cell, 3);
			var newDelta = new ConduitContentsDelta { Revision = 3 };
			newDelta.Ops.Add(ConduitContentsOp.Upsert(v3));
			domain.ApplyDelta(newDelta);
			if (!domain.TryGetTarget(v2.Key, out stored) || stored.Version != 3)
				return UnitTestResult.Fail("Newer upsert did not replace target");

			var removeNew = new ConduitContentsDelta { Revision = 4 };
			removeNew.Ops.Add(ConduitContentsOp.Remove(v3.Key, 4));
			domain.ApplyDelta(removeNew);
			if (domain.TryGetTarget(v3.Key, out _))
				return UnitTestResult.Fail("Newer remove did not delete target");

			return UnitTestResult.Pass("Delta version gating works");
		}

		[UnitTest(name: "Conduit contents syncer wiring uses OxySync and OxyRecon", category: "OxySync")]
		public static UnitTestResult SyncerWiring()
		{
			var type = typeof(ConduitContentsSyncer);
			if (type.GetCustomAttribute<OxyReconSourceAttribute>() == null)
				return UnitTestResult.Fail("ConduitContentsSyncer missing OxyReconSource");
			if (type.GetCustomAttribute<FixedInterestGroupAttribute>() == null)
				return UnitTestResult.Fail("ConduitContentsSyncer missing FixedInterestGroup");
			var priority = type.GetCustomAttribute<SyncPriorityAttribute>();
			if (priority == null || priority.Priority != 250)
				return UnitTestResult.Fail("ConduitContentsSyncer should be priority 250");

			var flags = BindingFlags.Instance | BindingFlags.NonPublic;
			var manifestField = type.GetField("_worldManifestBlob", flags);
			var syncVar = manifestField?.GetCustomAttribute<SyncVarAttribute>();
			if (syncVar == null || syncVar.SendMode != (int)PacketSendMode.Reliable)
				return UnitTestResult.Fail("Conduit contents world manifest should be a reliable SyncVar");

			var deltaMethod = type.GetMethod("RpcApplyDelta", flags);
			var clientRpc = deltaMethod?.GetCustomAttribute<ClientRpcAttribute>();
			if (clientRpc == null || clientRpc.SendMode != (int)PacketSendMode.Reliable)
				return UnitTestResult.Fail("Conduit contents delta should use a reliable ClientRpc");

			var snapshotMethod = type.GetMethod("TargetRpcChunkSnapshotPart", flags);
			var targetRpc = snapshotMethod?.GetCustomAttribute<TargetRpcAttribute>();
			if (targetRpc == null || targetRpc.SendMode != (int)PacketSendMode.Reliable)
				return UnitTestResult.Fail("Conduit contents snapshot should use a reliable TargetRpc");

			var command = type.GetMethod("CmdRequestWorldManifest", flags);
			if (command == null || command.GetCustomAttribute<CommandAttribute>() == null)
				return UnitTestResult.Fail("Conduit contents world manifest command missing");
			return UnitTestResult.Pass("Conduit contents syncer wiring is correct");
		}
	}
}
