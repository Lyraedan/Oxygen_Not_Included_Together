using ONI_Together.Networking.OxySync.Building;
using System;
using System.Collections.Generic;
using System.Reflection;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync;
using ONI_Together.Networking.OxySync.Codecs.Building;
using ONI_Together.Networking.OxySync.OxyRecon.Codecs;
using ONI_Together.Networking.OxySync.Components;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class BuildingLifecycleSyncTests
	{
		[UnitTest(name: "Building lifecycle codec round-trips snapshot", category: "OxySync")]
		public static UnitTestResult SnapshotRoundTrip()
		{
			var snapshot = new BuildingLifecycleSnapshot { Revision = 7 };
			snapshot.Records.Add(new BuildingLifecycleRecord
			{
				WorldId = 0,
				Cell = 1234,
				Layer = (int)ObjectLayer.Building,
				Phase = BuildingLifecyclePhase.UnderConstruction,
				PrefabId = "Tile",
				Orientation = (int)Orientation.R90,
				FacadeId = "DEFAULT_FACADE",
				MaterialTags = new List<string> { "SandStone" },
				HasPriority = true,
				PriorityClass = 2,
				PriorityValue = 5,
				IsReplacement = false,
				Temperature = 300f,
				WorkTimeRemaining = 4.5f,
				WorkTimeTotal = 10f,
				HasOwner = true,
				OwnerId = 76561198000000001UL,
				OwnerColor = new Color(0.2f, 0.4f, 0.6f, 1f),
			});
			snapshot.Records.Add(new BuildingLifecycleRecord
			{
				WorldId = 1,
				Cell = 4321,
				Layer = (int)ObjectLayer.Building,
				Phase = BuildingLifecyclePhase.Complete,
				PrefabId = "ManualGenerator",
				Orientation = (int)Orientation.Neutral,
				MaterialTags = new List<string> { "Copper", "SandStone" },
				HasPriority = false,
				Temperature = 293.15f,
				UtilityConnections = 5,
				CreationTime = 12f,
				IsMarkedForDeconstruction = true,
				AllowDeconstruction = false,
			});

			byte[] blob = BuildingLifecycleSnapshotCodec.Instance.Encode(snapshot);
			if (!BuildingLifecycleSnapshotCodec.Instance.TryDecode(blob, out var decoded))
				return UnitTestResult.Fail("Failed to decode encoded snapshot");
			if (decoded.Revision != 7 || decoded.Records.Count != 2)
				return UnitTestResult.Fail("Snapshot revision/record count mismatch");

			var under = decoded.Records[0];
			if (under.PrefabId != "Tile" || under.Phase != BuildingLifecyclePhase.UnderConstruction
				|| under.Phase == BuildingLifecyclePhase.Complete
				|| under.Orientation != (int)Orientation.R90
				|| under.MaterialTags.Count != 1 || under.MaterialTags[0] != "SandStone"
				|| under.WorkTimeRemaining != 4.5f || under.WorkTimeTotal != 10f
				|| !under.HasPriority || under.PriorityClass != 2 || under.PriorityValue != 5
				|| !under.HasOwner || under.OwnerId != 76561198000000001UL
				|| under.OwnerColor != new Color(0.2f, 0.4f, 0.6f, 1f))
				return UnitTestResult.Fail("Under-construction record fields changed");

			var complete = decoded.Records[1];
			if (complete.PrefabId != "ManualGenerator" || complete.Phase != BuildingLifecyclePhase.Complete
				|| complete.WorkTimeRemaining != 0f
				|| complete.UtilityConnections != 5 || complete.CreationTime != 12f
				|| !complete.IsMarkedForDeconstruction || complete.AllowDeconstruction)
				return UnitTestResult.Fail("Complete record fields changed");

			return UnitTestResult.Pass("Building lifecycle snapshot round-trips");
		}

		[UnitTest(name: "Building lifecycle snapshot encoding is deterministic", category: "OxySync")]
		public static UnitTestResult SnapshotEncodingIsDeterministic()
		{
			var a = new BuildingLifecycleSnapshot { Revision = 1 };
			a.Records.Add(new BuildingLifecycleRecord { WorldId = 0, Cell = 20, Layer = 1, PrefabId = "B" });
			a.Records.Add(new BuildingLifecycleRecord { WorldId = 0, Cell = 10, Layer = 1, PrefabId = "A" });

			var b = new BuildingLifecycleSnapshot { Revision = 1 };
			b.Records.Add(new BuildingLifecycleRecord { WorldId = 0, Cell = 10, Layer = 1, PrefabId = "A" });
			b.Records.Add(new BuildingLifecycleRecord { WorldId = 0, Cell = 20, Layer = 1, PrefabId = "B" });

			if (!BytesEqual(BuildingLifecycleSnapshotCodec.Instance.Encode(a), BuildingLifecycleSnapshotCodec.Instance.Encode(b)))
				return UnitTestResult.Fail("Equivalent snapshots encoded to different bytes");
			return UnitTestResult.Pass("Building lifecycle snapshot ordering is deterministic");
		}

		[UnitTest(name: "Building lifecycle codec round-trips delta ops", category: "OxySync")]
		public static UnitTestResult DeltaRoundTrip()
		{
			var delta = new BuildingLifecycleDelta { Revision = 9 };
			delta.Ops.Add(BuildingLifecycleOp.Upsert(new BuildingLifecycleRecord
			{
				WorldId = 0,
				Cell = 5,
				Layer = 1,
				Phase = BuildingLifecyclePhase.Complete,
				PrefabId = "Door",
				Temperature = 295f,
				IsMarkedForDeconstruction = true,
			}));
			delta.Ops.Add(BuildingLifecycleOp.Remove(new BuildingLifecycleKey(0, 6, 1)));

			byte[] blob = BuildingLifecycleDeltaCodec.Instance.Encode(delta);
			if (!BuildingLifecycleDeltaCodec.Instance.TryDecode(blob, out var decoded))
				return UnitTestResult.Fail("Failed to decode encoded delta");
			if (decoded.Revision != 9 || decoded.Ops.Count != 2)
				return UnitTestResult.Fail("Delta revision/op count mismatch");
			if (decoded.Ops[0].Kind != BuildingLifecycleOpKind.Upsert || decoded.Ops[0].Record.PrefabId != "Door"
				|| !decoded.Ops[0].Record.IsMarkedForDeconstruction)
				return UnitTestResult.Fail("Upsert op fields changed");
			if (decoded.Ops[1].Kind != BuildingLifecycleOpKind.Remove
				|| decoded.Ops[1].Record.Cell != 6 || decoded.Ops[1].Record.Layer != 1)
				return UnitTestResult.Fail("Remove op key changed");
			return UnitTestResult.Pass("Building lifecycle delta round-trips");
		}

		[UnitTest(name: "Building lifecycle record list codec round-trips", category: "OxySync")]
		public static UnitTestResult RecordListCodecRoundTrip()
		{
			var records = new List<BuildingLifecycleRecord>
			{
				new BuildingLifecycleRecord
				{
					WorldId = 1,
					Cell = 1234,
					Layer = 2,
					Phase = BuildingLifecyclePhase.Complete,
					PrefabId = "Tile",
					Orientation = 1,
					MaterialTags = new List<string> { "Sandstone" },
				},
				new BuildingLifecycleRecord
				{
					WorldId = 1,
					Cell = 5678,
					Layer = 2,
					Phase = BuildingLifecyclePhase.UnderConstruction,
					PrefabId = "Ladder",
					HasPriority = true,
					PriorityClass = 2,
					PriorityValue = 5,
				},
			};
			byte[] blob = BuildingLifecycleRecordListCodec.Instance.Encode(records);
			if (!BuildingLifecycleRecordListCodec.Instance.TryDecode(blob, out var copy) || copy == null)
				return UnitTestResult.Fail("Building record list codec failed to decode");
			if (copy.Count != 2 || copy[0].PrefabId != "Tile" || copy[0].Cell != 1234
				|| copy[1].PrefabId != "Ladder" || copy[1].Phase != BuildingLifecyclePhase.UnderConstruction
				|| !copy[1].HasPriority || copy[1].PriorityValue != 5)
				return UnitTestResult.Fail("Building record list codec roundtrip changed data");
			return UnitTestResult.Pass("Building record list codec roundtrips");
		}

		[UnitTest(name: "Building lifecycle codec rejects malformed blobs", category: "OxySync")]
		public static UnitTestResult CodecRejectsMalformed()
		{
			if (BuildingLifecycleSnapshotCodec.Instance.TryDecode(null, out _))
				return UnitTestResult.Fail("Null snapshot should be rejected");
			if (BuildingLifecycleSnapshotCodec.Instance.TryDecode(Array.Empty<byte>(), out _))
				return UnitTestResult.Fail("Empty snapshot should be rejected");
			if (BuildingLifecycleSnapshotCodec.Instance.TryDecode(new byte[] { 99 }, out _))
				return UnitTestResult.Fail("Unknown version should be rejected");
			if (BuildingLifecycleDeltaCodec.Instance.TryDecode(new byte[] { 2, 0, 0, 0, 0, 255, 255, 255, 127 }, out _))
				return UnitTestResult.Fail("Oversized delta count should be rejected");

			var snapshot = new BuildingLifecycleSnapshot { Revision = 1 };
			snapshot.Records.Add(new BuildingLifecycleRecord { WorldId = 0, Cell = 1, Layer = 1, PrefabId = "Tile" });
			byte[] valid = BuildingLifecycleSnapshotCodec.Instance.Encode(snapshot);
			byte[] truncated = new byte[valid.Length - 1];
			Array.Copy(valid, truncated, truncated.Length);
			if (BuildingLifecycleSnapshotCodec.Instance.TryDecode(truncated, out _))
				return UnitTestResult.Fail("Truncated snapshot should be rejected");

			return UnitTestResult.Pass("Malformed building lifecycle blobs are rejected");
		}

		[UnitTest(name: "Building lifecycle reconciler classifies local/remote differences", category: "OxySync")]
		public static UnitTestResult ReconcilerPlan()
		{
			var local = new List<BuildingLifecycleRecord>
			{
				new BuildingLifecycleRecord { WorldId = 0, Cell = 1, Layer = 1, PrefabId = "Keep", Phase = BuildingLifecyclePhase.Complete },
				new BuildingLifecycleRecord { WorldId = 0, Cell = 2, Layer = 1, PrefabId = "Phantom", Phase = BuildingLifecyclePhase.Complete },
				new BuildingLifecycleRecord { WorldId = 0, Cell = 3, Layer = 1, PrefabId = "Old", Phase = BuildingLifecyclePhase.Complete },
				new BuildingLifecycleRecord { WorldId = 0, Cell = 4, Layer = 1, PrefabId = "Mark", Phase = BuildingLifecyclePhase.Complete, IsMarkedForDeconstruction = false },
			};
			var authoritative = new List<BuildingLifecycleRecord>
			{
				new BuildingLifecycleRecord { WorldId = 0, Cell = 1, Layer = 1, PrefabId = "Keep", Phase = BuildingLifecyclePhase.Complete },
				new BuildingLifecycleRecord { WorldId = 0, Cell = 3, Layer = 1, PrefabId = "New", Phase = BuildingLifecyclePhase.Complete },
				new BuildingLifecycleRecord { WorldId = 0, Cell = 4, Layer = 1, PrefabId = "Mark", Phase = BuildingLifecyclePhase.Complete, IsMarkedForDeconstruction = true },
				new BuildingLifecycleRecord { WorldId = 0, Cell = 5, Layer = 1, PrefabId = "Missing", Phase = BuildingLifecyclePhase.UnderConstruction },
			};

			var plan = BuildingLifecycleReconciler.BuildPlan(local, authoritative);
			if (plan.Remove.Count != 1 || plan.Remove[0].Cell != 2)
				return UnitTestResult.Fail("Phantom removal was not classified");
			if (plan.Replace.Count != 1 || plan.Replace[0].PrefabId != "New")
				return UnitTestResult.Fail("Structural replacement was not classified");
			if (plan.Spawn.Count != 1 || plan.Spawn[0].PrefabId != "Missing")
				return UnitTestResult.Fail("Missing building was not classified");
			if (plan.Update.Count != 1 || plan.Update[0].Cell != 4)
				return UnitTestResult.Fail("Deconstruction mark update was not classified");

			var previous = new BuildingLifecycleRecord { WorldId = 0, Cell = 9, Layer = 1, PrefabId = "Keep", Temperature = 300f, WorkTimeRemaining = 5f };
			var current = new BuildingLifecycleRecord { WorldId = 0, Cell = 9, Layer = 1, PrefabId = "Keep", Temperature = 320f, WorkTimeRemaining = 2f };
			if (BuildingLifecycleReconciler.NeedsHostOp(previous, current))
				return UnitTestResult.Fail("Continuous temperature/work changes should not emit lifecycle deltas");

			var defaultFacade = new BuildingLifecycleRecord { WorldId = 0, Cell = 10, Layer = 1, PrefabId = "Tile", FacadeId = "DEFAULT_FACADE" };
			var painted = new BuildingLifecycleRecord { WorldId = 0, Cell = 10, Layer = 1, PrefabId = "Tile", FacadeId = "Blue" };
			if (BuildingLifecycleReconciler.NeedsStructuralReplacement(defaultFacade, painted))
				return UnitTestResult.Fail("Facade changes should not replace the building");
			if (!BuildingLifecycleReconciler.NeedsMetadataUpdate(defaultFacade, painted))
				return UnitTestResult.Fail("Facade changes should be metadata updates");
			if (!BuildingLifecycleReconciler.NeedsHostOp(defaultFacade, painted))
				return UnitTestResult.Fail("Facade changes should emit lifecycle deltas");
			var implicitDefault = new BuildingLifecycleRecord { WorldId = 0, Cell = 10, Layer = 1, PrefabId = "Tile", FacadeId = "" };
			if (BuildingLifecycleReconciler.NeedsMetadataUpdate(implicitDefault, defaultFacade))
				return UnitTestResult.Fail("Empty and DEFAULT_FACADE should be equivalent");
			var unowned = new BuildingLifecycleRecord { WorldId = 0, Cell = 11, Layer = 1, PrefabId = "Ladder" };
			var owned = new BuildingLifecycleRecord
			{
				WorldId = 0,
				Cell = 11,
				Layer = 1,
				PrefabId = "Ladder",
				HasOwner = true,
				OwnerId = 42UL,
				OwnerColor = new Color(0.8f, 0.3f, 0.1f, 1f),
			};
			if (BuildingLifecycleReconciler.NeedsStructuralReplacement(unowned, owned))
				return UnitTestResult.Fail("Owner changes should not replace the building");
			if (!BuildingLifecycleReconciler.NeedsMetadataUpdate(unowned, owned))
				return UnitTestResult.Fail("Owner changes should be metadata updates");
			if (!BuildingLifecycleReconciler.NeedsHostOp(unowned, owned))
				return UnitTestResult.Fail("Owner changes should emit lifecycle deltas");
			if (BuildingLifecycleSyncer.ResolveLogicalFacade("DEFAULT_FACADE", "BlueprintFacade") != "BlueprintFacade")
				return UnitTestResult.Fail("Requested logical facade should override host fallback");
			if (BuildingLifecycleSyncer.ResolveLogicalFacade("", null) != "DEFAULT_FACADE")
				return UnitTestResult.Fail("Missing captured facade should normalize to default");

			return UnitTestResult.Pass("Building lifecycle plan classifies all diff types");
		}

		[UnitTest(name: "Building lifecycle sync modes and manifest hierarchy", category: "OxySync")]
		public static UnitTestResult SyncModes()
		{
			var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
			var manifestField = typeof(BuildingLifecycleSyncer).GetField("_worldManifestBlob", flags);
			if (manifestField == null)
				return UnitTestResult.Fail("BuildingLifecycleSyncer world manifest SyncVar field missing");
			var syncVar = manifestField.GetCustomAttribute<SyncVarAttribute>();
			if (syncVar == null || syncVar.SendMode != (int)PacketSendMode.Reliable)
				return UnitTestResult.Fail("World manifest SyncVar should be Reliable");

			var deltaMethod = typeof(BuildingLifecycleSyncer).GetMethod("RpcApplyDelta", flags);
			if (deltaMethod == null || deltaMethod.GetCustomAttribute<ClientRpcAttribute>()?.SendMode != (int)PacketSendMode.Reliable)
				return UnitTestResult.Fail("Lifecycle delta ClientRpc should be Reliable");

			var snapshotPartMethod = typeof(BuildingLifecycleSyncer).GetMethod("TargetRpcChunkSnapshotPart", flags);
			if (snapshotPartMethod == null || snapshotPartMethod.GetCustomAttribute<TargetRpcAttribute>()?.SendMode != (int)PacketSendMode.Reliable)
				return UnitTestResult.Fail("Chunk snapshot TargetRpc should be Reliable");

			foreach (var methodName in new[] { "CmdPlaceBuilding", "CmdPlaceUtilityPath", "CmdAutoPlumb", "CmdDeconstructCell", "CmdQueueDeconstruct", "CmdCancelDeconstruct", "CmdCancelConstruction" })
			{
				var method = typeof(BuildingLifecycleSyncer).GetMethod(methodName, flags);
				if (method == null)
					return UnitTestResult.Fail($"Missing command {methodName}");
				var command = method.GetCustomAttribute<CommandAttribute>();
				if (command == null || command.SendMode != (int)PacketSendMode.ReliableImmediatePriority)
					return UnitTestResult.Fail($"{methodName} is not reliability-priority");
			}

			foreach (var methodName in new[] { "CmdRequestWorldManifest", "CmdRequestRegionManifests", "CmdRequestChunkManifests", "CmdRequestChunkSnapshots", "CmdRequestEntityState" })
			{
				var method = typeof(BuildingLifecycleSyncer).GetMethod(methodName, flags);
				if (method == null)
					return UnitTestResult.Fail($"Missing command {methodName}");
				var command = method.GetCustomAttribute<CommandAttribute>();
				if (command == null || command.SendMode != (int)PacketSendMode.Reliable)
					return UnitTestResult.Fail($"{methodName} should be Reliable");
			}

			return UnitTestResult.Pass("Building lifecycle sync modes and request hierarchy are correct");
		}

		[UnitTest(name: "Building presence hash ignores continuous fields and changes with structure", category: "OxySync")]
		public static UnitTestResult PresenceHashSemantics()
		{
			var a = new BuildingLifecycleRecord
			{
				WorldId = 0, Cell = 10, Layer = 1, PrefabId = "Tile", Phase = BuildingLifecyclePhase.Complete,
				Orientation = (int)Orientation.Neutral, MaterialTags = new List<string> { "SandStone" },
				Temperature = 300f, WorkTimeRemaining = 5f, WorkTimeTotal = 10f,
			};
			var b = new BuildingLifecycleRecord
			{
				WorldId = 0, Cell = 10, Layer = 1, PrefabId = "Tile", Phase = BuildingLifecyclePhase.Complete,
				Orientation = (int)Orientation.Neutral, MaterialTags = new List<string> { "SandStone" },
				Temperature = 350f, WorkTimeRemaining = 1f, WorkTimeTotal = 10f,
			};
			ulong hashA = BuildingLifecyclePresenceHash.HashRecord(a);
			ulong hashB = BuildingLifecyclePresenceHash.HashRecord(b);
			if (hashA != hashB)
				return UnitTestResult.Fail("Presence hash changed with temperature/work progress");
			if (hashA == 0)
				return UnitTestResult.Fail("Presence hash should be non-zero");
			b.FacadeId = "Blue";
			if (BuildingLifecyclePresenceHash.HashRecord(b) != hashA)
				return UnitTestResult.Fail("Presence hash changed with facade");
			b.IsMarkedForDeconstruction = true;
			if (BuildingLifecyclePresenceHash.HashRecord(b) == hashA)
				return UnitTestResult.Fail("Presence hash did not change for deconstruction mark");
			var c = new BuildingLifecycleRecord
			{
				WorldId = 0, Cell = 10, Layer = 1, PrefabId = "Tile", Phase = BuildingLifecyclePhase.Complete,
				Orientation = (int)Orientation.Neutral, MaterialTags = new List<string> { "SandStone" },
				UtilityConnections = 15,
			};
			if (BuildingLifecyclePresenceHash.HashRecord(c) != hashA)
				return UnitTestResult.Fail("Presence hash must ignore UtilityConnections");
			return UnitTestResult.Pass("Presence hash is deterministic and excludes continuous/network fields");
		}

		[UnitTest(name: "Building presence index aggregates chunk, region and world hashes", category: "OxySync")]
		public static UnitTestResult PresenceIndexHierarchy()
		{
			var index = new BuildingLifecyclePresenceIndex();
			var record = new BuildingLifecycleRecord { WorldId = 0, Cell = 1, Layer = 1, PrefabId = "Tile" };
			var chunkA = new BuildingChunkKey(0, 0, 0);
			var chunkB = new BuildingChunkKey(0, 1, 0);
			index.SetRecord(record, new List<BuildingChunkKey> { chunkA, chunkB });
			if (index.GetChunkHash(chunkA) == 0 || index.GetChunkHash(chunkB) == 0)
				return UnitTestResult.Fail("Multi-chunk record did not contribute to both chunks");
			if (index.GetChunkHash(chunkA) != index.GetChunkHash(chunkB))
				return UnitTestResult.Fail("Same record should contribute the same hash to both chunks");
			if (index.GetRegionHash(new BuildingRegionKey(0, 0, 0)) == 0 || index.GetWorldHash(0) == 0)
				return UnitTestResult.Fail("Region/world hashes were not populated");
			if (index.GetKeysForChunk(chunkA).Count != 1 || index.GetKeysForChunk(chunkB).Count != 1)
				return UnitTestResult.Fail("Chunk index did not include multi-cell key");

			index.Remove(record.Key);
			if (index.GetChunkHash(chunkA) != 0 || index.GetChunkHash(chunkB) != 0 || index.GetWorldHash(0) != 0)
				return UnitTestResult.Fail("Removal did not clear chunk/region/world hashes");

			var other = new BuildingLifecycleRecord { WorldId = 0, Cell = 2, Layer = 1, PrefabId = "Door" };
			index.SetRecord(other, new List<BuildingChunkKey> { new BuildingChunkKey(0, 0, 0) });
			if (index.GetWorldHash(0) == 0)
				return UnitTestResult.Fail("Re-population did not update world hash");
			return UnitTestResult.Pass("Presence index hierarchy aggregates and clears correctly");
		}

		[UnitTest(name: "Building chunk/region keys encode consistently", category: "OxySync")]
		public static UnitTestResult ChunkKeyRoundTrip()
		{
			var chunk = new BuildingChunkKey(3, 5, 7);
			var decoded = BuildingChunkKey.FromLong(chunk.ToLong());
			if (decoded != chunk)
				return UnitTestResult.Fail("Chunk key long round-trip failed");
			var region = new BuildingRegionKey(3, 2, 3);
			if (BuildingRegionKey.FromLong(region.ToLong()) != region)
				return UnitTestResult.Fail("Region key long round-trip failed");
			if (chunk.Region != new BuildingRegionKey(3, 2, 3))
				return UnitTestResult.Fail("Chunk region derivation is wrong");
			if (new BuildingChunkKey(0, 2, 2).LocalIndex != 0 || new BuildingChunkKey(0, 3, 3).LocalIndex != 3)
				return UnitTestResult.Fail("Chunk local index derivation is wrong");
			return UnitTestResult.Pass("Chunk and region keys encode/decode consistently");
		}

		[UnitTest(name: "Building lifecycle placement validation rejects edge placement", category: "OxySync")]
		public static UnitTestResult PlacementValidation()
		{
			var def = Assets.GetBuildingDef("LogicGateMultiplexer");
			if (def == null)
				return UnitTestResult.Fail("LogicGateMultiplexer def missing");
			if (Grid.WidthInCells <= 0)
				return UnitTestResult.Pass("Grid unavailable; skipped placement validation test");
			if (BuildingLifecycleApplier.ArePlacementCellsValid(def, 0, Orientation.Neutral))
				return UnitTestResult.Fail("Placement at origin should be invalid for 3-wide multiplexer");
			int validCell = Grid.XYToCell(Grid.WidthInCells / 2, Grid.HeightInCells / 2);
			if (!BuildingLifecycleApplier.ArePlacementCellsValid(def, validCell, Orientation.Neutral))
				return UnitTestResult.Fail("Interior placement should be valid");
			if (BuildingLifecycleApplier.ArePlacementCellsValid(null, validCell, Orientation.Neutral))
				return UnitTestResult.Fail("Null def should be rejected");
			return UnitTestResult.Pass("Placement validation rejects out-of-bounds cells");
		}

		[UnitTest(name: "Building presence manifest codecs round-trip", category: "OxySync")]
		public static UnitTestResult ManifestCodecs()
		{
			var world = new PresenceWorldManifest { Revision = 4 };
			world.Worlds.Add(new PresenceWorldEntry { WorldId = 2, Hash = 99UL });
			if (!PresenceWorldManifestCodec.Instance.TryDecode(
				PresenceWorldManifestCodec.Instance.Encode(world), out var worldDecoded)
				|| worldDecoded.Revision != 4 || worldDecoded.Worlds.Count != 1
				|| worldDecoded.Worlds[0].WorldId != 2 || worldDecoded.Worlds[0].Hash != 99UL)
				return UnitTestResult.Fail("World manifest round-trip failed");

			var regions = new PresenceRegionManifestBatch { Revision = 4 };
			var worldRegions = new PresenceRegionManifestEntry { WorldId = 2 };
			worldRegions.Regions.Add(new PresenceRegionEntry { RegionX = 1, RegionY = 2, Hash = 123UL });
			regions.Worlds.Add(worldRegions);
			if (!PresenceRegionManifestBatchCodec.Instance.TryDecode(
				PresenceRegionManifestBatchCodec.Instance.Encode(regions), out var regionDecoded)
				|| regionDecoded.Worlds.Count != 1 || regionDecoded.Worlds[0].Regions.Count != 1
				|| regionDecoded.Worlds[0].Regions[0].Hash != 123UL)
				return UnitTestResult.Fail("Region manifest round-trip failed");

			var chunks = new PresenceChunkManifestBatch { Revision = 4 };
			var regionChunks = new PresenceChunkManifestEntry { WorldId = 2, RegionX = 1, RegionY = 2 };
			regionChunks.Chunks.Add(new PresenceChunkEntry { LocalChunkIndex = 3, Hash = 456UL });
			chunks.Regions.Add(regionChunks);
			if (!PresenceChunkManifestBatchCodec.Instance.TryDecode(
				PresenceChunkManifestBatchCodec.Instance.Encode(chunks), out var chunkDecoded)
				|| chunkDecoded.Regions.Count != 1 || chunkDecoded.Regions[0].Chunks.Count != 1
				|| chunkDecoded.Regions[0].Chunks[0].LocalChunkIndex != 3
				|| chunkDecoded.Regions[0].Chunks[0].Hash != 456UL)
				return UnitTestResult.Fail("Chunk manifest round-trip failed");

			if (PresenceWorldManifestCodec.Instance.TryDecode(null, out _)
				|| PresenceRegionManifestBatchCodec.Instance.TryDecode(new byte[] { 2, 0, 0, 0, 0, 255, 255, 255, 127 }, out _)
				|| PresenceChunkManifestBatchCodec.Instance.TryDecode(new byte[] { 2, 0, 0, 0, 0, 255, 255, 255, 127 }, out _))
				return UnitTestResult.Fail("Malformed presence manifest blob was accepted");

			return UnitTestResult.Pass("Presence manifests round-trip and reject malformed data");
		}

		private static bool BytesEqual(byte[] a, byte[] b)
		{
			if (a == null || b == null || a.Length != b.Length)
				return false;
			for (int i = 0; i < a.Length; i++)
			{
				if (a[i] != b[i])
					return false;
			}
			return true;
		}
	}
}
