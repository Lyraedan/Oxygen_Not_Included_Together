using System;
using System.Collections.Generic;
using System.Reflection;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Codecs.Research;
using ONI_Together.Networking.OxySync.Components;
using Shared.OxySync.Attributes;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class ResearchSyncTests
	{
		[UnitTest(name: "Research state codec round-trip", category: "OxySync")]
		public static UnitTestResult StateRoundTrip()
		{
			var input = new ResearchStateSnapshot
			{
				ActiveTechId = "TechA",
				UseGlobalPointInventory = true,
			};
			input.QueueTechIds.AddRange(new[] { "TechA", "TechB" });
			input.CompletedTechIds.AddRange(new[] { "TechC", "TechD" });
			input.UnlockedPoiTechIds["TechE"] = new List<string> { "Poi1", "Poi2" };

			byte[] data = ResearchStateCodec.Instance.Encode(input);
			if (!ResearchStateCodec.Instance.TryDecode(data, out var output))
				return UnitTestResult.Fail("Failed to decode encoded state");

			if (output.ActiveTechId != "TechA" || !output.UseGlobalPointInventory)
				return UnitTestResult.Fail("Active tech or global inventory flag mismatch");
			if (output.QueueTechIds.Count != 2
				|| output.QueueTechIds[0] != "TechA"
				|| output.QueueTechIds[1] != "TechB")
				return UnitTestResult.Fail("Queue order mismatch");
			if (output.CompletedTechIds.Count != 2
				|| !output.CompletedTechIds.Contains("TechC")
				|| !output.CompletedTechIds.Contains("TechD"))
				return UnitTestResult.Fail("Completed techs mismatch");
			if (!output.UnlockedPoiTechIds.TryGetValue("TechE", out var poiIds)
				|| poiIds.Count != 2
				|| poiIds[0] != "Poi1"
				|| poiIds[1] != "Poi2")
				return UnitTestResult.Fail("POI unlocks mismatch");

			return UnitTestResult.Pass("Research state codec round-trips");
		}

		[UnitTest(name: "Research state encoding is deterministic", category: "OxySync")]
		public static UnitTestResult StateEncodingIsDeterministic()
		{
			var a = new ResearchStateSnapshot();
			a.CompletedTechIds.AddRange(new[] { "TechB", "TechA" });
			a.UnlockedPoiTechIds["TechC"] = new List<string> { "PoiB", "PoiA" };

			var b = new ResearchStateSnapshot();
			b.CompletedTechIds.AddRange(new[] { "TechA", "TechB" });
			b.UnlockedPoiTechIds["TechC"] = new List<string> { "PoiA", "PoiB" };

			byte[] dataA = ResearchStateCodec.Instance.Encode(a);
			byte[] dataB = ResearchStateCodec.Instance.Encode(b);
			if (!BytesEqual(dataA, dataB))
				return UnitTestResult.Fail("Equivalent state snapshots encoded to different bytes");

			return UnitTestResult.Pass("Set-like state fields encode in stable order");
		}

		[UnitTest(name: "Research progress codec round-trip", category: "OxySync")]
		public static UnitTestResult ProgressRoundTrip()
		{
			var input = new ResearchProgressSnapshot();
			input.GlobalPoints["basic"] = 12.5f;
			input.GlobalPoints["advanced"] = 3.25f;
			input.TechProgress.Add(new ResearchTechProgress
			{
				TechId = "TechA",
				Points = new Dictionary<string, float>
				{
					["basic"] = 5.5f,
					["advanced"] = 7.75f,
				},
			});
			input.TechProgress.Add(new ResearchTechProgress
			{
				TechId = "TechB",
				Points = new Dictionary<string, float>
				{
					["space"] = 0.333f,
				},
			});

			byte[] data = ResearchProgressCodec.Instance.Encode(input);
			if (!ResearchProgressCodec.Instance.TryDecode(data, out var output))
				return UnitTestResult.Fail("Failed to decode encoded progress");

			if (output.GlobalPoints["basic"] != 12.5f || output.GlobalPoints["advanced"] != 3.25f)
				return UnitTestResult.Fail("Global points mismatch");
			if (output.TechProgress.Count != 2)
				return UnitTestResult.Fail($"Expected 2 tech entries, got {output.TechProgress.Count}");

			var techA = output.TechProgress.Find(entry => entry.TechId == "TechA");
			if (techA == null
				|| techA.Points["basic"] != 5.5f
				|| techA.Points["advanced"] != 7.75f)
				return UnitTestResult.Fail("TechA progress mismatch");

			var techB = output.TechProgress.Find(entry => entry.TechId == "TechB");
			if (techB == null || techB.Points["space"] != 0.333f)
				return UnitTestResult.Fail("TechB progress mismatch");

			return UnitTestResult.Pass("Research progress codec round-trips");
		}

		[UnitTest(name: "Research progress encoding is deterministic", category: "OxySync")]
		public static UnitTestResult ProgressEncodingIsDeterministic()
		{
			var a = new ResearchProgressSnapshot();
			a.GlobalPoints["advanced"] = 2f;
			a.GlobalPoints["basic"] = 1f;
			a.TechProgress.Add(new ResearchTechProgress
			{
				TechId = "TechB",
				Points = new Dictionary<string, float> { ["advanced"] = 2f, ["basic"] = 1f },
			});
			a.TechProgress.Add(new ResearchTechProgress
			{
				TechId = "TechA",
				Points = new Dictionary<string, float> { ["basic"] = 1f },
			});

			var b = new ResearchProgressSnapshot();
			b.GlobalPoints["basic"] = 1f;
			b.GlobalPoints["advanced"] = 2f;
			b.TechProgress.Add(new ResearchTechProgress
			{
				TechId = "TechA",
				Points = new Dictionary<string, float> { ["basic"] = 1f },
			});
			b.TechProgress.Add(new ResearchTechProgress
			{
				TechId = "TechB",
				Points = new Dictionary<string, float> { ["basic"] = 1f, ["advanced"] = 2f },
			});

			if (!BytesEqual(ResearchProgressCodec.Instance.Encode(a), ResearchProgressCodec.Instance.Encode(b)))
				return UnitTestResult.Fail("Equivalent progress snapshots encoded to different bytes");

			return UnitTestResult.Pass("Progress points encode in stable order");
		}

		[UnitTest(name: "Research codec rejects malformed blobs", category: "OxySync")]
		public static UnitTestResult CodecRejectsMalformed()
		{
			if (ResearchStateCodec.Instance.TryDecode(Array.Empty<byte>(), out _))
				return UnitTestResult.Fail("Empty state blob should be rejected");
			if (ResearchStateCodec.Instance.TryDecode(new byte[] { 99 }, out _))
				return UnitTestResult.Fail("Unknown state version should be rejected");

			byte[] valid = ResearchProgressCodec.Instance.Encode(new ResearchProgressSnapshot());
			byte[] truncated = new byte[valid.Length - 1];
			Array.Copy(valid, truncated, truncated.Length);
			if (ResearchProgressCodec.Instance.TryDecode(truncated, out _))
				return UnitTestResult.Fail("Truncated progress blob should be rejected");

			return UnitTestResult.Pass("Malformed research blobs are rejected");
		}

		[UnitTest(name: "Research sync uses UI priority send modes", category: "OxySync")]
		public static UnitTestResult UsesUiPrioritySendModes()
		{
			const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
			var stateField = typeof(ResearchSyncer).GetField("_stateBlob", flags);
			var progressField = typeof(ResearchSyncer).GetField("_progressBlob", flags);
			if (stateField == null || progressField == null)
				return UnitTestResult.Fail("ResearchSyncer SyncVar field missing");

			var stateAttr = stateField.GetCustomAttribute<SyncVarAttribute>();
			var progressAttr = progressField.GetCustomAttribute<SyncVarAttribute>();
			if (stateAttr == null || stateAttr.SendMode != (int)PacketSendMode.ReliableImmediatePriority)
				return UnitTestResult.Fail("Research state SyncVar is not ReliableImmediatePriority");
			if (progressAttr == null || progressAttr.SendMode != (int)PacketSendMode.ReliablePriority)
				return UnitTestResult.Fail("Research progress SyncVar is not ReliablePriority");

			foreach (string methodName in new[] { "CmdSelectResearch", "CmdCancelResearch" })
			{
				var method = typeof(ResearchSyncer).GetMethod(methodName, flags);
				var attr = method?.GetCustomAttribute<CommandAttribute>();
				if (attr == null || attr.SendMode != (int)PacketSendMode.ReliableImmediatePriority)
					return UnitTestResult.Fail($"{methodName} is not ReliableImmediatePriority");
			}

			return UnitTestResult.Pass("Research sync traffic bypasses the world packet queue");
		}

		private static bool BytesEqual(byte[] a, byte[] b)
		{
			if (a.Length != b.Length)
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
