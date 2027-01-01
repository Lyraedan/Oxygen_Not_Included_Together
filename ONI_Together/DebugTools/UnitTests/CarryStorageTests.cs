using System.Collections.Generic;
using System.Reflection;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Codecs.CarriedItems;
using ONI_Together.Networking.OxySync.Components;
using Shared.OxySync;
using Shared.OxySync.Attributes;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class CarryStorageTests
	{
		[UnitTest(name: "CarryStorageStateCodec: roundtrip and malformed rejection", category: "CarriedItems")]
		public static UnitTestResult CodecRoundtrip()
		{
			var records = new List<CarryStorageItemRecord>
			{
				new CarryStorageItemRecord
				{
					NetId = 101,
					PrefabTag = "SandStone",
					IsSubstance = true,
					ElementId = (int)SimHashes.SandStone,
					Mass = 400f,
					Temperature = 293.15f,
					DiseaseIdx = 3,
					DiseaseCount = 42
				},
				new CarryStorageItemRecord
				{
					NetId = 202,
					PrefabTag = "Meat",
					IsSubstance = false,
					Mass = 1000f,
					Temperature = 280f,
					DiseaseIdx = byte.MaxValue,
					DiseaseCount = 0
				}
			};

			byte[] blob = CarryStorageStateCodec.Instance.Encode(records);
			if (!CarryStorageStateCodec.Instance.TryDecode(blob, out var copy) || copy == null)
				return UnitTestResult.Fail("Carrier storage state failed to decode");

			if (copy.Count != 2
				|| copy[0].NetId != 101
				|| copy[0].PrefabTag != "SandStone"
				|| !copy[0].IsSubstance
				|| copy[0].ElementId != (int)SimHashes.SandStone
				|| copy[0].Mass != 400f
				|| copy[0].Temperature != 293.15f
				|| copy[0].DiseaseIdx != 3
				|| copy[0].DiseaseCount != 42
				|| copy[1].NetId != 202
				|| copy[1].PrefabTag != "Meat"
				|| copy[1].IsSubstance
				|| copy[1].Mass != 1000f)
			{
				return UnitTestResult.Fail("Carrier storage state roundtrip changed data");
			}

			if (CarryStorageStateCodec.Instance.TryDecode(null, out _))
				return UnitTestResult.Fail("Null carrier storage blob should not decode");
			if (CarryStorageStateCodec.Instance.TryDecode(new byte[] { 99, 0, 0 }, out _))
				return UnitTestResult.Fail("Unknown carrier storage version should not decode");
			if (CarryStorageStateCodec.Instance.TryDecode(new byte[] { 1, 1, 1 }, out _))
				return UnitTestResult.Fail("Truncated carrier storage blob should not decode");

			var empty = CarryStorageStateCodec.Instance.Encode(new List<CarryStorageItemRecord>());
			if (!CarryStorageStateCodec.Instance.TryDecode(empty, out var emptyCopy)
				|| emptyCopy == null || emptyCopy.Count != 0)
			{
				return UnitTestResult.Fail("Empty carrier storage state failed to decode");
			}

			return UnitTestResult.Pass("Carrier storage state codec roundtrips and validates input");
		}

		[UnitTest(name: "CarryStorageSyncer: sync modes and attributes", category: "CarriedItems")]
		public static UnitTestResult SyncModes()
		{
			var type = typeof(CarryStorageSyncer);
			if (type.GetCustomAttribute<FixedInterestGroupAttribute>() == null)
				return UnitTestResult.Fail("CarryStorageSyncer should use a fixed interest group");
			if (type.GetCustomAttribute<EventDrivenSyncAttribute>() == null)
				return UnitTestResult.Fail("CarryStorageSyncer should be event driven");

			var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
			var stateField = type.GetField("_stateBlob", flags);
			if (stateField == null)
				return UnitTestResult.Fail("CarryStorageSyncer state SyncVar field missing");
			var syncVar = stateField.GetCustomAttribute<SyncVarAttribute>();
			if (syncVar == null || syncVar.SendMode != (int)PacketSendMode.Reliable)
				return UnitTestResult.Fail("CarryStorageSyncer state SyncVar should be Reliable");

			var rpc = type.GetMethod("RpcItemDeparted", flags);
			if (rpc == null || rpc.GetCustomAttribute<ClientRpcAttribute>()?.SendMode != (int)PacketSendMode.ReliableImmediate)
				return UnitTestResult.Fail("RpcItemDeparted should be ReliableImmediate");

			var cmd = type.GetMethod("CmdRequestState", flags);
			if (cmd == null || cmd.GetCustomAttribute<CommandAttribute>()?.SendMode != (int)PacketSendMode.Reliable)
				return UnitTestResult.Fail("CmdRequestState should be Reliable");

			return UnitTestResult.Pass("CarryStorageSyncer sync modes and attributes are correct");
		}

		[UnitTest(name: "CarryStorageHelper: null storage is not a carry storage", category: "CarriedItems")]
		public static UnitTestResult NullStorage()
		{
			if (CarryStorageHelper.IsCarryStorage(null))
				return UnitTestResult.Fail("Null storage should not be a carry storage");
			return UnitTestResult.Pass("CarryStorageHelper rejects null storage");
		}
	}
}
