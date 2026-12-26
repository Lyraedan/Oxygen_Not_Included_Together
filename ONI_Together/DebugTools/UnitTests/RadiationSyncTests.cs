using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Codecs.Radiation;
using ONI_Together.Networking.OxySync.OxyRecon;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class RadiationSyncTests
	{
		private static RadiationChunkRecord MakeRecord(byte[] bands)
		{
			return new RadiationChunkRecord { WorldId = 1, ChunkX = 3, ChunkY = 4, Bands = bands };
		}

		[UnitTest(name: "RadiationBands: values stay in their band despite jitter", category: "OxySync")]
		public static UnitTestResult Bands()
		{
			foreach (float rads in new[] { 0f, 0.5f, 1f, 7f, 250f, 9000f, 500000f })
			{
				byte band = RadiationBands.FromRads(rads);
				if (!RadiationBands.Contains(band, rads) || !RadiationBands.Contains(band, rads * 1.03f)
					|| !RadiationBands.Contains(band, rads * 0.97f))
					return UnitTestResult.Fail($"{rads} rads jitters out of band {band}");
				if (!RadiationBands.Contains(band, RadiationBands.ToRads(band)))
					return UnitTestResult.Fail($"Band {band} does not contain its own value");
				if (rads > 1f && RadiationBands.Contains(band, rads * 1.15f))
					return UnitTestResult.Fail($"Band {band} hides a doubled value");
			}
			return UnitTestResult.Pass("Radiation bands absorb jitter and keep real changes");
		}

		[UnitTest(name: "RadiationChunkCodec: roundtrip and malformed rejection", category: "OxySync")]
		public static UnitTestResult Codec()
		{
			var uniform = new byte[RadiationChunkCodec.CellsPerChunk];
			var noisy = new byte[RadiationChunkCodec.CellsPerChunk];
			for (int i = 0; i < noisy.Length; i++)
				noisy[i] = (byte)i;

			foreach (var bands in new[] { uniform, noisy })
			{
				var blob = RadiationChunkCodec.Instance.Encode(new List<RadiationChunkRecord> { MakeRecord(bands) });
				if (blob.Length > 800)
					return UnitTestResult.Fail("A chunk does not fit in one packet");
				if (!RadiationChunkCodec.Instance.TryDecode(blob, out var copy) || copy.Count != 1
					|| copy[0].WorldId != 1 || copy[0].ChunkX != 3 || copy[0].ChunkY != 4)
					return UnitTestResult.Fail("Chunk header did not survive the roundtrip");
				for (int i = 0; i < bands.Length; i++)
				{
					if (copy[0].Bands[i] != bands[i])
						return UnitTestResult.Fail($"Band {i} changed in the roundtrip");
				}

				var truncated = new byte[blob.Length - 1];
				System.Array.Copy(blob, truncated, truncated.Length);
				if (RadiationChunkCodec.Instance.TryDecode(truncated, out _))
					return UnitTestResult.Fail("Truncated blob should be rejected");
			}
			return UnitTestResult.Pass("Radiation chunk codec roundtrips and validates input");
		}

		[UnitTest(name: "RadiationPresenceDomain: applied chunk matches the host manifest", category: "OxySync")]
		public static UnitTestResult NoChurnAfterApply()
		{
			var bands = new byte[RadiationChunkCodec.CellsPerChunk];
			bands[17] = RadiationBands.FromRads(300f);
			var record = MakeRecord(bands);

			var clientDomain = new RadiationPresenceDomain();
			var host = new ChunkReconciliationEngine<long, RadiationChunkRecord>(new RadiationPresenceDomain());
			var client = new ChunkReconciliationEngine<long, RadiationChunkRecord>(clientDomain);
			host.RebuildHostRecords(new List<RadiationChunkRecord> { record });
			byte[] manifest = host.BuildWorldManifestBlob();

			var mismatches = new List<int>();
			client.ProcessWorldManifestBlob(manifest, mismatches);
			if (!mismatches.Contains(1))
				return UnitTestResult.Fail("Missing chunk did not flag the world");

			clientDomain.SetTarget(record);
			client.ProcessWorldManifestBlob(manifest, mismatches);
			if (mismatches.Contains(1))
				return UnitTestResult.Fail("Applied chunk is still reported as different");
			return UnitTestResult.Pass("Applied radiation does not trigger another reconcile");
		}
	}
}
