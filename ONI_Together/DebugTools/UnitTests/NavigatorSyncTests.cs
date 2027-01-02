using System;
using System.Collections.Generic;
using ONI_Together.Networking.OxySync;
using ONI_Together.Networking.OxySync.Codecs.Navigation;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.OxySync.OxyRecon;
using ONI_Together.Networking.Transport;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class NavigatorSyncTests
	{
		private static NavigatorStateData MakeState()
		{
			return new NavigatorStateData
			{
				NetId = 1234,
				Revision = 7,
				State = NavigatorSyncStateKind.Moving,
				NavType = (byte)NavType.Floor,
				Facing = 1,
				SceneLayer = (int)Grid.SceneLayer.Move,
				WorldId = 0,
				Cell = Grid.PosToCell(new Vector3(10.5f, 12.5f, 0f)),
				Position = new Vector3(10.2f, 12.5f, 0f),
				TransitionStartPosition = new Vector3(10.5f, 12.5f, 0f),
				TargetPosition = new Vector3(12.5f, 12.5f, 0f),
				HasTransition = true,
				IsLooping = true,
				TransitionX = 1,
				TransitionY = 0,
				StartNavType = (byte)NavType.Floor,
				EndNavType = (byte)NavType.Floor,
				PreAnimHash = 111,
				AnimHash = 222,
				Speed = 3f,
				AnimSpeed = 1.5f,
				StartHostTimeMs = 1000,
				AnchorHostTimeMs = 1200,
			};
		}

		[UnitTest(name: "Navigator state codec round-trips", category: "NavigatorSync")]
		public static UnitTestResult StateCodecRoundTrip()
		{
			var state = MakeState();
			byte[] blob = NavigatorStateCodec.EncodeState(state);
			if (!NavigatorStateCodec.TryDecodeState(blob, out var decoded))
				return UnitTestResult.Fail("Failed to decode navigator state blob");

			if (decoded.NetId != state.NetId
				|| decoded.Revision != state.Revision
				|| decoded.State != state.State
				|| decoded.NavType != state.NavType
				|| decoded.Facing != state.Facing
				|| decoded.Cell != state.Cell
				|| decoded.HasTransition != state.HasTransition
				|| decoded.IsLooping != state.IsLooping
				|| decoded.TransitionX != state.TransitionX
				|| decoded.AnimHash != state.AnimHash
				|| !Mathf.Approximately(decoded.Speed, state.Speed)
				|| !Mathf.Approximately(decoded.AnimSpeed, state.AnimSpeed)
				|| decoded.StartHostTimeMs != state.StartHostTimeMs
				|| (decoded.Position - state.Position).sqrMagnitude > 0.0001f)
			{
				return UnitTestResult.Fail("Decoded navigator state differs from encoded state");
			}
			return UnitTestResult.Pass("Navigator state codec round-tripped");
		}

		[UnitTest(name: "Navigator record list rejects malformed data", category: "NavigatorSync")]
		public static UnitTestResult RecordListRejectsMalformed()
		{
			if (NavigatorStateCodec.TryDecodeRecordList(null, out _))
				return UnitTestResult.Fail("Null blob should not decode");
			if (NavigatorStateCodec.TryDecodeRecordList(new byte[] { 1, 2, 3 }, out _))
				return UnitTestResult.Fail("Truncated blob should not decode");
			if (NavigatorStateCodec.TryDecodeRecordList(new byte[] { 99, 0, 0 }, out _))
				return UnitTestResult.Fail("Wrong-version blob should not decode");
			return UnitTestResult.Pass("Malformed navigator record lists were rejected");
		}

		[UnitTest(name: "Navigator reconciliation hash ignores anchor timing", category: "NavigatorSync")]
		public static UnitTestResult ReconHashStable()
		{
			var domain = new NavigatorReconDomain(null);
			var a = MakeState();
			var b = a;
			b.Revision = 99;
			b.Position = new Vector3(11.1f, 12.5f, 0f);
			b.AnchorHostTimeMs = 5000;

			if (domain.HashRecord(a) != domain.HashRecord(b))
				return UnitTestResult.Fail("Hash changed for anchor-only differences");

			b = a;
			b.State = NavigatorSyncStateKind.Stopped;
			b.HasTransition = false;
			if (domain.HashRecord(a) == domain.HashRecord(b))
				return UnitTestResult.Fail("Hash did not change when state changed");
			var stoppedA = b;
			var stoppedB = b;
			stoppedB.Cell++;
			if (domain.HashRecord(stoppedA) == domain.HashRecord(stoppedB))
				return UnitTestResult.Fail("Hash did not change when stopped cell changed");

			b = a;
			b.NavType = (byte)NavType.Ladder;
			if (domain.HashRecord(a) == domain.HashRecord(b))
				return UnitTestResult.Fail("Hash did not change when nav type changed");

			return UnitTestResult.Pass("Navigator reconciliation hash is stable for anchor-only changes and sensitive to cell/nav type");
		}

		[UnitTest(name: "Network congestion classifies backlog with hysteresis thresholds", category: "NavigatorSync")]
		public static UnitTestResult CongestionClassification()
		{
			if (NetworkCongestion.Classify(0, 0, 0, 0) != NetworkCongestionLevel.Normal)
				return UnitTestResult.Fail("Empty queues should be Normal");
			if (NetworkCongestion.Classify(64, 0, 0, 0) != NetworkCongestionLevel.Soft)
				return UnitTestResult.Fail("64 reliable retries should be Soft");
			if (NetworkCongestion.Classify(256, 0, 0, 0) != NetworkCongestionLevel.Hard)
				return UnitTestResult.Fail("256 reliable retries should be Hard");
			if (NetworkCongestion.Classify(0, 0, 16 * 1024, 0) != NetworkCongestionLevel.Soft)
				return UnitTestResult.Fail("16 KiB pending reliable should be Soft");
			if (NetworkCongestion.Classify(0, 0, 0, 150_000) != NetworkCongestionLevel.Hard)
				return UnitTestResult.Fail("150 ms queue time should be Hard");
			var previous = NetworkCongestion.DebugOverride;
			try
			{
				NetworkCongestion.DebugOverride = NetworkCongestionLevel.Hard;
				if (NetworkCongestion.GetLevel(null) != NetworkCongestionLevel.Hard)
					return UnitTestResult.Fail("Debug override did not force Hard level");
			}
			finally
			{
				NetworkCongestion.DebugOverride = previous;
				NetworkCongestion.ClearCache();
			}
			return UnitTestResult.Pass("Congestion thresholds classify Normal/Soft/Hard and debug override works");
		}

		[SyncPriority(777)]
		public class PriorityTestBehaviour : NetworkBehaviour
		{
		}

		public class DefaultPriorityTestBehaviour : NetworkBehaviour
		{
		}

		private static int GetPriority(Type type)
		{
			return (Attribute.GetCustomAttribute(type, typeof(SyncPriorityAttribute), inherit: true) as SyncPriorityAttribute)?.Priority ?? 0;
		}

		[UnitTest(name: "OxySync built-in behaviours have intended priorities", category: "OxySync")]
		public static UnitTestResult BuiltInSyncPriorities()
		{
			if (GetPriority(typeof(NavigatorSyncer)) != 350)
				return UnitTestResult.Fail("NavigatorSyncer should be priority 350");
			if (GetPriority(typeof(NavigatorReconciliationSyncer)) != 300)
				return UnitTestResult.Fail("NavigatorReconciliationSyncer should be priority 300");
			if (GetPriority(typeof(RadboltSyncer)) != 200)
				return UnitTestResult.Fail("RadboltSyncer should be priority 200");
			if (GetPriority(typeof(RadboltDirectionSyncer)) != 180)
				return UnitTestResult.Fail("RadboltDirectionSyncer should be priority 180");
			if (GetPriority(typeof(RadboltStorageSyncer)) != 0)
				return UnitTestResult.Fail("RadboltStorageSyncer should be priority 0");
			if (GetPriority(typeof(RadiationSyncer)) != 250)
				return UnitTestResult.Fail("RadiationSyncer should be priority 250");
			if (GetPriority(typeof(ReportSyncer)) != 0)
				return UnitTestResult.Fail("ReportSyncer should be priority 0");
			if (GetPriority(typeof(RailSyncer)) != 250)
				return UnitTestResult.Fail("RailSyncer should be priority 250");
			if (GetPriority(typeof(ConduitContentsSyncer)) != 250)
				return UnitTestResult.Fail("ConduitContentsSyncer should be priority 250");
			if (GetPriority(typeof(NetworkTransform)) != 100)
				return UnitTestResult.Fail("NetworkTransform should retain legacy priority 100");
			return UnitTestResult.Pass("Built-in sync priorities match scheduling policy");
		}

		[UnitTest(name: "OxySync priority attribute schedules buckets", category: "OxySync")]
		public static UnitTestResult PriorityAttributeBuckets()
		{
			var manager = OxySyncManager.Instance;
			if (manager == null)
				return UnitTestResult.Pass("skipped: OxySyncManager not initialized");
			var priorityGo = new GameObject("PriorityTestBehaviour");
			var defaultGo = new GameObject("DefaultPriorityTestBehaviour");
			var priorityBehaviour = priorityGo.AddComponent<PriorityTestBehaviour>();
			var defaultBehaviour = defaultGo.AddComponent<DefaultPriorityTestBehaviour>();
			try
			{
				priorityBehaviour.OnSpawn();
				defaultBehaviour.OnSpawn();
				bool foundPriority = false;
				bool foundDefault = false;
				foreach (var bucket in manager.PriorityBuckets)
				{
					for (int i = 0; i < bucket.Value.Count; i++)
					{
						if (bucket.Value[i] is NativeSyncBehaviour native && native.Native == priorityBehaviour)
						{
							if (bucket.Key != 777)
								return UnitTestResult.Fail($"Priority behaviour bucketed at {bucket.Key}, expected 777");
							foundPriority = true;
						}
						if (bucket.Value[i] is NativeSyncBehaviour plain && plain.Native == defaultBehaviour)
							foundDefault = true;
					}
				}
				if (!foundPriority)
					return UnitTestResult.Fail("PriorityTestBehaviour missing from priority buckets");
				if (foundDefault)
					return UnitTestResult.Fail("DefaultPriorityTestBehaviour should not be in priority lane");
				return UnitTestResult.Pass("Priority attribute behaviour scheduled in priority bucket and default stays normal");
			}
			finally
			{
				UnityEngine.Object.Destroy(priorityGo);
				UnityEngine.Object.Destroy(defaultGo);
			}
		}
	}
}
