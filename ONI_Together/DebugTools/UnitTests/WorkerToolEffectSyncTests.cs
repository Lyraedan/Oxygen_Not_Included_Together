using ONI_Together.Networking.OxySync.Components;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class WorkerToolEffectSyncTests
	{
		[UnitTest(name: "WorkerToolEffectSyncer: active state roundtrip", category: "OxySync")]
		public static UnitTestResult ActiveStateRoundtrip()
		{
			var target = new Vector3(12.75f, -4.5f, 0f);
			byte[] blob = WorkerToolEffectSyncer.EncodeState(true, 0x12345678, target);

			if (!WorkerToolEffectSyncer.TryDecodeState(blob, out bool active, out int contextHash, out Vector3 decodedTarget))
				return UnitTestResult.Fail("WorkerToolEffectSyncer could not decode its own active blob");

			if (!active || contextHash != 0x12345678 || decodedTarget != target)
				return UnitTestResult.Fail("WorkerToolEffectSyncer active roundtrip changed state or target");

			return UnitTestResult.Pass("WorkerToolEffectSyncer active state roundtrip OK");
		}

		[UnitTest(name: "WorkerToolEffectSyncer: inactive state roundtrip", category: "OxySync")]
		public static UnitTestResult InactiveStateRoundtrip()
		{
			byte[] blob = WorkerToolEffectSyncer.EncodeState(false, 1234, new Vector3(1f, 2f, 3f));

			if (!WorkerToolEffectSyncer.TryDecodeState(blob, out bool active, out int contextHash, out Vector3 target))
				return UnitTestResult.Fail("WorkerToolEffectSyncer could not decode its own inactive blob");

			if (active || contextHash != 0 || target != default)
				return UnitTestResult.Fail("WorkerToolEffectSyncer inactive roundtrip retained active state");

			return UnitTestResult.Pass("WorkerToolEffectSyncer inactive state roundtrip OK");
		}

		[UnitTest(name: "WorkerToolEffectSyncer: rejects malformed blob", category: "OxySync")]
		public static UnitTestResult MalformedBlobRejected()
		{
			if (WorkerToolEffectSyncer.TryDecodeState(null, out _, out _, out _))
				return UnitTestResult.Fail("Null blob should not decode");
			if (WorkerToolEffectSyncer.TryDecodeState(new byte[0], out _, out _, out _))
				return UnitTestResult.Fail("Empty blob should not decode");
			if (WorkerToolEffectSyncer.TryDecodeState(new byte[] { 99, 1 }, out _, out _, out _))
				return UnitTestResult.Fail("Unknown blob version should not decode");
			if (WorkerToolEffectSyncer.TryDecodeState(new byte[] { 1, 1, 0 }, out _, out _, out _))
				return UnitTestResult.Fail("Truncated active blob should not decode");

			return UnitTestResult.Pass("WorkerToolEffectSyncer rejects malformed blobs");
		}
	}
}
