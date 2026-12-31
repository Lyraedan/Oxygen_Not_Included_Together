namespace ONI_Together.Networking.OxySync.Codecs.Radiation
{
	internal struct RadiationChunkRecord
	{
		public int WorldId;
		public int ChunkX;
		public int ChunkY;
		public byte[] Bands;
	}
}
