using System.Collections.Generic;

namespace ONI_Together.Networking.OxySync.Codecs.Rails
{
	internal struct RailCell
	{
		public int Cell;
		public byte Direction;
		// 0 = empty
		public int ItemId;

		public bool SameState(RailCell other)
		{
			return Direction == other.Direction && ItemId == other.ItemId;
		}
	}

	internal struct RailItem
	{
		public int Id;
		public int PrefabHash;
		public int ElementId;
		public float Mass;
		public float Temperature;
		public byte DiseaseIdx;
		public int DiseaseCount;
	}

	internal sealed class RailBatch
	{
		// start over, drop parts that were already received
		public bool Reset;
		public bool IsLast;
		public readonly List<RailItem> Items = new List<RailItem>();
		public readonly List<RailCell> Cells = new List<RailCell>();
	}
}
