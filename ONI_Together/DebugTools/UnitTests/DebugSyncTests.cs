using System.Collections.Generic;
using ONI_Together.Networking.OxySync;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class DebugSyncTests
	{
		[UnitTest(name: "Debug tools: paint roundtrip and malformed data", category: "OxySync")]
		public static UnitTestResult Paint()
		{
			var cells = new List<DebugPaint>();
			for (int i = 0; i < 5; i++)
				cells.Add(new DebugPaint { Cell = i, Element = -i, Mass = i * 100f, Temperature = 300f, Disease = byte.MaxValue, DiseaseCount = i });
			byte[] blob = DebugPaint.Encode(cells, 1, 3);
			if (!DebugPaint.TryDecode(blob, out var copy) || copy.Count != 3 || copy[0].Cell != 1 || copy[2].Mass != 300f || copy[2].Element != -3 || copy[1].DiseaseCount != 2)
				return UnitTestResult.Fail("The cells changed on the way");
			System.Array.Resize(ref blob, blob.Length - 1);
			if (DebugPaint.TryDecode(blob, out _) || DebugPaint.TryDecode(null, out _) || DebugPaint.TryDecode(new byte[0], out _))
				return UnitTestResult.Fail("Malformed data was accepted");
			var broken = new List<DebugPaint> { new DebugPaint { Cell = 1, Mass = float.NaN, Temperature = 300f } };
			if (DebugPaint.TryDecode(DebugPaint.Encode(broken, 0, 1), out _))
				return UnitTestResult.Fail("A mass that crashes the simulation was accepted");
			return UnitTestResult.Pass("Painted cells survive the way to the host");
		}

		[UnitTest(name: "Debug tools: template roundtrip and malformed data", category: "OxySync")]
		public static UnitTestResult Template()
		{
			var template = new TemplateContainer { name = "test" };
			template.Init(new List<TemplateClasses.Cell> { new TemplateClasses.Cell(1, 2, SimHashes.Granite, 300f, 500f, null, 0) }, null, null, null, null);
			byte[] blob = DebugActions.Encode(template);
			if (!DebugActions.TryDecode(blob, out TemplateContainer copy) || copy.name != "test" || copy.cells.Count != 1
				|| copy.cells[0].location_y != 2 || copy.cells[0].element != SimHashes.Granite || copy.cells[0].mass != 500f)
				return UnitTestResult.Fail("The template changed on the way");
			if (DebugActions.TryDecode(null, out copy) || DebugActions.TryDecode(new byte[] { 1, 2, 3 }, out copy))
				return UnitTestResult.Fail("Malformed data was accepted");
			return UnitTestResult.Pass("Templates survive the way to the host");
		}

		[UnitTest(name: "Debug tools: geyser modification roundtrip and malformed data", category: "OxySync")]
		public static UnitTestResult Modification()
		{
			var modification = new Geyser.GeyserModification { originID = "DEV MODIFIER", massPerCycleModifier = 2f, maxPressureModifier = 5f, modifyElement = true, newElement = SimHashes.Magma };
			byte[] blob = DebugActions.Encode(modification);
			if (!DebugActions.TryDecode(blob, out Geyser.GeyserModification copy) || !copy.Equals(modification))
				return UnitTestResult.Fail("The modification changed on the way");
			System.Array.Resize(ref blob, blob.Length - 1);
			if (DebugActions.TryDecode(blob, out copy) || DebugActions.TryDecode(null, out copy))
				return UnitTestResult.Fail("Malformed data was accepted");
			return UnitTestResult.Pass("Geyser modifications survive the way to the host");
		}
	}
}
