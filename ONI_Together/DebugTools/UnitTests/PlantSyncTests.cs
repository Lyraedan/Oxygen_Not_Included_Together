using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Codecs.Plants;
using ONI_Together.Networking.OxySync.Codecs.Reconciliation;
using Shared.OxySync;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class PlantSyncTests
	{
		[UnitTest(name: "ICodec: shared codec interface over plant/order/state codecs", category: "OxySync")]
		public static UnitTestResult UnifiedCodecInterface()
		{
			ICodec<PlantStateData> stateCodec = PlantStateCodec.Instance;
			var state = new PlantStateData { Maturity = 0.4f, OldAge = 0.2f, IsWilting = true };
			if (!stateCodec.TryDecode(stateCodec.Encode(state), out var stateCopy)
				|| System.Math.Abs(stateCopy.Maturity - 0.4f) > 0.0001f
				|| !stateCopy.IsWilting)
			{
				return UnitTestResult.Fail("ICodec plant state roundtrip failed");
			}

			ICodec<PlantOrderData> orderCodec = PlantOrderCodec.Instance;
			var order = new PlantOrderData { EntityTag = "BasicSingleHarvestPlantSeed", AdditionalFilterTag = "LeafMutation" };
			if (!orderCodec.TryDecode(orderCodec.Encode(order), out var orderCopy)
				|| orderCopy.EntityTag != order.EntityTag
				|| orderCopy.AdditionalFilterTag != order.AdditionalFilterTag)
			{
				return UnitTestResult.Fail("ICodec plant order roundtrip failed");
			}

			ICodec<PresenceWorldManifest> chunkWorldCodec = PresenceWorldManifestCodec.Instance;
			var world = new PresenceWorldManifest { Revision = 1 };
			world.Worlds.Add(new PresenceWorldEntry { WorldId = 0, Hash = 42UL });
			if (!chunkWorldCodec.TryDecode(chunkWorldCodec.Encode(world), out var worldCopy)
				|| worldCopy.Worlds.Count != 1 || worldCopy.Worlds[0].Hash != 42UL)
			{
				return UnitTestResult.Fail("ICodec chunk world manifest roundtrip failed");
			}

			return UnitTestResult.Pass("Shared ICodec contract works across codec implementations");
		}

		[UnitTest(name: "PlantStateCodec: state blob roundtrip", category: "OxySync")]
		public static UnitTestResult StateRoundtrip()
		{
			var original = new PlantStateData
			{
				Maturity = 0.75f,
				OldAge = 0.25f,
				IsWilting = true,
				HarvestWhenReady = true,
				MarkedForHarvest = true,
				CanBeHarvested = true,
				IsMarkedForUproot = true
			};

			byte[] blob = PlantStateCodec.Instance.Encode(original);
			if (!PlantStateCodec.Instance.TryDecode(blob, out var copy))
				return UnitTestResult.Fail("Plant state blob failed to decode");

			if (System.Math.Abs(copy.Maturity - original.Maturity) > 0.0001f
				|| System.Math.Abs(copy.OldAge - original.OldAge) > 0.0001f
				|| copy.IsWilting != original.IsWilting
				|| copy.HarvestWhenReady != original.HarvestWhenReady
				|| copy.MarkedForHarvest != original.MarkedForHarvest
				|| copy.CanBeHarvested != original.CanBeHarvested
				|| copy.IsMarkedForUproot != original.IsMarkedForUproot)
			{
				return UnitTestResult.Fail("Plant state blob roundtrip changed state");
			}

			return UnitTestResult.Pass("Plant state blob roundtrip OK");
		}

		[UnitTest(name: "PlantSpawnCodec: spawn blob roundtrip", category: "OxySync")]
		public static UnitTestResult SpawnRoundtrip()
		{
			var original = new PlantSpawnData
			{
				PlantNetId = 12345,
				ReceptacleNetId = 67890,
				Cell = 4242,
				PrefabTag = "BasicSingleHarvestPlant",
				IsWild = false,
				State = new PlantStateData
				{
					Maturity = 0.5f,
					OldAge = 0.1f,
					IsWilting = false,
					HarvestWhenReady = true,
					MarkedForHarvest = false,
					CanBeHarvested = false
				},
				MutationIds = new List<string> { "LeafMutation" }.ToArray(),
				Analyzed = true
			};

			byte[] blob = PlantSpawnCodec.Instance.Encode(original);
			if (!PlantSpawnCodec.Instance.TryDecode(blob, out var copy))
				return UnitTestResult.Fail("Plant spawn blob failed to decode");

			if (copy.PlantNetId != original.PlantNetId
				|| copy.ReceptacleNetId != original.ReceptacleNetId
				|| copy.Cell != original.Cell
				|| copy.PrefabTag != original.PrefabTag
				|| copy.IsWild != original.IsWild
				|| copy.Analyzed != original.Analyzed
				|| copy.MutationIds == null
				|| copy.MutationIds.Length != 1
				|| copy.MutationIds[0] != "LeafMutation"
				|| System.Math.Abs(copy.State.Maturity - original.State.Maturity) > 0.0001f
				|| copy.State.HarvestWhenReady != original.State.HarvestWhenReady)
			{
				return UnitTestResult.Fail("Plant spawn blob roundtrip changed data");
			}

			return UnitTestResult.Pass("Plant spawn blob roundtrip OK");
		}

		[UnitTest(name: "PlantSpawnBatchCodec: spawn batch roundtrip and malformed rejection", category: "OxySync")]
		public static UnitTestResult SpawnBatchRoundtrip()
		{
			var records = new List<PlantSpawnData>
			{
				new PlantSpawnData
				{
					PlantNetId = 101,
					ReceptacleNetId = 201,
					Cell = 1001,
					WorldId = 7,
					PrefabTag = "BasicSingleHarvestPlant",
					IsWild = false,
					State = new PlantStateData { Maturity = 0.25f, OldAge = 0.5f, CanBeHarvested = true },
					MutationIds = new[] { "LeafMutation" },
					Analyzed = true
				},
				new PlantSpawnData
				{
					PlantNetId = 102,
					ReceptacleNetId = 0,
					Cell = 2002,
					PrefabTag = "BasicForagePlantPlanted",
					IsWild = true,
					State = new PlantStateData { Maturity = 1f, IsWilting = true },
					MutationIds = new string[0],
					Analyzed = false
				}
			};

			byte[] blob = PlantSpawnBatchCodec.Instance.Encode(records);
			if (!PlantSpawnBatchCodec.Instance.TryDecode(blob, out var copy) || copy == null)
				return UnitTestResult.Fail("Plant spawn batch failed to decode");
			if (copy.Count != 2
				|| copy[0].PlantNetId != 101
				|| copy[0].ReceptacleNetId != 201
				|| copy[0].Cell != 1001
				|| copy[0].WorldId != 7
				|| copy[0].PrefabTag != "BasicSingleHarvestPlant"
				|| copy[0].MutationIds == null || copy[0].MutationIds.Length != 1
				|| !copy[0].Analyzed
				|| copy[1].PlantNetId != 102
				|| !copy[1].IsWild
				|| !copy[1].State.IsWilting)
			{
				return UnitTestResult.Fail("Plant spawn batch roundtrip changed data");
			}

			if (PlantSpawnBatchCodec.Instance.TryDecode(new byte[] { 99, 0, 0 }, out _))
				return UnitTestResult.Fail("Unknown version batch should not decode");
			if (PlantSpawnBatchCodec.Instance.TryDecode(new byte[] { 1, 255, 0 }, out _))
				return UnitTestResult.Fail("Oversized batch count should not decode");

			return UnitTestResult.Pass("Plant spawn batch codec validates input");
		}

		[UnitTest(name: "PlantOrderCodec: order blob roundtrip and malformed rejection", category: "OxySync")]
		public static UnitTestResult OrderRoundtripAndMalformed()
		{
			byte[] blob = PlantOrderCodec.Instance.Encode(new PlantOrderData
			{
				EntityTag = "BasicSingleHarvestPlantSeed",
				AdditionalFilterTag = "LeafMutation"
			});
			if (!PlantOrderCodec.Instance.TryDecode(blob, out var order))
				return UnitTestResult.Fail("Order blob failed to decode");
			string entity = order.EntityTag;
			string filter = order.AdditionalFilterTag;
			if (entity != "BasicSingleHarvestPlantSeed" || filter != "LeafMutation")
				return UnitTestResult.Fail($"Order blob roundtrip changed tags: '{entity}', '{filter}'");

			if (PlantOrderCodec.Instance.TryDecode(null, out _))
				return UnitTestResult.Fail("Null order blob should not decode");
			if (PlantOrderCodec.Instance.TryDecode(new byte[] { 99, 0, 0, 0, 0 }, out _))
				return UnitTestResult.Fail("Unknown version order blob should not decode");
			if (PlantOrderCodec.Instance.TryDecode(new byte[] { 1, 1, 2, 3 }, out _))
				return UnitTestResult.Fail("Truncated order blob should not decode");

			if (PlantStateCodec.Instance.TryDecode(new byte[] { 99, 0, 0, 0, 0 }, out _))
				return UnitTestResult.Fail("Unknown version state blob should not decode");
			if (PlantSpawnCodec.Instance.TryDecode(new byte[] { 99, 0, 0, 0, 0 }, out _))
				return UnitTestResult.Fail("Unknown version spawn blob should not decode");

			return UnitTestResult.Pass("Plant order/state/spawn codecs validate input");
		}
	}
}
