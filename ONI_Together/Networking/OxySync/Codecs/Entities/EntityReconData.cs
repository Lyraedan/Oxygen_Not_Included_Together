using UnityEngine;

namespace ONI_Together.Networking.OxySync.Codecs.Entities
{
	internal static class EntityReconKind
	{
		internal const byte Duplicant = 1;
		internal const byte Critter = 2;
		internal const byte Egg = 3;
	}

	internal struct EntityReconRecord
	{
		public int NetId;
		public int WorldId;
		public Vector3 Position;
		public byte Kind;
		public string PrefabTag;

		// Duplicant identity only. Live state (vitals, skills, effects, position)
		// stays with the existing entity syncers.
		public int PersonalityHash;
		public string Name;
		public string NameStringKey;
		public string GenderStringKey;
		public string StickerType;
		public int VoiceIdx;
		public float ArrivalTime;

		// Initial primary element values for critters/eggs.
		public float Mass;
		public float Temperature;
		public byte DiseaseIdx;
		public int DiseaseCount;
	}
}
