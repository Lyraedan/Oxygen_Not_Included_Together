using UnityEngine;

namespace ONI_Together.Networking.OxySync.Codecs.Radiation
{
	// Radiation changes a bit every tick. Rounding it to bands keeps the chunk hashes stable.
	internal static class RadiationBands
	{
		private const float Ratio = 1.06f;
		private const float Overlap = 1.04f;
		private const float MinRads = 1f;

		private static readonly float LogRatio = Mathf.Log(Ratio);

		public static byte FromRads(float rads)
		{
			if (float.IsNaN(rads) || rads < MinRads)
				return 0;
			if (float.IsInfinity(rads))
				return byte.MaxValue;
			return (byte)Mathf.Clamp(1 + Mathf.FloorToInt(Mathf.Log(rads) / LogRatio), 1, byte.MaxValue);
		}

		public static float ToRads(byte band)
		{
			return band == 0 ? 0f : Mathf.Exp((band - 0.5f) * LogRatio);
		}

		public static bool Contains(byte band, float rads)
		{
			if (band == 0)
				return rads < MinRads * Overlap;
			float low = Mathf.Exp((band - 1) * LogRatio);
			return rads >= low / Overlap && rads < low * Ratio * Overlap;
		}
	}
}
