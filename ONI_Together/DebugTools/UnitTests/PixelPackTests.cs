using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Components;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class PixelPackTests
	{
		[UnitTest(name: "Pixel pack: color roundtrip and malformed data", category: "OxySync")]
		public static UnitTestResult Roundtrip()
		{
			var settings = new List<PixelPack.ColorPair>();
			for (int i = 0; i < 4; i++)
				settings.Add(new PixelPack.ColorPair { activeColor = new Color(i / 85f, 72f / 85f, 0f), standbyColor = new Color(0.972549f, 0f, i / 3f) });

			byte[] blob = PixelPackSyncer.Encode(settings);
			if (!PixelPackSyncer.TryDecode(blob, out var copy) || copy.Count != settings.Count)
				return UnitTestResult.Fail("The colors could not be read");
			for (int i = 0; i < settings.Count; i++)
				// Equals is exact, == on colors is not
				if (!copy[i].activeColor.Equals(settings[i].activeColor) || !copy[i].standbyColor.Equals(settings[i].standbyColor))
					return UnitTestResult.Fail($"Pixel {i} changed on the way");
			if (PixelPackSyncer.TryDecode(new byte[blob.Length - 1], out _) || PixelPackSyncer.TryDecode(null, out _))
				return UnitTestResult.Fail("Malformed data was accepted");
			return UnitTestResult.Pass("Colors survive the way unchanged");
		}
	}
}
