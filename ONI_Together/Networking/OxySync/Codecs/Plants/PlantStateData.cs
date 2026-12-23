using System;

namespace ONI_Together.Networking.OxySync.Codecs.Plants
{
	public struct PlantStateData
	{
		public float Maturity;
		public float OldAge;
		public bool IsWilting;
		public bool HarvestWhenReady;
		public bool MarkedForHarvest;
		public bool CanBeHarvested;
		public bool IsMarkedForUproot;

		public bool ApproximatelyEquals(PlantStateData other)
		{
			return Math.Abs(Maturity - other.Maturity) < 0.0001f
				&& Math.Abs(OldAge - other.OldAge) < 0.0001f
				&& IsWilting == other.IsWilting
				&& HarvestWhenReady == other.HarvestWhenReady
				&& MarkedForHarvest == other.MarkedForHarvest
				&& CanBeHarvested == other.CanBeHarvested
				&& IsMarkedForUproot == other.IsMarkedForUproot;
		}
	}
}
