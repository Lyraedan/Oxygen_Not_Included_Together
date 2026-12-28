using System.Collections.Generic;
using ONI_Together.Networking.OxySync.OxyAudit;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class OxyAuditTests
	{
		private static StorageAuditRecord Record(int netId, params (int Item, float Mass)[] items)
		{
			var record = new StorageAuditRecord { NetId = netId };
			foreach (var (item, mass) in items)
				record.Mass[item] = mass;
			return record;
		}

		[UnitTest(name: "OxyAudit: chunk hash ignores order and notices changes", category: "OxySync")]
		public static UnitTestResult HashFindsChanges()
		{
			ulong hash = StorageAudit.Hash(new[] { Record(-5, (1, 50f), (2, 10f)), Record(7, (1, 3f)) });
			if (hash != StorageAudit.Hash(new[] { Record(7, (1, 3f)), Record(-5, (2, 10f), (1, 50f)) }))
				return UnitTestResult.Fail("The order of storages or items changed the hash");
			if (hash == StorageAudit.Hash(new[] { Record(-5, (1, 50f), (2, 10f)), Record(7, (1, 4f)) }))
				return UnitTestResult.Fail("A changed mass kept the same hash");
			if (hash == StorageAudit.Hash(new[] { Record(7, (1, 50f), (2, 10f)), Record(-5, (1, 3f)) }))
				return UnitTestResult.Fail("Two storages with swapped contents kept the same hash");
			return UnitTestResult.Pass("Same contents give the same hash, different contents don't");
		}

		[UnitTest(name: "OxyAudit: compare reports wrong and missing items only", category: "OxySync")]
		public static UnitTestResult CompareReportsRealDifferences()
		{
			if (StorageAudit.Compare(Record(1, (1, 1000f), (2, 0.05f)), Record(1, (1, 995f))).Count != 0)
				return UnitTestResult.Fail("A difference within the tolerance was reported");

			var differences = StorageAudit.Compare(Record(1, (1, 50f), (2, 5f)), Record(1, (2, 5f), (3, 8f)));
			if (differences.Count != 2)
				return UnitTestResult.Fail($"Expected 2 differences, got {differences.Count}");
			foreach (var difference in differences)
			{
				bool missing = difference.ItemHash == 1 && difference.HostMass == 50f && difference.ClientMass == 0f;
				bool extra = difference.ItemHash == 3 && difference.HostMass == 0f && difference.ClientMass == 8f;
				if (!missing && !extra)
					return UnitTestResult.Fail($"Wrong difference for item {difference.ItemHash}");
			}
			return UnitTestResult.Pass("Missing and extra items are found, small differences are ignored");
		}

		[UnitTest(name: "OxyAudit: storage data roundtrip, splitting and malformed data", category: "OxySync")]
		public static UnitTestResult CodecRoundtrip()
		{
			var records = new List<StorageAuditRecord> { Record(1) };
			for (int i = 2; i < 100; i++)
				records.Add(Record(-i, (i, i * 1.5f), (i + 1000, 2f)));

			var blobs = StorageAudit.Encode(records, 800);
			var copies = new List<StorageAuditRecord>();
			foreach (var blob in blobs)
			{
				if (blob.Length > 800)
					return UnitTestResult.Fail($"Blob has {blob.Length} bytes");
				if (!StorageAudit.TryDecode(blob, out var part))
					return UnitTestResult.Fail("A valid blob was rejected");
				copies.AddRange(part);
			}
			if (blobs.Count < 2 || copies.Count != records.Count || StorageAudit.Hash(copies) != StorageAudit.Hash(records))
				return UnitTestResult.Fail("Storage data changed on the way");

			var cut = new byte[blobs[0].Length - 1];
			System.Array.Copy(blobs[0], cut, cut.Length);
			if (StorageAudit.TryDecode(cut, out _) || StorageAudit.TryDecode(null, out _))
				return UnitTestResult.Fail("Malformed data was accepted");
			return UnitTestResult.Pass($"{records.Count} storages survived {blobs.Count} parts");
		}

		[UnitTest(name: "OxyAudit: only repeated differences are confirmed", category: "OxySync")]
		public static UnitTestResult ConfirmsRepeatedDifferences()
		{
			var wrong = StorageAudit.Compare(Record(1, (1, 50f)), Record(1));
			var fine = new List<StorageDifference>();
			var findings = new AuditFindings();

			findings.Report(1, 10, wrong, 0f);
			findings.Report(1, 10, wrong, 2f);
			findings.Report(1, 10, fine, 4f);
			if (findings.Report(1, 10, wrong, 6f) != null || findings.ConfirmedGroups.Count != 0)
				return UnitTestResult.Fail("A storage that caught up in between was confirmed");
			if (findings.Report(1, 10, wrong, 7f) != null || findings.Report(1, 10, wrong, 8f) != null)
				return UnitTestResult.Fail("Confirmed too early");
			if (findings.Report(1, 10, wrong, 10f) == null || !findings.ConfirmedGroups.Contains(10))
				return UnitTestResult.Fail("A lasting difference was not confirmed");
			if (findings.Report(1, 10, wrong, 12f) != null)
				return UnitTestResult.Fail("The same difference was reported twice");

			findings.KeepGroups(new HashSet<int> { 10 });
			if (!findings.ConfirmedGroups.Contains(10))
				return UnitTestResult.Fail("A visible chunk was dropped");
			findings.ClearGroup(10);
			if (findings.ConfirmedGroups.Count != 0)
				return UnitTestResult.Fail("A matching chunk stayed marked");
			return UnitTestResult.Pass("Short delays are ignored, lasting differences are reported once");
		}
	}
}
