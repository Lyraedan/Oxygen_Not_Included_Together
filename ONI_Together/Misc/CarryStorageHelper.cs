using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Codecs.CarriedItems;
using ONI_Together.Networking.OxySync.Components;
using UnityEngine;

namespace ONI_Together.Misc
{
	/// <summary>
	/// The storage a worker carries pickups in (Pickupable.OnCompleteWork): dupes, rovers, Flydos.
	/// Mirrors MinionBrain/FetchDrone's own storage selection so the server and client resolve the
	/// same Storage component on carriers with more than one Storage.
	/// </summary>
	public static class CarryStorageHelper
	{
		public static bool IsCarryStorage(Storage storage)
		{
			if (storage == null)
				return false;

			if (storage.TryGetComponent<MinionBrain>(out _))
				return true;

			return IsWorkerStorage(storage);
		}

		public static bool IsWorkerStorage(Storage storage)
		{
			return storage != null
				&& storage.TryGetComponent<StandardWorker>(out var worker)
				&& worker.GetComponent<Storage>() == storage;
		}

		public static Storage ResolveCarryStorage(GameObject go)
		{
			if (go == null)
				return null;

			var storages = go.GetComponents<Storage>();
			for (int i = 0; i < storages.Length; i++)
			{
				if (IsCarryStorage(storages[i]))
					return storages[i];
			}
			return null;
		}

		public static CarryStorageSyncer GetSyncer(Storage storage)
		{
			if (storage == null)
				return null;
			return storage.TryGetComponent<CarryStorageSyncer>(out var syncer) ? syncer : null;
		}

		public static void MarkDirty(Storage storage)
		{
			var syncer = GetSyncer(storage);
			if (syncer != null)
				syncer.MarkDirty();
		}

		public static void NotifyDeparted(Storage storage, GameObject item, CarrierItemDepartureReason reason, Vector3 position)
		{
			if (storage == null || item == null || !IsCarryStorage(storage))
				return;

			var identity = item.GetExistingNetIdentity();
			if (identity == null || identity.NetId == 0)
				return;
			NotifyDeparted(storage, identity.NetId, reason, position);
		}

		public static void NotifyDeparted(Storage storage, int itemNetId, CarrierItemDepartureReason reason, Vector3 position)
		{
			if (storage == null || itemNetId == 0 || !IsCarryStorage(storage))
				return;

			var syncer = GetSyncer(storage);
			if (syncer != null)
				syncer.NotifyItemDeparted(itemNetId, reason, position);
		}
	}
}
