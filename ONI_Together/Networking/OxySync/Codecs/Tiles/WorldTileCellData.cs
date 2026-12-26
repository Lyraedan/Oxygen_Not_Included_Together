namespace ONI_Together.Networking.OxySync.Codecs.Tiles
{
	internal struct WorldTileCellRecord
	{
		public int WorldId;
		public int Cell;
		public ushort ElementIdx;
		public float Mass;
		public float Temperature;
		public byte DiseaseIdx;
		public int DiseaseCount;
		public bool Present;
	}
}
