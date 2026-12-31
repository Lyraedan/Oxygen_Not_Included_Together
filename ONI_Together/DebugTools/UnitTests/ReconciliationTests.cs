using System;
using System.Collections.Generic;
using ONI_Together.Networking.OxySync.OxyRecon.Codecs;
using ONI_Together.Networking.OxySync.OxyRecon;
using Shared.OxySync;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class ReconciliationTests
	{
		[UnitTest(name: "ChunkPresence manifest codecs: batches roundtrip", category: "OxySync")]
		public static UnitTestResult ManifestRoundtrip()
		{
			var worldManifest = new PresenceWorldManifest { Revision = 4 };
			worldManifest.Worlds.Add(new PresenceWorldEntry { WorldId = 2, Hash = 1234UL });
			worldManifest.Worlds.Add(new PresenceWorldEntry { WorldId = 1, Hash = 5678UL });
			if (!PresenceWorldManifestCodec.Instance.TryDecode(
				PresenceWorldManifestCodec.Instance.Encode(worldManifest), out var worlds)
				|| worlds.Worlds.Count != 2 || worlds.Worlds[0].WorldId != 1
				|| worlds.Worlds[0].Hash != 5678UL || worlds.Worlds[1].WorldId != 2)
			{
				return UnitTestResult.Fail("World manifest roundtrip failed");
			}

			var regionBatch = new PresenceRegionManifestBatch { Revision = 5 };
			var regionEntry = new PresenceRegionManifestEntry { WorldId = 1, PartIndex = 0, TotalParts = 2 };
			regionEntry.Regions.Add(new PresenceRegionEntry { RegionX = 3, RegionY = 4, Hash = 99UL });
			regionBatch.Worlds.Add(regionEntry);
			if (!PresenceRegionManifestBatchCodec.Instance.TryDecode(
				PresenceRegionManifestBatchCodec.Instance.Encode(regionBatch), out var regions)
				|| regions.Worlds.Count != 1 || regions.Worlds[0].TotalParts != 2
				|| regions.Worlds[0].Regions.Count != 1
				|| regions.Worlds[0].Regions[0].Hash != 99UL)
			{
				return UnitTestResult.Fail("Region manifest roundtrip failed");
			}

			var chunkBatch = new PresenceChunkManifestBatch { Revision = 6 };
			var chunkEntry = new PresenceChunkManifestEntry { WorldId = 1, RegionX = 3, RegionY = 4 };
			chunkEntry.Chunks.Add(new PresenceChunkEntry { LocalChunkIndex = 2, Hash = 777UL });
			chunkBatch.Regions.Add(chunkEntry);
			if (!PresenceChunkManifestBatchCodec.Instance.TryDecode(
				PresenceChunkManifestBatchCodec.Instance.Encode(chunkBatch), out var chunks)
				|| chunks.Regions.Count != 1 || chunks.Regions[0].Chunks.Count != 1
				|| chunks.Regions[0].Chunks[0].LocalChunkIndex != 2
				|| chunks.Regions[0].Chunks[0].Hash != 777UL)
			{
				return UnitTestResult.Fail("Chunk manifest roundtrip failed");
			}

			if (PresenceWorldManifestCodec.Instance.TryDecode(new byte[] { 99 }, out _)
				|| PresenceRegionManifestBatchCodec.Instance.TryDecode(null, out _)
				|| PresenceChunkManifestBatchCodec.Instance.TryDecode(new byte[] { 1, 0, 0, 0, 0 }, out _))
			{
				return UnitTestResult.Fail("Malformed chunk manifest should be rejected");
			}

			return UnitTestResult.Pass("Chunk presence manifest codecs roundtrip and validate input");
		}

		[UnitTest(name: "ChunkReconciliationEngine: world -> region -> chunk -> snapshot flow", category: "OxySync")]
		public static UnitTestResult EngineFlow()
		{
			var hostDomain = new TestDomain();
			var clientDomain = new TestDomain();
			var host = new ChunkReconciliationEngine<int, string>(hostDomain);
			var client = new ChunkReconciliationEngine<int, string>(clientDomain);

			hostDomain.Records.Add("7:1:3:0"); // key:world:cell:chunk
			host.RebuildHostRecords(hostDomain.CaptureHostRecords());

			clientDomain.LocalRecords.Add("7:1:3:0");
			var worldMismatches = new List<int>();
			if (!client.ProcessWorldManifestBlob(host.BuildWorldManifestBlob(), worldMismatches))
				return UnitTestResult.Fail("Client rejected a valid world manifest");
			if (worldMismatches.Count != 0)
				return UnitTestResult.Fail("Matching world produced a mismatch");

			clientDomain.LocalRecords.Clear();
			worldMismatches.Clear();
			client.ProcessWorldManifestBlob(host.BuildWorldManifestBlob(), worldMismatches);
			if (worldMismatches.Count != 1 || worldMismatches[0] != 1)
				return UnitTestResult.Fail("Missing plant did not flag the world");

			var regionMismatches = new List<long>();
			foreach (var blob in host.BuildRegionManifestBlobs(1, 800))
				client.AccumulateRegionManifestBlob(blob, regionMismatches);
			if (regionMismatches.Count == 0)
				return UnitTestResult.Fail("Missing plant did not flag a region");

			var chunkMismatches = new List<long>();
			var regionKeys = new List<ReconRegionKey>();
			foreach (var key in regionMismatches)
				regionKeys.Add(ReconRegionKey.FromLong(key));
			foreach (var blob in host.BuildChunkManifestBlobs(regionKeys, 800))
				client.AccumulateChunkManifestBlob(blob, chunkMismatches);
			if (chunkMismatches.Count == 0)
				return UnitTestResult.Fail("Missing plant did not flag a chunk");

			int snapshotId = 1;
			foreach (var chunkKey in chunkMismatches)
			{
				var chunk = ReconChunkKey.FromLong(chunkKey);
				var packets = host.BuildChunkSnapshotPackets(chunk, 800);
				long chunkLong = chunk.ToLong();
				for (int i = 0; i < packets.Count; i++)
				{
					var p = packets[i];
					if (!client.AccumulateChunkSnapshotPart(chunkLong, snapshotId, p.Revision, p.IsLast, p.Payload))
						return UnitTestResult.Fail("Client rejected a valid snapshot part");
				}
				snapshotId++;
			}

			if (clientDomain.AppliedRecords.Count != 1 || clientDomain.AppliedRecords[0] != "7:1:3:0")
				return UnitTestResult.Fail("Snapshot apply did not receive the authoritative plant record");

			return UnitTestResult.Pass("Chunk reconciliation engine flows from manifest diff to snapshot apply");
		}

		[UnitTest(name: "OxyRecon inspector tracks chunk states through reconciliation", category: "OxySync")]
		public static UnitTestResult InspectorStates()
		{
			var hostDomain = new TestDomain();
			var clientDomain = new TestDomain();
			var host = new ChunkReconciliationEngine<int, string>(hostDomain);
			var client = new ChunkReconciliationEngine<int, string>(clientDomain);
			try
			{
				for (int i = 0; i < 6; i++)
					hostDomain.Records.Add($"{i}:1:0:0");
				host.RebuildHostRecords(hostDomain.CaptureHostRecords());
				var chunk = new ReconChunkKey(1, 0, 0);

				var worldMismatches = new List<int>();
				client.ProcessWorldManifestBlob(host.BuildWorldManifestBlob(), worldMismatches);
				if (client.Monitor.Inspect(chunk).State != ReconInspectState.ManifestMismatch)
					return UnitTestResult.Fail("Expected manifest mismatch before region/chunk manifests");

				var regionMismatches = new List<long>();
				foreach (var blob in host.BuildRegionManifestBlobs(1, 800))
					client.AccumulateRegionManifestBlob(blob, regionMismatches);

				var chunkMismatches = new List<long>();
				var regions = new List<ReconRegionKey>();
				for (int i = 0; i < regionMismatches.Count; i++)
					regions.Add(ReconRegionKey.FromLong(regionMismatches[i]));
				foreach (var blob in host.BuildChunkManifestBlobs(regions, 800))
					client.AccumulateChunkManifestBlob(blob, chunkMismatches);
				if (client.Monitor.Inspect(chunk).State != ReconInspectState.NeedsReconciliation)
					return UnitTestResult.Fail("Expected needs-reconciliation after chunk manifest mismatch");

				client.Monitor.MarkSnapshotsRequested(chunkMismatches);
				if (client.Monitor.Inspect(chunk).State != ReconInspectState.SnapshotRequested)
					return UnitTestResult.Fail("Expected snapshot-requested after marking the request");

				var packets = host.BuildChunkSnapshotPackets(chunk, 30, 42);
				if (!host.Monitor.Inspect(chunk).HostSnapshotKnown
					|| host.Monitor.Inspect(chunk).HostSnapshotRecipient != 42)
					return UnitTestResult.Fail("Host snapshot send was not recorded for inspection");
				if (packets.Count > 1)
				{
					var first = packets[0];
					client.AccumulateChunkSnapshotPart(chunk.ToLong(), 9, first.Revision, false, first.Payload);
					var receiving = client.Monitor.Inspect(chunk);
					if (receiving.State != ReconInspectState.ReceivingSnapshot
						|| receiving.SnapshotPartsReceived != 1)
						return UnitTestResult.Fail("Expected receiving-snapshot after a non-final part");

					for (int i = 1; i < packets.Count; i++)
					{
						var part = packets[i];
						client.AccumulateChunkSnapshotPart(chunk.ToLong(), 9, part.Revision, part.IsLast, part.Payload);
					}
				}
				else if (packets.Count == 1)
				{
					var part = packets[0];
					client.AccumulateChunkSnapshotPart(chunk.ToLong(), 9, part.Revision, part.IsLast, part.Payload);
				}

				var settled = client.Monitor.Inspect(chunk);
				if (settled.State != ReconInspectState.Confirming)
					return UnitTestResult.Fail($"Expected confirming after snapshot apply, got {settled.State}");

				var confirmMismatches = new List<long>();
				foreach (var blob in host.BuildChunkManifestBlobs(regions, 800))
					client.AccumulateChunkManifestBlob(blob, confirmMismatches);
				if (confirmMismatches.Count != 0)
					return UnitTestResult.Fail("Expected chunk manifest to match after apply");
				if (client.Monitor.Inspect(chunk).State != ReconInspectState.InSync)
					return UnitTestResult.Fail("Expected in-sync after matching manifest confirmation");

				clientDomain.SuppressAll = true;
				clientDomain.LocalRecords.Clear();
				client.ResetClientState();
				client.ProcessWorldManifestBlob(host.BuildWorldManifestBlob(), new List<int>());
				var suppressedMismatches = new List<long>();
				foreach (var blob in host.BuildChunkManifestBlobs(regions, 800))
					client.AccumulateChunkManifestBlob(blob, suppressedMismatches);
				if (client.Monitor.Inspect(chunk).State != ReconInspectState.FogSuppressed)
					return UnitTestResult.Fail("Expected fog-suppressed state for a suppressed chunk");

				return UnitTestResult.Pass("Inspector states follow manifest, request, snapshot, confirm, sync and fog");
			}
			finally
			{
				ReconciliationInspectionRegistry.Unregister(host.DomainName);
			}
		}

		[UnitTest(name: "OxyRecon inspector verifies at newest manifest level", category: "OxySync")]
		public static UnitTestResult InspectorFreshness()
		{
			var chunk = new ReconChunkKey(1, 0, 0);

			var hostDomain = new TestDomain();
			var clientDomain = new TestDomain();
			var host = new ChunkReconciliationEngine<int, string>(hostDomain);
			var client = new ChunkReconciliationEngine<int, string>(clientDomain);
			try
			{
				for (int i = 0; i < 3; i++)
				{
					hostDomain.Records.Add($"{i}:1:0:0");
					clientDomain.LocalRecords.Add($"{i}:1:0:0");
				}
				host.RebuildHostRecords(hostDomain.CaptureHostRecords());
				var worldMismatches = new List<int>();
				client.ProcessWorldManifestBlob(host.BuildWorldManifestBlob(), worldMismatches);
				if (worldMismatches.Count != 0)
					return UnitTestResult.Fail("Expected matching world manifest");

				var worldOnly = client.Monitor.Inspect(chunk);
				if (worldOnly.State != ReconInspectState.InSync
					|| worldOnly.EvidenceLevel != ReconInspectLevel.World
					|| worldOnly.ChunkLevel.ExpectedKnown)
					return UnitTestResult.Fail("World match should verify in-sync without a chunk manifest");
			}
			finally
			{
				ReconciliationInspectionRegistry.Unregister(host.DomainName);
			}

			var staleHostDomain = new TestDomain();
			var staleClientDomain = new TestDomain();
			var staleHost = new ChunkReconciliationEngine<int, string>(staleHostDomain);
			var staleClient = new ChunkReconciliationEngine<int, string>(staleClientDomain);
			try
			{
				for (int i = 0; i < 3; i++)
					staleHostDomain.Records.Add($"{i}:1:0:0");
				staleHost.RebuildHostRecords(staleHostDomain.CaptureHostRecords());
				if (staleClient.Monitor.Inspect(chunk).State != ReconInspectState.Unknown)
					return UnitTestResult.Fail("Expected unknown before any manifest is received");

				var worldMismatches = new List<int>();
				staleClient.ProcessWorldManifestBlob(staleHost.BuildWorldManifestBlob(), worldMismatches);
				var regionMismatches = new List<long>();
				foreach (var blob in staleHost.BuildRegionManifestBlobs(1, 800))
					staleClient.AccumulateRegionManifestBlob(blob, regionMismatches);
				var regions = new List<ReconRegionKey>();
				for (int i = 0; i < regionMismatches.Count; i++)
					regions.Add(ReconRegionKey.FromLong(regionMismatches[i]));
				var chunkMismatches = new List<long>();
				foreach (var blob in staleHost.BuildChunkManifestBlobs(regions, 800))
					staleClient.AccumulateChunkManifestBlob(blob, chunkMismatches);
				if (chunkMismatches.Count == 0)
					return UnitTestResult.Fail("Expected an initial chunk mismatch");

				for (int i = 0; i < 3; i++)
					staleHost.RemoveHostRecord(i);
				worldMismatches.Clear();
				staleClient.ProcessWorldManifestBlob(staleHost.BuildWorldManifestBlob(), worldMismatches);
				if (worldMismatches.Count != 0)
					return UnitTestResult.Fail("Expected the newer empty world manifest to match");

				var row = staleClient.Monitor.Inspect(chunk);
				if (row.State != ReconInspectState.InSync
					|| row.EvidenceLevel != ReconInspectLevel.World)
					return UnitTestResult.Fail("Newer matching world manifest should supersede stale region/chunk mismatches");
				if (!row.Region.ExpectedKnown || !row.ChunkLevel.ExpectedKnown
					|| row.World.ExpectedRevision <= row.Region.ExpectedRevision
					|| row.World.ExpectedRevision <= row.ChunkLevel.ExpectedRevision)
					return UnitTestResult.Fail("Expected stale region/chunk manifests from an older revision");

				return UnitTestResult.Pass("Inspector verifies at world/region/chunk level using the newest manifest");
			}
			finally
			{
				ReconciliationInspectionRegistry.Unregister(staleHost.DomainName);
			}
		}

		[UnitTest(name: "Reconciliation diagnostics: counters, events, reset", category: "OxySync")]
		public static UnitTestResult DiagnosticsStatsAndEvents()
		{
			const string domain = "DiagnosticsUnitTestDomain";
			var diag = ReconciliationDiagnostics.GetOrCreate(domain);
			diag.Reset();
			diag.RecordHostUpsert();
			diag.RecordHostRemove();
			diag.RecordHostSweep(12, 3.5f);
			diag.RecordLocalRefresh(12, 1, 4, 8, 2.5f);
			diag.RecordWorldManifestRequest();
			diag.RecordMalformed("bad blob");

			if (diag.HostUpsertCount != 1 || diag.HostRemoveCount != 1
				|| diag.HostSweepCount != 1 || diag.HostLastSweepRecords != 12
				|| diag.RequestsWorldManifest != 1
				|| diag.MalformedCount != 1 || diag.ErrorCount != 1
				|| Math.Abs(diag.LocalRefreshHistory[diag.LocalRefreshHistory.Length - 1] - 2.5f) > 0.001f)
			{
				ReconciliationDiagnostics.Unregister(domain);
				return UnitTestResult.Fail("Reconciliation diagnostics counters did not update");
			}

			for (int i = 0; i < 80; i++)
				diag.RecordHostSweep(i, 0.1f);
			if (diag.EventCount != 64)
			{
				ReconciliationDiagnostics.Unregister(domain);
				return UnitTestResult.Fail($"Recent events were not capped: {diag.EventCount}");
			}

			diag.Reset();
			bool resetOk = diag.HostSweepCount == 0 && diag.EventCount == 0
				&& diag.ErrorCount == 0 && diag.RequestsWorldManifest == 0
				&& Math.Abs(diag.LocalRefreshHistory[diag.LocalRefreshHistory.Length - 1]) < 0.001f;
			ReconciliationDiagnostics.Unregister(domain);
			return resetOk
				? UnitTestResult.Pass("Reconciliation diagnostics counters/events reset correctly")
				: UnitTestResult.Fail("Reconciliation diagnostics reset did not clear state");
		}

		private sealed class TestListCodec : ICodec<List<string>>
		{
			public byte[] Encode(List<string> value)
			{
				return System.Text.Encoding.UTF8.GetBytes(value == null ? string.Empty : string.Join("\n", value));
			}

			public bool TryDecode(byte[] data, out List<string> value)
			{
				value = new List<string>();
				if (data == null || data.Length == 0)
					return true;
				var text = System.Text.Encoding.UTF8.GetString(data);
				if (text.Length > 0)
					value.AddRange(text.Split('\n'));
				return true;
			}
		}

		private sealed class TestDomain : IReconciliationDomain<int, string>
		{
			public readonly List<string> Records = new List<string>();
			public readonly List<string> LocalRecords = new List<string>();
			public readonly List<string> AppliedRecords = new List<string>();
			public bool SuppressAll;
			public ICodec<List<string>> SnapshotCodec { get; } = new TestListCodec();
			public bool IsChunkSuppressedOnClient(ReconChunkKey chunk) => SuppressAll;

			public IReadOnlyList<int> GetKnownWorldIds() => new[] { 1 };
			public IReadOnlyList<string> CaptureHostRecords() => Records.ToArray();

			public IReadOnlyList<LocalPresenceDescriptor<int>> CaptureLocalPresence()
			{
				var result = new List<LocalPresenceDescriptor<int>>();
				for (int i = 0; i < LocalRecords.Count; i++)
				{
					var r = LocalRecords[i];
					var parts = r.Split(':');
					int key = int.Parse(parts[0]);
					int world = int.Parse(parts[1]);
					int cell = int.Parse(parts[2]);
					var chunk = new ReconChunkKey(world, cell / 100, cell % 100);
					result.Add(new LocalPresenceDescriptor<int>
					{
						Key = key,
						Hash = HashRecord(r),
						Chunks = new[] { chunk },
					});
				}
				return result;
			}

			public int GetKey(string record) => int.Parse(record.Split(':')[0]);

			public IReadOnlyList<ReconChunkKey> GetChunkKeys(string record)
			{
				var parts = record.Split(':');
				int world = int.Parse(parts[1]);
				int cell = int.Parse(parts[2]);
				return new[] { new ReconChunkKey(world, cell / 100, cell % 100) };
			}

			public ulong HashKey(int key)
			{
				var b = ChunkPresenceHashBuilder.Create();
				b.AddInt(key);
				return b.Finish();
			}

			public ulong HashRecord(string record)
			{
				var b = ChunkPresenceHashBuilder.Create();
				b.AddString(record);
				return b.Finish();
			}

			public byte[] EncodeRecords(IReadOnlyList<string> records)
			{
				return System.Text.Encoding.UTF8.GetBytes(string.Join("\n", records));
			}

			public bool TryDecodeRecords(byte[] blob, out List<string> records)
			{
				records = new List<string>();
				if (blob == null || blob.Length == 0)
					return true;
				var text = System.Text.Encoding.UTF8.GetString(blob);
				if (text.Length > 0)
					records.AddRange(text.Split('\n'));
				return true;
			}

			public void ApplyChunkSnapshot(ReconChunkKey chunk, IReadOnlyList<string> records)
			{
				for (int i = 0; i < records.Count; i++)
				{
					AppliedRecords.Add(records[i]);
					LocalRecords.Add(records[i]);
				}
			}
		}
	}
}
