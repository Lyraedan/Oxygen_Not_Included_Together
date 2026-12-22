using System.Collections.Generic;
using System.IO;
using System.Text;
using KSerialization;
using ONI_Together.Networking.Components;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class TrailPersistenceTests
	{
		[UnitTest(name: "Trail save data serialization round-trip", category: "UI")]
		public static UnitTestResult TrailDataRoundTrip()
		{
			var original = new TrailStrokeData
			{
				Color = new Color(0.2f, 0.4f, 0.6f, 1f),
				Points = new List<Vector2>
				{
					new Vector2(1.5f, 2.5f),
					new Vector2(3.25f, -4.5f)
				}
			};

			byte[] bytes;
			using (var stream = new MemoryStream())
			{
				using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
					Serializer.Serialize(original, writer);
				bytes = stream.ToArray();
			}

			var copy = new TrailStrokeData();
			if (!Deserializer.Deserialize(copy, new FastReader(bytes)))
				return UnitTestResult.Fail("TrailStrokeData failed to deserialize");

			if (copy.Color.r != original.Color.r
				|| copy.Color.g != original.Color.g
				|| copy.Color.b != original.Color.b)
				return UnitTestResult.Fail("Trail color was not preserved");

			if (copy.Points == null || copy.Points.Count != original.Points.Count)
				return UnitTestResult.Fail("Trail point count was not preserved");

			for (int i = 0; i < original.Points.Count; i++)
			{
				if (copy.Points[i] != original.Points[i])
					return UnitTestResult.Fail("Trail point position was not preserved");
			}

			return UnitTestResult.Pass("Trail stroke survives KSerialization round-trip");
		}
	}
}
