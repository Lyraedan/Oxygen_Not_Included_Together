namespace ONI_Together.Networking.OxySync.Codecs.CarriedItems
{
	internal struct CarryStorageItemRecord
	{
		public int NetId;
		public string PrefabTag;
		public bool IsSubstance;
		public int ElementId;
		public float Mass;
		public float Temperature;
		public byte DiseaseIdx;
		public int DiseaseCount;
	}

	public enum CarrierItemDepartureReason : byte
	{
		Unknown = 0,
		Destroyed = 1,
		Dropped = 2,
		Transferred = 3,
	}
}
