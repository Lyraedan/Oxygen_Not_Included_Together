using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Codecs.Animation;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class AnimSyncTests
	{
		[UnitTest(name: "Animation snapshot codec: roundtrip", category: "Animation")]
		public static UnitTestResult SnapshotCodecRoundtrip()
		{
			var snapshot = new AnimationSnapshotData
			{
				Revision = 7,
				HostTime = 123.5,
				HasAnim = true,
				AnimHash = 0x1234,
				Mode = (byte)KAnim.PlayMode.Once,
				BaseSpeed = 1.25f,
				PlaySpeedMultiplier = 2f,
				Elapsed = 0.75f,
				Stopped = false,
			};
			snapshot.Queue.Add(new AnimationQueueEntry
			{
				AnimHash = 0x2345,
				Mode = (byte)KAnim.PlayMode.Loop,
				Speed = 0.5f,
				TimeOffset = 0.1f,
			});
			snapshot.HiddenSymbols.Add(0x101);
			snapshot.HiddenSymbols.Add(0x202);
			snapshot.OverrideFiles.Add(new AnimationFileOverride
			{
				Name = "dupe_kanim",
				Priority = 3f,
			});
			snapshot.SymbolOverrides.Add(new AnimationSymbolOverride
			{
				TargetSymbolHash = 0x303,
				SourceKanim = "tool_kanim",
				SourceSymbolHash = 0x404,
				Priority = 2,
			});
			snapshot.Effects.Add(new AnimationEffectState
			{
				EnableEvent = "LaserOn",
				DisableEvent = "LaserOff",
				ContextHash = 0x505,
				Enabled = true,
			});

			byte[] blob = AnimationSnapshotCodec.Instance.Encode(snapshot);
			if (!AnimationSnapshotCodec.Instance.TryDecode(blob, out var copy) || copy == null)
				return UnitTestResult.Fail("Animation snapshot failed to decode");

			if (copy.Revision != snapshot.Revision
				|| Mathf.Abs((float)(copy.HostTime - snapshot.HostTime)) > 0.0001f
				|| copy.HasAnim != snapshot.HasAnim
				|| copy.AnimHash != snapshot.AnimHash
				|| copy.Mode != snapshot.Mode
				|| Mathf.Abs(copy.BaseSpeed - snapshot.BaseSpeed) > 0.0001f
				|| Mathf.Abs(copy.PlaySpeedMultiplier - snapshot.PlaySpeedMultiplier) > 0.0001f
				|| Mathf.Abs(copy.Elapsed - snapshot.Elapsed) > 0.0001f
				|| copy.Stopped != snapshot.Stopped
				|| copy.Queue.Count != 1
				|| copy.Queue[0].AnimHash != 0x2345
				|| copy.HiddenSymbols.Count != 2
				|| copy.HiddenSymbols[0] != 0x101
				|| copy.OverrideFiles.Count != 1
				|| copy.OverrideFiles[0].Name != "dupe_kanim"
				|| copy.SymbolOverrides.Count != 1
				|| copy.SymbolOverrides[0].SourceKanim != "tool_kanim"
				|| copy.Effects.Count != 1
				|| copy.Effects[0].EnableEvent != "LaserOn"
				|| !copy.Effects[0].Enabled)
			{
				return UnitTestResult.Fail("Animation snapshot roundtrip changed data");
			}

			if (AnimationSnapshotCodec.Instance.TryDecode(null, out _))
				return UnitTestResult.Fail("Null animation snapshot should not decode");
			if (AnimationSnapshotCodec.Instance.TryDecode(new byte[] { 99, 0, 0 }, out _))
				return UnitTestResult.Fail("Unknown animation snapshot version should not decode");
			if (AnimationSnapshotCodec.Instance.TryDecode(new byte[] { 1, 0, 0, 0, 0 }, out _))
				return UnitTestResult.Fail("Truncated animation snapshot should not decode");

			return UnitTestResult.Pass("Animation snapshot codec roundtrips and validates input");
		}

		[UnitTest(name: "Animation sync: uses OxySync behaviour and snapshot field", category: "Animation")]
		public static UnitTestResult UsesOxySyncBehaviour()
		{
			if (!typeof(AnimStateSyncer).IsSubclassOf(typeof(NetworkBehaviour)))
				return UnitTestResult.Fail("AnimStateSyncer is not an OxySync NetworkBehaviour");

			var field = typeof(AnimStateSyncer).GetField("_snapshotBlob", BindingFlags.Instance | BindingFlags.NonPublic);
			if (field == null || field.GetCustomAttribute<SyncVarAttribute>() == null)
				return UnitTestResult.Fail("AnimStateSyncer has no [SyncVar] snapshot field");

			if (typeof(AnimStateSyncer).GetMethod("CmdRequestSnapshot", BindingFlags.Instance | BindingFlags.NonPublic) == null)
				return UnitTestResult.Fail("AnimStateSyncer has no snapshot request command");

			return UnitTestResult.Pass("AnimStateSyncer is an OxySync NetworkBehaviour with snapshot sync and pull support");
		}

		[UnitTest(name: "Animation sync: entities discoverable", category: "Animation")]
		public static UnitTestResult NonMinionAnimEntitiesDiscoverable()
		{
			foreach (var id in NetworkIdentityRegistry.AllIdentities)
			{
				if (!id.gameObject.TryGetComponent<KBatchedAnimController>(out _))
					continue;
				if (!AnimSyncEligibility.IsAnimatedEntity(id.gameObject))
					continue;
				if (!id.gameObject.TryGetComponent<AnimStateSyncer>(out _))
					return UnitTestResult.Fail($"Entity '{id.gameObject.name}' is missing AnimStateSyncer");

				return UnitTestResult.Pass($"Entity '{id.gameObject.name}' is animation-sync-eligible");
			}

			return UnitTestResult.Fail("No animated network entities found");
		}
	}
}
