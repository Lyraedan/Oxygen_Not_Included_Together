using System;
using System.Collections.Generic;
using System.Reflection;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Codecs.Diagnostics;
using ONI_Together.Networking.OxySync.Components;
using Shared.OxySync.Attributes;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class DiagnosticSyncTests
	{
		[UnitTest(name: "Diagnostic sync codec round-trips snapshot", category: "OxySync")]
		public static UnitTestResult CodecRoundTrip()
		{
			var snapshot = new DiagnosticSyncSnapshot
			{
				Records = new List<DiagnosticSyncRecord>
				{
					new DiagnosticSyncRecord
					{
						WorldId = 42,
						DiagnosticId = "BreathabilityDiagnostic",
						Opinion = (byte)ColonyDiagnostic.DiagnosticResult.Opinion.Concern,
						Message = "Low breathability",
						CurrentValueText = "",
						AverageValueText = "50%",
						ClickThroughNetId = 1001,
						ClickThroughNetIds = new List<int> { 1001, 1002 },
					},
					new DiagnosticSyncRecord
					{
						WorldId = 42,
						DiagnosticId = "FoodDiagnostic",
						Opinion = (byte)ColonyDiagnostic.DiagnosticResult.Opinion.Normal,
						Message = "Food is fine",
						CurrentValueText = "12,000 kcal",
						AverageValueText = "11,500 kcal",
					},
				},
				Trackers = new List<DiagnosticTrackerSeries>
				{
					new DiagnosticTrackerSeries
					{
						WorldId = 42,
						TrackerType = "BreathabilityTracker",
						Points = new List<DiagnosticChartPoint>
						{
							new DiagnosticChartPoint { Time = 10f, Value = 100f },
							new DiagnosticChartPoint { Time = 14f, Value = 50f },
						},
					},
				},
			};

			byte[] blob = DiagnosticSyncCodec.Instance.Encode(snapshot);
			if (!DiagnosticSyncCodec.Instance.TryDecode(blob, out var decoded) || decoded == null)
				return UnitTestResult.Fail("Failed to decode diagnostic snapshot");
			if (decoded.Records.Count != 2 || decoded.Trackers.Count != 1)
				return UnitTestResult.Fail("Diagnostic snapshot counts changed during roundtrip");

			var first = decoded.Records[0];
			if (first.WorldId != 42 || first.DiagnosticId != "BreathabilityDiagnostic"
				|| first.Opinion != (byte)ColonyDiagnostic.DiagnosticResult.Opinion.Concern
				|| first.Message != "Low breathability" || first.AverageValueText != "50%"
				|| first.ClickThroughNetId != 1001 || first.ClickThroughNetIds.Count != 2
				|| first.ClickThroughNetIds[1] != 1002)
				return UnitTestResult.Fail("Diagnostic record fields changed during roundtrip");

			var second = decoded.Records[1];
			if (second.CurrentValueText != "12,000 kcal" || second.AverageValueText != "11,500 kcal"
				|| second.ClickThroughNetId != 0 || second.ClickThroughNetIds.Count != 0)
				return UnitTestResult.Fail("Second diagnostic record fields changed during roundtrip");

			var series = decoded.Trackers[0];
			if (series.WorldId != 42 || series.TrackerType != "BreathabilityTracker"
				|| series.Points.Count != 2 || series.Points[0].Time != 10f
				|| series.Points[1].Value != 50f)
				return UnitTestResult.Fail("Diagnostic tracker series changed during roundtrip");

			return UnitTestResult.Pass("Diagnostic codec roundtrips snapshot data");
		}

		[UnitTest(name: "Diagnostic sync codec rejects malformed blobs", category: "OxySync")]
		public static UnitTestResult CodecRejectsMalformed()
		{
			if (DiagnosticSyncCodec.Instance.TryDecode(null, out _))
				return UnitTestResult.Fail("Null blob should be rejected");
			if (DiagnosticSyncCodec.Instance.TryDecode(Array.Empty<byte>(), out _))
				return UnitTestResult.Fail("Empty blob should be rejected");
			if (DiagnosticSyncCodec.Instance.TryDecode(new byte[] { 99 }, out _))
				return UnitTestResult.Fail("Unknown version should be rejected");

			byte[] valid = DiagnosticSyncCodec.Instance.Encode(new DiagnosticSyncSnapshot());
			byte[] truncated = new byte[valid.Length - 1];
			Array.Copy(valid, truncated, truncated.Length);
			if (DiagnosticSyncCodec.Instance.TryDecode(truncated, out _))
				return UnitTestResult.Fail("Truncated blob should be rejected");

			byte[] trailing = new byte[valid.Length + 1];
			Array.Copy(valid, trailing, valid.Length);
			if (DiagnosticSyncCodec.Instance.TryDecode(trailing, out _))
				return UnitTestResult.Fail("Trailing bytes should be rejected");

			if (DiagnosticSyncCodec.Instance.TryDecode(new byte[] { 1, 255, 255, 255, 127 }, out _))
				return UnitTestResult.Fail("Oversized record count should be rejected");

			// Version 1, one record, world 0, empty diagnostic id, invalid opinion 99.
			byte[] invalidOpinion = { 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 99 };
			if (DiagnosticSyncCodec.Instance.TryDecode(invalidOpinion, out _))
				return UnitTestResult.Fail("Invalid opinion should be rejected");

			return UnitTestResult.Pass("Malformed diagnostic blobs are rejected");
		}

		[UnitTest(name: "Diagnostic sync uses UI priority commands and SyncVar", category: "OxySync")]
		public static UnitTestResult UsesPrioritySendModes()
		{
			const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
			var blobField = typeof(ColonyDiagnosticSyncer).GetField("_snapshotBlob", flags);
			if (blobField == null)
				return UnitTestResult.Fail("ColonyDiagnosticSyncer SyncVar field missing");

			var attr = blobField.GetCustomAttribute<SyncVarAttribute>();
			if (attr == null || attr.SendMode != (int)PacketSendMode.ReliableImmediatePriority)
				return UnitTestResult.Fail("Diagnostic snapshot SyncVar is not ReliableImmediatePriority");

			var method = typeof(ColonyDiagnosticSyncer).GetMethod("CmdRequestSnapshot", flags);
			var command = method?.GetCustomAttribute<CommandAttribute>();
			if (command == null || command.SendMode != (int)PacketSendMode.ReliableImmediatePriority)
				return UnitTestResult.Fail("CmdRequestSnapshot is not ReliableImmediatePriority");

			return UnitTestResult.Pass("Diagnostic sync traffic uses the priority lane");
		}
	}
}
