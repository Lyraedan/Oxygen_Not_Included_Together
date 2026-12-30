using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Codecs.Navigation;
using ONI_Together.Networking.OxySync.OxyRecon;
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
	}
}
