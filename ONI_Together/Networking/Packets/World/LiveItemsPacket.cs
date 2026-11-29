using System.Collections.Generic;
using System.IO;
using ONI_Together.DebugTools;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.World
{
	public class LiveItemsPacket : IPacket
	{
		public HashSet<int> NetIds = [];

		public void Serialize(BinaryWriter writer)
		{
			writer.Write(NetIds.Count);
			foreach (int id in NetIds)
				writer.Write(id);
		}

		public void Deserialize(BinaryReader reader)
		{
			int count = reader.ReadInt32();
			for (int i = 0; i < count; i++)
				NetIds.Add(reader.ReadInt32());
		}

		public void OnDispatched()
		{
			using var _ = Profiler.Scope();

			if (MultiplayerSession.IsHost)
				return;

			int removed = 0;
			foreach (Pickupable item in Items())
			{
				if (item.storage != null || NetIds.Contains(item.GetNetIdentity().NetId))
					continue;
				Util.KDestroyGameObject(item.gameObject);
				removed++;
			}
			DebugConsole.Log($"[RelayLive] The host knows {NetIds.Count} items, removed {removed} others.");
		}

		internal static IEnumerable<Pickupable> Items()
		{
			foreach (Pickupable item in global::Components.Pickupables.Items.ToArray())
			{
				if (item == null || item.GetNetIdentity() is not { NetId: not 0 } || item.TryGetComponent<CreatureBrain>(out _) || item.TryGetComponent<MinionIdentity>(out _) || item.TryGetComponent<Health>(out _))
					continue;
				if (!item.name.Contains("TargetLocator"))
					yield return item;
			}
		}
	}
}
