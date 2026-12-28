using System.Collections.Generic;

namespace ONI_Together.Networking.OxySync
{
	/// <summary>
	/// Host-side record of the newest OxySync revision sent to each client and the newest one
	/// the client acknowledged. Fields that stay unacknowledged past the repair timeout are
	/// collected for a reliable resend of the current authoritative value.
	/// </summary>
	internal sealed class SyncDeliveryTracker
	{
		public readonly struct Key
		{
			public readonly int NetId;
			public readonly int BehaviourId;
			public readonly int FieldHash;

			public Key(int netId, int behaviourId, int fieldHash)
			{
				NetId = netId;
				BehaviourId = behaviourId;
				FieldHash = fieldHash;
			}
		}

		public readonly struct PendingRepair
		{
			public readonly ulong PlayerId;
			public readonly int NetId;
			public readonly int BehaviourId;
			public readonly int FieldHash;

			public PendingRepair(ulong playerId, int netId, int behaviourId, int fieldHash)
			{
				PlayerId = playerId;
				NetId = netId;
				BehaviourId = behaviourId;
				FieldHash = fieldHash;
			}
		}

		private sealed class DeliveryState
		{
			public int NetId;
			public int BehaviourId;
			public int FieldHash;
			public uint SentRevision;
			public uint AckedRevision;
			public float LastSentTime;
			public int RepairAttempts;
		}

		private readonly Dictionary<ulong, Dictionary<Key, DeliveryState>> _players =
			new Dictionary<ulong, Dictionary<Key, DeliveryState>>();

		public void RecordSent(ulong playerId, int netId, int behaviourId, int fieldHash, uint revision, float now)
		{
			if (revision == 0)
				return;

			if (!_players.TryGetValue(playerId, out var fields))
			{
				fields = new Dictionary<Key, DeliveryState>();
				_players[playerId] = fields;
			}

			var key = new Key(netId, behaviourId, fieldHash);
			if (!fields.TryGetValue(key, out var state))
			{
				state = new DeliveryState
				{
					NetId = netId,
					BehaviourId = behaviourId,
					FieldHash = fieldHash,
				};
				fields[key] = state;
			}

			state.SentRevision = revision;
			state.LastSentTime = now;
			state.RepairAttempts = 0;
		}

		public void RecordRepairSent(ulong playerId, int netId, int behaviourId, int fieldHash, uint revision, float now)
		{
			if (revision == 0)
				return;

			if (!_players.TryGetValue(playerId, out var fields))
				return;

			if (!fields.TryGetValue(new Key(netId, behaviourId, fieldHash), out var state))
				return;

			state.SentRevision = revision;
			state.LastSentTime = now;
			if (state.RepairAttempts < 10)
				state.RepairAttempts++;
		}

		public void RecordAck(ulong playerId, int netId, int behaviourId, int fieldHash, uint revision)
		{
			if (!_players.TryGetValue(playerId, out var fields))
				return;

			if (!fields.TryGetValue(new Key(netId, behaviourId, fieldHash), out var state))
				return;

			uint acknowledged = revision > state.SentRevision ? state.SentRevision : revision;
			if (acknowledged > state.AckedRevision)
				state.AckedRevision = acknowledged;
		}

		public int CollectDueRepairs(float now, float baseTimeoutSeconds, float maxTimeoutSeconds, List<PendingRepair> repairs, int maxCount = int.MaxValue, int maxPerPlayer = int.MaxValue)
		{
			int added = 0;
			foreach (var player in _players)
			{
				int playerAdded = 0;
				foreach (var state in player.Value.Values)
				{
					if (added >= maxCount || playerAdded >= maxPerPlayer)
						break;
					if (state.SentRevision <= state.AckedRevision)
						continue;

					float timeout = baseTimeoutSeconds;
					for (int attempt = 0; attempt < state.RepairAttempts && timeout < maxTimeoutSeconds; attempt++)
						timeout = timeout * 2f;
					if (timeout > maxTimeoutSeconds)
						timeout = maxTimeoutSeconds;
					if (now - state.LastSentTime < timeout)
						continue;

					repairs.Add(new PendingRepair(player.Key, state.NetId, state.BehaviourId, state.FieldHash));
					added++;
					playerAdded++;
				}
			}

			return added;
		}

		public void ClearPending(ulong playerId, int netId, int behaviourId, int fieldHash)
		{
			if (_players.TryGetValue(playerId, out var fields))
				fields.Remove(new Key(netId, behaviourId, fieldHash));
		}

		public void RemoveBehaviour(int netId, int behaviourId)
		{
			List<ulong> emptyPlayers = null;
			foreach (var player in _players)
			{
				var keys = new List<Key>();
				foreach (var key in player.Value.Keys)
				{
					if (key.NetId == netId && key.BehaviourId == behaviourId)
						keys.Add(key);
				}

				for (int i = 0; i < keys.Count; i++)
					player.Value.Remove(keys[i]);

				if (player.Value.Count == 0)
					(emptyPlayers ??= new List<ulong>()).Add(player.Key);
			}

			if (emptyPlayers == null)
				return;

			for (int i = 0; i < emptyPlayers.Count; i++)
				_players.Remove(emptyPlayers[i]);
		}

		public void RemovePlayer(ulong playerId)
		{
			_players.Remove(playerId);
		}

		public void RetainPlayers(ICollection<ulong> activePlayers)
		{
			List<ulong> stale = null;
			foreach (var playerId in _players.Keys)
			{
				if (!activePlayers.Contains(playerId))
					(stale ??= new List<ulong>()).Add(playerId);
			}

			if (stale == null)
				return;

			for (int i = 0; i < stale.Count; i++)
				_players.Remove(stale[i]);
		}

		public int CountUnacked(ulong playerId)
		{
			if (!_players.TryGetValue(playerId, out var fields))
				return 0;

			int count = 0;
			foreach (var state in fields.Values)
			{
				if (state.SentRevision > state.AckedRevision)
					count++;
			}

			return count;
		}
	}
}
