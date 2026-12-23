namespace ONI_Together.Networking.OxySync.Codecs.Plants
{
	public struct PlantSpawnData
	{
		public int PlantNetId;
		public int ReceptacleNetId;
		public int Cell;
		public int WorldId;
		public string PrefabTag;
		public bool IsWild;
		public PlantStateData State;
		public string[] MutationIds;
		public bool Analyzed;
	}
}
