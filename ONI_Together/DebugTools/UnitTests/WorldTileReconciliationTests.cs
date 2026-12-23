using System.Collections.Generic;
using System.Reflection;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Codecs.Tiles;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.OxySync.OxyRecon;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class WorldTileReconciliationTests
	{
		[UnitTest(name: "WorldTileChunkCodec: roundtrip and malformed rejection", category: "OxySync")]
		public static UnitTestResult CodecRoundtrip()
		{
			var records = new List<WorldTileCellRecord>
			{
				new WorldTileCellRecord
				{
					WorldId = 1,
					Cell = 37,
					ElementIdx = 42,
					Mass = 200f,
					Temperature = 293.15f,
					DiseaseIdx = 2,
					DiseaseCount = 17,
					Present = true,
				},
				new WorldTileCellRecord
				{
					WorldId = 1,
					Cell = 81,
					Present = false,
					DiseaseIdx = byte.MaxValue,
				},
			};

			byte[] blob = WorldTileChunkCodec.Instance.Encode(records);
			if (!WorldTileChunkCodec.Instance.TryDecode(blob, out var copy) || copy == null || copy.Count != 2)
				return UnitTestResult.Fail("Tile chunk codec failed to decode");

			if (copy[0].WorldId != 1 || copy[0].Cell != 37 || !copy[0].Present
				|| copy[0].ElementIdx != 42
				|| Mathf.Abs(copy[0].Mass - 200f) > 0.0001f
				|| Mathf.Abs(copy[0].Temperature - 293.15f) > 0.0001f
				|| copy[0].DiseaseIdx != 2 || copy[0].DiseaseCount != 17
				|| copy[1].Cell != 81 || copy[1].Present)
			{
				return UnitTestResult.Fail("Tile chunk codec roundtrip changed data");
			}

			if (WorldTileChunkCodec.Instance.TryDecode(null, out _)
				|| WorldTileChunkCodec.Instance.TryDecode(new byte[] { 99, 0, 0 }, out _)
				|| WorldTileChunkCodec.Instance.TryDecode(new byte[] { 1, 1, 1 }, out _)
				|| WorldTileChunkCodec.Instance.TryDecode(new byte[] { 1, 1, 0, 1, 0, 0, 0, 5, 0, 0, 0, 1, 1 }, out _))
			{
				return UnitTestResult.Fail("Malformed tile chunk blobs should be rejected");
			}

			var empty = WorldTileChunkCodec.Instance.Encode(new List<WorldTileCellRecord>());
			if (!WorldTileChunkCodec.Instance.TryDecode(empty, out var emptyCopy)
				|| emptyCopy == null || emptyCopy.Count != 0)
			{
				return UnitTestResult.Fail("Empty tile chunk blob failed to decode");
			}

			return UnitTestResult.Pass("Tile chunk codec roundtrips and validates input");
		}

		[UnitTest(name: "WorldTilePresenceDomain: manifest flow and structural hash", category: "OxySync")]
		public static UnitTestResult EngineFlow()
		{
			var chunk = new ReconChunkKey(1, 0, 0);
			var hostDomain = new FakeTileDomain();
			var clientDomain = new FakeTileDomain();
			hostDomain.SetRecord(new WorldTileCellRecord
			{
				WorldId = 1,
				Cell = 5,
				ElementIdx = 10,
				Mass = 500f,
				Temperature = 300f,
				DiseaseIdx = byte.MaxValue,
				Present = true,
			});

			var host = new ChunkReconciliationEngine<int, WorldTileCellRecord>(hostDomain);
			var client = new ChunkReconciliationEngine<int, WorldTileCellRecord>(clientDomain);
			host.RebuildHostRecords(hostDomain.CaptureHostRecords());

			var worldMismatches = new List<int>();
			if (!client.ProcessWorldManifestBlob(host.BuildWorldManifestBlob(), worldMismatches)
				|| worldMismatches.Count != 1 || worldMismatches[0] != 1)
				return UnitTestResult.Fail("Missing tile did not flag the world");

			var regionMismatches = new List<long>();
			foreach (var blob in host.BuildRegionManifestBlobs(1, 800))
				client.AccumulateRegionManifestBlob(blob, regionMismatches);
			if (regionMismatches.Count == 0)
				return UnitTestResult.Fail("Missing tile did not flag a region");

			var regionKeys = new List<ReconRegionKey>();
			for (int i = 0; i < regionMismatches.Count; i++)
				regionKeys.Add(ReconRegionKey.FromLong(regionMismatches[i]));

			var chunkMismatches = new List<long>();
			foreach (var blob in host.BuildChunkManifestBlobs(regionKeys, 800))
				client.AccumulateChunkManifestBlob(blob, chunkMismatches);
			if (chunkMismatches.Count == 0 || chunkMismatches[0] != chunk.ToLong())
				return UnitTestResult.Fail("Missing tile did not flag the chunk");

			if (!ApplySnapshot(host, client, chunk, 1))
				return UnitTestResult.Fail("Tile snapshot did not apply");
			if (!clientDomain.TryGetRecord(5, out var applied)
				|| applied.ElementIdx != 10 || Mathf.Abs(applied.Mass - 500f) > 0.0001f)
			{
				return UnitTestResult.Fail("Tile snapshot did not restore the host cell");
			}

			// Same element with different volatile values matches the structural hash: the
			// snapshot must not overwrite local mass/temperature.
			clientDomain.SetRecord(new WorldTileCellRecord
			{
				WorldId = 1,
				Cell = 5,
				ElementIdx = 10,
				Mass = 123f,
				Temperature = 250f,
				DiseaseIdx = byte.MaxValue,
				Present = true,
			});
			client.RefreshLocalPresence();
			int appliedBefore = clientDomain.ApplyCount;
			if (!ApplySnapshot(host, client, chunk, 2))
				return UnitTestResult.Fail("Matching tile snapshot failed");
			if (clientDomain.ApplyCount != appliedBefore)
				return UnitTestResult.Fail("Volatile tile fields triggered a structural snapshot apply");

			// Element mismatch must be repaired.
			clientDomain.SetRecord(new WorldTileCellRecord
			{
				WorldId = 1,
				Cell = 5,
				ElementIdx = 11,
				Mass = 500f,
				Temperature = 300f,
				DiseaseIdx = byte.MaxValue,
				Present = true,
			});
			client.RefreshLocalPresence();
			if (!ApplySnapshot(host, client, chunk, 3)
				|| !clientDomain.TryGetRecord(5, out var repaired)
				|| repaired.ElementIdx != 10)
			{
				return UnitTestResult.Fail("Wrong-element tile was not repaired");
			}

			return UnitTestResult.Pass("Tile reconciliation flows from manifest diff to snapshot repair");
		}

		[UnitTest(name: "WorldTilePresenceDomain: suppressed chunks wait for reveal", category: "OxySync")]
		public static UnitTestResult SuppressedChunks()
		{
			var chunk = new ReconChunkKey(1, 0, 0);
			var hostDomain = new FakeTileDomain();
			var clientDomain = new FakeTileDomain { Suppressed = true };
			hostDomain.SetRecord(new WorldTileCellRecord
			{
				WorldId = 1,
				Cell = 1,
				ElementIdx = 7,
				Mass = 100f,
				Temperature = 290f,
				DiseaseIdx = byte.MaxValue,
				Present = true,
			});

			var host = new ChunkReconciliationEngine<int, WorldTileCellRecord>(hostDomain);
			var client = new ChunkReconciliationEngine<int, WorldTileCellRecord>(clientDomain);
			host.RebuildHostRecords(hostDomain.CaptureHostRecords());
			client.RefreshLocalPresence();

			var regionMismatches = new List<long>();
			foreach (var blob in host.BuildRegionManifestBlobs(1, 800))
				client.AccumulateRegionManifestBlob(blob, regionMismatches);

			var chunkMismatches = new List<long>();
			foreach (var blob in host.BuildChunkManifestBlobs(
				new List<ReconRegionKey> { ReconRegionKey.FromLong(regionMismatches[0]) }, 800))
			{
				client.AccumulateChunkManifestBlob(blob, chunkMismatches);
			}

			if (chunkMismatches.Count != 0)
				return UnitTestResult.Fail("Suppressed chunk should not request a snapshot");

			clientDomain.Suppressed = false;
			var revealed = new List<long>();
			client.CollectRevealedSuppressedChunks(revealed);
			if (revealed.Count != 1 || revealed[0] != chunk.ToLong())
				return UnitTestResult.Fail("Revealed chunk was not queued for snapshot request");

			return UnitTestResult.Pass("Suppressed tile chunks wait until reveal");
		}

		[UnitTest(name: "WorldTileLifecycleSyncer: sync modes", category: "OxySync")]
		public static UnitTestResult SyncModes()
		{
			var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
			var manifestField = typeof(WorldTileLifecycleSyncer).GetField("_worldManifestBlob", flags);
			if (manifestField == null)
				return UnitTestResult.Fail("WorldTileLifecycleSyncer world manifest SyncVar field missing");
			var syncVar = manifestField.GetCustomAttribute<SyncVarAttribute>();
			if (syncVar == null || syncVar.SendMode != (int)PacketSendMode.Reliable)
				return UnitTestResult.Fail("Tile world manifest SyncVar should be Reliable");

			var snapshotPart = typeof(WorldTileLifecycleSyncer).GetMethod("TargetRpcChunkSnapshotPart", flags);
			if (snapshotPart == null || snapshotPart.GetCustomAttribute<TargetRpcAttribute>()?.SendMode != (int)PacketSendMode.Reliable)
				return UnitTestResult.Fail("Tile chunk snapshot TargetRpc should be Reliable");

			var live = typeof(WorldTileLifecycleSyncer).GetMethod("RpcTileChunkChanged", flags);
			if (live == null || live.GetCustomAttribute<ClientRpcAttribute>()?.SendMode != (int)PacketSendMode.ReliableImmediate)
				return UnitTestResult.Fail("Live tile delta ClientRpc should be ReliableImmediate");

			foreach (var methodName in new[]
			{
				"CmdRequestWorldManifest",
				"CmdRequestRegionManifests",
				"CmdRequestChunkManifests",
				"CmdRequestChunkSnapshots"
			})
			{
				var method = typeof(WorldTileLifecycleSyncer).GetMethod(methodName, flags);
				if (method == null)
					return UnitTestResult.Fail($"Missing tile command {methodName}");
				var command = method.GetCustomAttribute<CommandAttribute>();
				if (command == null || command.SendMode != (int)PacketSendMode.Reliable)
					return UnitTestResult.Fail($"{methodName} should be Reliable");
			}

			return UnitTestResult.Pass("World tile lifecycle sync modes are correct");
		}

		private static bool ApplySnapshot(
			ChunkReconciliationEngine<int, WorldTileCellRecord> host,
			ChunkReconciliationEngine<int, WorldTileCellRecord> client,
			ReconChunkKey chunk,
			int snapshotId)
		{
			var packets = host.BuildChunkSnapshotPackets(chunk, 800);
			for (int i = 0; i < packets.Count; i++)
			{
				var packet = packets[i];
				if (!client.AccumulateChunkSnapshotPart(chunk.ToLong(), snapshotId, packet.Revision, packet.IsLast, packet.Payload))
					return false;
			}
			return true;
		}

		private sealed class FakeTileDomain : IReconciliationDomain<int, WorldTileCellRecord>
		{
			private readonly Dictionary<int, WorldTileCellRecord> _records = new Dictionary<int, WorldTileCellRecord>();
			private static readonly ReconChunkKey Chunk = new ReconChunkKey(1, 0, 0);

			public bool Suppressed;
			public int ApplyCount;

			public IReadOnlyList<int> GetKnownWorldIds() => new[] { 1 };

			public void SetRecord(WorldTileCellRecord record)
			{
				if (record.Present)
					_records[record.Cell] = record;
				else
					_records.Remove(record.Cell);
			}

			public bool TryGetRecord(int cell, out WorldTileCellRecord record)
			{
				return _records.TryGetValue(cell, out record);
			}

			public IReadOnlyList<WorldTileCellRecord> CaptureHostRecords()
			{
				return new List<WorldTileCellRecord>(_records.Values);
			}

			public IReadOnlyList<LocalPresenceDescriptor<int>> CaptureLocalPresence()
			{
				var result = new List<LocalPresenceDescriptor<int>>();
				foreach (var record in _records.Values)
				{
					result.Add(new LocalPresenceDescriptor<int>
					{
						Key = record.Cell,
						Hash = HashRecord(record),
						Chunks = GetChunkKeys(record),
					});
				}
				return result;
			}

			public int GetKey(WorldTileCellRecord record) => record.Cell;

			public IReadOnlyList<ReconChunkKey> GetChunkKeys(WorldTileCellRecord record)
			{
				return new[] { Chunk };
			}

			public ulong HashKey(int key)
			{
				var builder = ChunkPresenceHashBuilder.Create();
				builder.AddInt(key);
				return builder.Finish();
			}

			public ulong HashRecord(WorldTileCellRecord record)
			{
				var builder = ChunkPresenceHashBuilder.Create();
				builder.AddInt(record.WorldId);
				builder.AddInt(record.Cell);
				builder.AddInt(record.ElementIdx);
				return builder.Finish();
			}

			public ICodec<List<WorldTileCellRecord>> SnapshotCodec => WorldTileChunkCodec.Instance;

			public bool IsChunkSuppressedOnClient(ReconChunkKey chunk) => Suppressed;

			public void ApplyChunkSnapshot(ReconChunkKey chunk, IReadOnlyList<WorldTileCellRecord> records)
			{
				ApplyCount++;
				_records.Clear();
				for (int i = 0; i < records.Count; i++)
				{
					if (!records[i].Present)
						continue;
					_records[records[i].Cell] = records[i];
				}
			}
		}
	}
}
