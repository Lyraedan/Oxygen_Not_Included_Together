using ONI_Together.DebugTools;
using ONI_Together.Networking.Components;
using UnityEngine;

namespace ONI_Together.Networking.Rockets
{
	/// <summary>
	/// Logging for rocket sync. Every line starts with [Rockets], so host and client logs can be
	/// searched and compared side by side. Info and Warn are events (a rocket got its id, a packet
	/// could not be applied); Detail is per step and can be switched off with <see cref="Detailed"/>.
	/// </summary>
	internal static class RocketLog
	{
		public static bool Detailed;

		public static void Info(string message) => DebugConsole.Log("[Rockets] " + message);

		public static void Warn(string message) => DebugConsole.LogWarning("[Rockets] " + message);

		public static void Detail(string message)
		{
			if (Detailed)
				DebugConsole.Log("[Rockets] " + message);
		}

		/// <summary>"Prefab@cell#netId", or "null".</summary>
		public static string Describe(GameObject go)
		{
			if (go == null)
				return "null";
			int netId = go.TryGetComponent<NetworkIdentity>(out var identity) ? identity.NetId : 0;
			return $"{go.PrefabID()}@{Grid.PosToCell(go)}#{netId}";
		}
	}
}
