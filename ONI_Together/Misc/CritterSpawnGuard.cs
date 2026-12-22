using ONI_Together.Networking;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Scripts.Creatures;
using UnityEngine;

namespace ONI_Together.Misc
{
	internal static class CritterSpawnGuard
	{
		public static bool IsCritter(GameObject go)
		{
			if (go == null)
				return false;

			if (go.GetComponent<CreatureBrain>() != null || go.GetComponent<CreatureMultiplayerInitializer>() != null)
				return true;

			var prefabId = go.GetComponent<KPrefabID>();
			return prefabId != null && prefabId.HasTag(GameTags.Creature);
		}

		public static bool ShouldRejectLocalClientSpawn(bool hostSpawned)
		{
			return !hostSpawned
				&& MultiplayerSession.IsClient
				&& MultiplayerSession.InActiveSession
				&& Game.Instance != null
				&& Game.Instance.isSpawned
				&& !SpawnPrefabPacket.ProcessingIncoming
				&& !GameClient.IsHardSyncInProgress;
		}
	}
}
