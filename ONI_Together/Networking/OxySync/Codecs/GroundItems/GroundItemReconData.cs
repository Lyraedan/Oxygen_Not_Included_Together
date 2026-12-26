using UnityEngine;

namespace ONI_Together.Networking.OxySync.Codecs.GroundItems
{
	internal struct GroundItemReconRecord
	{
		public int NetId;
		public int WorldId;
		public Vector3 Position;
		public string PrefabTag;
		public bool IsSubstance;
		public int ElementId;
		public bool IsActive;
		public float Mass;
		public float Temperature;
		public byte DiseaseIdx;
		public int DiseaseCount;
	}
}
