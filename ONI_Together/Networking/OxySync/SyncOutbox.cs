using System.Collections.Generic;
using ONI_Together.Misc;

namespace ONI_Together.Networking.OxySync
{
	/// <summary>
	/// Per-client host outbox for normal OxySync updates. When a client's update budget is
	/// exhausted, pending values wait here; a newer value for the same field replaces the
	/// queued one so only the latest state is delivered. Priority traffic bypasses this queue.
	/// </summary>
	internal sealed class SyncOutbox
	{
		public struct Entry
		{
			public int NetId;
			public int BehaviourId;
			public int FieldHash;
			public Variant Value;
			public int SendMode;
		}

		private sealed class Client
		{
			public readonly Dictionary<(int NetId, int BehaviourId, int FieldHash), Entry> Items =
				new Dictionary<(int NetId, int BehaviourId, int FieldHash), Entry>();
			public float Budget;
			public float LastRefillTime;
			public bool Initialized;
		}

		private readonly Dictionary<ulong, Client> _clients = new Dictionary<ulong, Client>();

		public IEnumerable<ulong> PlayerIds => _clients.Keys;

		public void Enqueue(ulong playerId, int netId, int behaviourId, int fieldHash, Variant value, int sendMode, float now, float maxBurst)
		{
			if (!_clients.TryGetValue(playerId, out var client))
			{
				client = new Client();
				_clients[playerId] = client;
			}

			if (!client.Initialized)
			{
				client.Budget = maxBurst;
				client.LastRefillTime = now;
				client.Initialized = true;
			}

			client.Items[(netId, behaviourId, fieldHash)] = new Entry
			{
				NetId = netId,
				BehaviourId = behaviourId,
				FieldHash = fieldHash,
				Value = value,
				SendMode = sendMode,
			};
		}

		public int Drain(ulong playerId, float now, float updatesPerSecond, float maxBurst, int maxEntries, List<Entry> output)
		{
			if (!_clients.TryGetValue(playerId, out var client) || client.Items.Count == 0)
				return 0;

			float elapsed = now - client.LastRefillTime;
			if (elapsed > 0f)
				client.Budget = System.Math.Min(maxBurst, client.Budget + elapsed * updatesPerSecond);
			client.LastRefillTime = now;

			int allowed = (int)client.Budget;
			if (allowed <= 0)
				return 0;
			if (allowed > maxEntries)
				allowed = maxEntries;

			int drained = 0;
			foreach (var item in client.Items)
			{
				if (drained >= allowed)
					break;

				output.Add(item.Value);
				drained++;
			}

			if (drained == 0)
				return 0;

			client.Budget -= drained;
			for (int i = 0; i < drained; i++)
			{
				var entry = output[i];
				client.Items.Remove((entry.NetId, entry.BehaviourId, entry.FieldHash));
			}

			if (client.Items.Count == 0)
				_clients.Remove(playerId);

			return drained;
		}

		public void Remove(ulong playerId, int netId, int behaviourId, int fieldHash)
		{
			if (_clients.TryGetValue(playerId, out var client))
				client.Items.Remove((netId, behaviourId, fieldHash));
		}

		public void RemoveNetId(ulong playerId, int netId)
		{
			if (!_clients.TryGetValue(playerId, out var client))
				return;
			RemoveKeys(client, key => key.NetId == netId);
		}

		public void RemoveBehaviour(ulong playerId, int netId, int behaviourId)
		{
			if (!_clients.TryGetValue(playerId, out var client))
				return;
			RemoveKeys(client, key => key.NetId == netId && key.BehaviourId == behaviourId);
		}

		private static void RemoveKeys(Client client, System.Func<(int NetId, int BehaviourId, int FieldHash), bool> match)
		{
			List<(int, int, int)> keys = null;
			foreach (var key in client.Items.Keys)
			{
				if (match(key))
					(keys ??= new List<(int, int, int)>()).Add(key);
			}

			if (keys == null)
				return;

			for (int i = 0; i < keys.Count; i++)
				client.Items.Remove(keys[i]);
		}

		public void RemoveBehaviour(int netId, int behaviourId)
		{
			List<ulong> emptyClients = null;
			foreach (var pair in _clients)
			{
				List<(int, int, int)> keys = null;
				foreach (var key in pair.Value.Items.Keys)
				{
					if (key.NetId == netId && key.BehaviourId == behaviourId)
						(keys ??= new List<(int, int, int)>()).Add(key);
				}

				if (keys == null)
					continue;

				for (int i = 0; i < keys.Count; i++)
					pair.Value.Items.Remove(keys[i]);

				if (pair.Value.Items.Count == 0)
					(emptyClients ??= new List<ulong>()).Add(pair.Key);
			}

			if (emptyClients == null)
				return;

			for (int i = 0; i < emptyClients.Count; i++)
				_clients.Remove(emptyClients[i]);
		}

		public void RetainPlayers(ICollection<ulong> activePlayers)
		{
			List<ulong> stale = null;
			foreach (var playerId in _clients.Keys)
			{
				if (!activePlayers.Contains(playerId))
					(stale ??= new List<ulong>()).Add(playerId);
			}

			if (stale == null)
				return;

			for (int i = 0; i < stale.Count; i++)
				_clients.Remove(stale[i]);
		}

		public int PendingCount(ulong playerId)
		{
			return _clients.TryGetValue(playerId, out var client) ? client.Items.Count : 0;
		}
	}
}
