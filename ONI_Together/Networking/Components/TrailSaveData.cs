using KSerialization;
using System.Collections.Generic;
using System.Runtime.Serialization;
using UnityEngine;

namespace ONI_Together.Networking.Components
{
	[SerializationConfig(MemberSerialization.OptIn)]
	public class TrailStrokeData
	{
		[Serialize]
		public Color Color;

		[Serialize]
		public List<Vector2> Points = new List<Vector2>();
	}

	[SerializationConfig(MemberSerialization.OptIn)]
	public class TrailSaveData : KMonoBehaviour
	{
		[Serialize]
		public List<TrailStrokeData> Strokes = new List<TrailStrokeData>();

		[OnSerializing]
		private void OnSerialize()
		{
			PingManager pingManager = PingManager.Instance;
			if (pingManager != null)
				Strokes = pingManager.ExportTrails();
		}
	}
}
