using ONI_Together.Networking.Packets.World;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking
{
	internal static class ItemPopFXSync
	{
		public static bool CanBroadcast =>
			MultiplayerSession.IsHost &&
			MultiplayerSession.InActiveSession &&
			!GameServerHardSync.IsHardSyncInProgress &&
			Game.Instance != null &&
			Game.Instance.isSpawned;

		public static void SendStoragePopFX(Storage storage, GameObject go, float units)
		{
			using var _ = Profiler.Scope();
			if (storage == null || go == null)
				return;

			bool delivered = storage.fxPrefix == Storage.FXPrefix.Delivered;
			Vector3 position = (delivered ? storage.transform.GetPosition() : go.transform.GetPosition())
				+ storage.storageFXOffset;

			SendStoragePopFX(go.PrefabID().GetHashCode(), units, delivered, position);
		}

		public static void SendStoragePopFX(int prefabHash, float units, bool delivered, Vector3 position)
		{
			using var _ = Profiler.Scope();
			if (!CanBroadcast || PopFXManager.Instance == null)
				return;

			PacketSender.SendToAllClients(new ItemPopFXPacket
			{
				Style = (byte)(delivered ? ItemPopFXStyle.Delivered : ItemPopFXStyle.PickedUp),
				PrefabHash = prefabHash,
				Amount = units,
				Position = position
			});
		}

		/// <summary>
		/// Mirrors the PopFX vanilla spawns per produced item in
		/// ComplexFabricator.SpawnOrderProduct (decompilation).
		/// </summary>
		public static void SendProducedPopFX(int prefabHash, Vector3 position)
		{
			using var _ = Profiler.Scope();
			if (!CanBroadcast || PopFXManager.Instance == null)
				return;

			PacketSender.SendToAllClients(new ItemPopFXPacket
			{
				Style = (byte)ItemPopFXStyle.Produced,
				PrefabHash = prefabHash,
				Amount = 1f,
				Position = position
			});
		}

		public static void SendDigDropPopFX(Element element, float mass, Vector3 position)
		{
			using var _ = Profiler.Scope();
			if (!CanBroadcast || element == null || PopFXManager.Instance == null)
				return;

			PacketSender.SendToAllClients(new ItemPopFXPacket
			{
				Style = (byte)ItemPopFXStyle.DigDrop,
				PrefabHash = element.tag.GetHashCode(),
				Amount = mass,
				Position = position
			});
		}
	}
}
