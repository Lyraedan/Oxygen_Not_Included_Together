using System.Collections.Generic;
using UnityEngine;

namespace ONI_Together.Networking.Rockets
{
	/// <summary>
	/// Dupes a MinionStorage holds (an escape pod, a lander, the seat of a base-game rocket). The host's dupe goes into
	/// it and comes out of it with another NetId; on a client the storage's own syncer does the same when its rocket is
	/// there. The entity reconciliation sees the host's change sooner, and would delete the dupe before it is taken in
	/// or make a second one before it is let out: it asks here first.
	/// </summary>
	public static class StoredDupes
	{
		private const float TakeInTime = 10f;
		private const float ForgetTime = 60f;
		private static readonly Dictionary<int, float> goneSince = new Dictionary<int, float>();

		/// <summary>This client holds the dupe in a storage, which lets it out.</summary>
		public static bool IsStoredHere(string name)
		{
			foreach (var storage in global::Components.MinionStorages.Items)
				foreach (var info in storage.GetStoredMinionInfo())
					if (info.name == name)
						return true;
			return false;
		}

		/// <summary>The host has this dupe no more; for a while it may have gone into a storage there that takes it in here too.</summary>
		public static bool MayBeTakenIn(GameObject dupe, int netId)
		{
			if (!dupe.TryGetComponent<MinionIdentity>(out _))
				return false;
			float now = Time.unscaledTime;
			if (!goneSince.TryGetValue(netId, out float since) || now - since > ForgetTime)
				goneSince[netId] = since = now;
			return now - since < TakeInTime;
		}
	}
}
