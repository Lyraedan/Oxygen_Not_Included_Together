using System;
using System.Collections.Generic;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Codecs.CarriedItems;
using ONI_Together.Networking.Packets.World;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	internal static class CarryStorageItemApplier
	{
		private sealed class PendingState
		{
			public CarryStorageSyncer Syncer;
			public List<CarryStorageItemRecord> Desired;
			public float NextRetry;
		}

		private const float RetryInterval = 0.25f;
		private const float TombstoneSeconds = 30f;
		private const float OrphanGraceSeconds = 1.75f;

		private static readonly Dictionary<int, PendingState> PendingBySyncer = new Dictionary<int, PendingState>();
		private static readonly Dictionary<(int SyncerId, int NetId), float> OrphanDeadlines =
			new Dictionary<(int SyncerId, int NetId), float>();
		private static readonly Dictionary<int, float> SuppressedSpawns = new Dictionary<int, float>();
		private static readonly Dictionary<int, float> ExpectedGroundSpawns = new Dictionary<int, float>();

		private static int _applyDepth;
		private static float _nextTombstonePrune;

		public static bool IsApplying => _applyDepth > 0;

		public static bool IsExpectedGroundSpawn(int netId)
		{
			if (netId == 0 || ExpectedGroundSpawns.Count == 0)
				return false;
			if (!ExpectedGroundSpawns.TryGetValue(netId, out float expiry))
				return false;
			if (Time.unscaledTime >= expiry)
			{
				ExpectedGroundSpawns.Remove(netId);
				return false;
			}
			return true;
		}

		public static bool IsSpawnSuppressed(int netId)
		{
			if (netId == 0 || SuppressedSpawns.Count == 0)
				return false;
			if (!SuppressedSpawns.TryGetValue(netId, out float expiry))
				return false;
			if (Time.unscaledTime >= expiry)
			{
				SuppressedSpawns.Remove(netId);
				return false;
			}
			return true;
		}

		private static void SuppressSpawn(int netId)
		{
			if (netId == 0)
				return;
			SuppressedSpawns[netId] = Time.unscaledTime + TombstoneSeconds;
		}

		private static void PruneTombstones()
		{
			if (SuppressedSpawns.Count == 0)
				return;
			float now = Time.unscaledTime;
			if (now < _nextTombstonePrune)
				return;
			_nextTombstonePrune = now + 5f;
			List<int> expired = null;
			foreach (var kvp in SuppressedSpawns)
			{
				if (now >= kvp.Value)
				{
					expired ??= new List<int>();
					expired.Add(kvp.Key);
				}
			}
			if (expired == null)
				return;
			for (int i = 0; i < expired.Count; i++)
				SuppressedSpawns.Remove(expired[i]);
		}

		public static void ApplyState(CarryStorageSyncer syncer, byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (syncer == null || syncer.Storage == null)
				return;
			if (blob == null || blob.Length == 0)
			{
				ApplyDesiredList(syncer, new List<CarryStorageItemRecord>());
				return;
			}
			if (!CarryStorageStateCodec.Instance.TryDecode(blob, out var records) || records == null)
			{
				DebugConsole.LogWarning("[CarryStorage] Ignored malformed carrier storage state blob");
				return;
			}
			ApplyDesiredList(syncer, records);
		}

		private static void ApplyDesiredList(CarryStorageSyncer syncer, List<CarryStorageItemRecord> records)
		{
			using var _ = Profiler.Scope();
			Storage storage = syncer?.Storage;
			if (storage == null)
				return;

			PruneTombstones();
			_applyDepth++;
			try
			{
				var desired = new HashSet<int>();
				for (int i = 0; i < records.Count; i++)
				{
					if (records[i].NetId != 0)
						desired.Add(records[i].NetId);
				}

				// Drop local carrier items the host no longer has. Departure RPCs normally did this
				// already with the exact reason; this is reconciliation for a missed departure.
				for (int i = storage.items.Count - 1; i >= 0; i--)
				{
					var local = storage.items[i];
					if (local == null)
						continue;
					int localNetId = local.GetExistingNetIdentity()?.NetId ?? 0;
					if (localNetId != 0 && desired.Contains(localNetId))
						continue;
					HandleDepartedInternal(storage, local, localNetId, CarrierItemDepartureReason.Unknown, local.transform.GetPosition());
				}

				var pending = new List<CarryStorageItemRecord>();
				for (int i = 0; i < records.Count; i++)
				{
					var record = records[i];
					if (record.NetId == 0)
						continue;
					if (IsSpawnSuppressed(record.NetId))
						continue;

					if (!TryGetItem(record.NetId, out var go))
					{
						if (!TrySpawnItem(record, storage.transform.GetPosition(), out go) || go == null)
						{
							pending.Add(record);
							continue;
						}
					}

					if (!go.TryGetComponent<Pickupable>(out var pickupable) || pickupable == null)
					{
						pending.Add(record);
						continue;
					}

					if (pickupable.storage != null && pickupable.storage != storage)
						DetachFromStorage(pickupable.storage, go);

					if (!storage.items.Contains(go))
					{
						if (!go.activeSelf)
							go.SetActive(true);
						storage.Store(go, hide_popups: true, block_events: false, do_disease_transfer: false);
					}

					ApplyRecordState(go, record);
					ClearOrphan(syncer, record.NetId);
				}

				int syncerId = syncer.GetInstanceID();
				if (pending.Count > 0)
				{
					PendingBySyncer[syncerId] = new PendingState
					{
						Syncer = syncer,
						Desired = pending,
						NextRetry = Time.unscaledTime + RetryInterval,
					};
				}
				else
				{
					PendingBySyncer.Remove(syncerId);
				}
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[CarryStorage] Error applying carrier storage: {ex}");
			}
			finally
			{
				_applyDepth--;
			}
		}

		public static void Tick(CarryStorageSyncer syncer)
		{
			if (syncer == null || syncer.Storage == null)
				return;

			int syncerId = syncer.GetInstanceID();
			float now = Time.unscaledTime;

			if (PendingBySyncer.TryGetValue(syncerId, out var pending)
				&& pending.Desired != null && pending.Desired.Count > 0
				&& now >= pending.NextRetry)
			{
				var desired = pending.Desired;
				pending.NextRetry = now + RetryInterval;
				ApplyDesiredList(syncer, desired);
			}

			PruneOrphans(syncer, syncerId);
		}

		private static void PruneOrphans(CarryStorageSyncer syncer, int syncerId)
		{
			if (OrphanDeadlines.Count == 0)
				return;

			List<(int SyncerId, int NetId)> expired = null;
			List<(int SyncerId, int NetId)> stale = null;
			float now = Time.unscaledTime;
			foreach (var kvp in OrphanDeadlines)
			{
				if (kvp.Key.SyncerId != syncerId)
					continue;
				if (now < kvp.Value)
					continue;
				expired ??= new List<(int, int)>();
				expired.Add(kvp.Key);
			}
			if (expired == null)
				return;

			Storage carrier = syncer.Storage;
			for (int i = 0; i < expired.Count; i++)
			{
				var key = expired[i];
				OrphanDeadlines.Remove(key);
				if (!TryGetItem(key.NetId, out var go) || go == null)
					continue;
				if (!go.TryGetComponent<Pickupable>(out var pickupable) || pickupable == null)
					continue;
				if (pickupable.storage != carrier)
					continue;
				if (carrier.items.Contains(go))
					continue;
				if (IsEntityManaged(go))
					continue;

				Util.KDestroyGameObject(go);
			}
		}

		public static void HandleDeparted(Storage carrier, int itemNetId, CarrierItemDepartureReason reason, Vector3 position)
		{
			using var _ = Profiler.Scope();
			if (carrier == null || itemNetId == 0)
				return;

			PruneTombstones();
			_applyDepth++;
			try
			{
				var syncer = CarryStorageHelper.GetSyncer(carrier);
				RemovePendingRecord(syncer, itemNetId);

				if (reason == CarrierItemDepartureReason.Destroyed)
				{
					SuppressSpawn(itemNetId);
					if (TryGetItem(itemNetId, out var destroyed) && destroyed != null)
						Util.KDestroyGameObject(destroyed);
					ClearOrphan(syncer, itemNetId);
					return;
				}

				if (!TryGetItem(itemNetId, out var go) || go == null)
					return;

				if (reason == CarrierItemDepartureReason.Dropped)
				{
					MoveToWorld(go, position);
					ClearOrphan(syncer, itemNetId);
					return;
				}

				HandleDepartedInternal(carrier, go, itemNetId, reason, position);
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[CarryStorage] Error applying departure for NetId {itemNetId}: {ex}");
			}
			finally
			{
				_applyDepth--;
			}
		}

		private static void HandleDepartedInternal(Storage carrier, GameObject go, int netId,
			CarrierItemDepartureReason reason, Vector3 position)
		{
			if (carrier == null || go == null)
				return;

			if (!go.TryGetComponent<Pickupable>(out var pickupable) || pickupable == null)
				return;

			if (pickupable.storage != carrier)
				return;

			if (carrier.items.Contains(go))
				carrier.Remove(go, do_disease_transfer: false);

			if (reason == CarrierItemDepartureReason.Dropped)
			{
				MoveToWorld(go, position);
				return;
			}

			var syncer = CarryStorageHelper.GetSyncer(carrier);
			if (syncer != null && netId != 0)
				OrphanDeadlines[(syncer.GetInstanceID(), netId)] = Time.unscaledTime + OrphanGraceSeconds;
		}

		private static void RemovePendingRecord(CarryStorageSyncer syncer, int netId)
		{
			if (syncer == null)
				return;
			int syncerId = syncer.GetInstanceID();
			if (!PendingBySyncer.TryGetValue(syncerId, out var pending) || pending.Desired == null)
				return;
			for (int i = pending.Desired.Count - 1; i >= 0; i--)
			{
				if (pending.Desired[i].NetId == netId)
					pending.Desired.RemoveAt(i);
			}
			if (pending.Desired.Count == 0)
				PendingBySyncer.Remove(syncerId);
		}

		private static void ClearOrphan(CarryStorageSyncer syncer, int netId)
		{
			if (syncer == null || netId == 0)
				return;
			OrphanDeadlines.Remove((syncer.GetInstanceID(), netId));
		}

		public static void DetachFromCarrierStorage(GameObject go)
		{
			if (go == null || !go.TryGetComponent<Pickupable>(out var pickupable) || pickupable == null)
				return;
			var carrier = pickupable.storage;
			if (carrier == null || !CarryStorageHelper.IsCarryStorage(carrier))
				return;

			if (carrier.items.Contains(go))
				carrier.Remove(go, do_disease_transfer: false);

			var syncer = CarryStorageHelper.GetSyncer(carrier);
			int netId = go.GetExistingNetIdentity()?.NetId ?? 0;
			if (syncer != null && netId != 0)
				OrphanDeadlines[(syncer.GetInstanceID(), netId)] = Time.unscaledTime + OrphanGraceSeconds;
		}

		/// <summary>
		/// Moves a locally stored object back to the world using vanilla Storage.Drop/MakeWorldActive
		/// semantics so Pickupable.OnStore(null), storage events, tags and trackers all update.
		/// </summary>
		public static void MoveToWorld(GameObject go, Vector3 position)
		{
			if (go == null)
				return;

			var pickupable = go.GetComponent<Pickupable>();
			var oldStorage = pickupable?.storage;
			if (oldStorage != null)
			{
				int netId = go.GetExistingNetIdentity()?.NetId ?? 0;
				if (netId != 0)
					ExpectedGroundSpawns[netId] = Time.unscaledTime + 5f;
				if (oldStorage.items.Contains(go))
				{
					oldStorage.Drop(go, do_disease_transfer: false);
				}
				else
				{
					go.transform.SetParent(null, true);
					go.Trigger((int)GameHashes.OnStore, null);
				}
			}

			if (float.IsNaN(position.x) || float.IsInfinity(position.x)
				|| float.IsNaN(position.y) || float.IsInfinity(position.y))
				return;

			go.transform.SetPosition(position);
			if (oldStorage != null && go.TryGetComponent<KBatchedAnimController>(out var anim) && anim != null)
			{
				try { anim.SetSceneLayer(Grid.SceneLayer.Ore); }
				catch { }
			}
		}

		private static void DetachFromStorage(Storage oldStorage, GameObject go)
		{
			if (oldStorage == null || go == null)
				return;
			if (oldStorage.items.Contains(go))
				oldStorage.Remove(go, do_disease_transfer: false);
		}

		private static bool TryGetItem(int netId, out GameObject go)
		{
			go = null;
			if (netId == 0)
				return false;
			if (!NetworkIdentityRegistry.TryGet(netId, out var identity) || identity == null)
				return false;
			go = identity.gameObject;
			return go != null;
		}

		private static bool TrySpawnItem(CarryStorageItemRecord record, Vector3 position, out GameObject go)
		{
			go = null;
			if (string.IsNullOrEmpty(record.PrefabTag) || record.NetId == 0)
				return false;
			if (!IsFinite(position.x) || !IsFinite(position.y) || !IsFinite(position.z))
				position = Vector3.zero;

			if (record.IsSubstance && record.ElementId != 0)
			{
				var element = ElementLoader.FindElementByHash((SimHashes)record.ElementId);
				if (element == null || element.substance == null)
					return false;

				go = element.substance.SpawnResource(position, record.Mass, record.Temperature,
					record.DiseaseIdx, record.DiseaseCount, prevent_merge: true);
				if (go == null)
					return false;

				var identity = go.AddOrGet<NetworkIdentity>();
				identity.OverrideNetId(record.NetId);
				ApplyRecordState(go, record);
				StorageItemPacket.TryConsumePending(record.NetId);
				return true;
			}

			GameObject prefab = Assets.GetPrefab(new Tag(record.PrefabTag))
				?? Assets.GetPrefab(record.PrefabTag);
			if (!CanSpawnPickupPrefab(prefab))
				return false;

			go = Util.KInstantiate(prefab, position);
			if (go == null)
				return false;

			var spawnedIdentity = go.AddOrGet<NetworkIdentity>();
			spawnedIdentity.NetId = record.NetId;
			go.SetActive(true);
			ApplyRecordState(go, record);
			spawnedIdentity.OverrideNetId(record.NetId);
			StorageItemPacket.TryConsumePending(record.NetId);
			return true;
		}

		private static bool CanSpawnPickupPrefab(GameObject prefab)
		{
			if (prefab == null || !prefab.TryGetComponent<Pickupable>(out _))
				return false;
			if (prefab.TryGetComponent<CreatureBrain>(out _)
				|| prefab.TryGetComponent<Baggable>(out _)
				|| prefab.TryGetComponent<MinionIdentity>(out _)
				|| prefab.TryGetComponent<StoredMinionIdentity>(out _)
				|| prefab.TryGetComponent<WorkerBase>(out _)
				|| prefab.TryGetComponent<Health>(out _)
				|| prefab.TryGetComponent<global::Building>(out _))
				return false;
			if (prefab.TryGetComponent<KPrefabID>(out var kpid) && kpid != null
				&& (kpid.HasTag(GameTags.Creature) || kpid.HasTag(GameTags.BaseMinion) || kpid.HasTag(GameTags.Egg)))
				return false;
			return true;
		}

		private static void ApplyRecordState(GameObject go, CarryStorageItemRecord record)
		{
			if (go == null)
				return;
			if (!go.TryGetComponent<PrimaryElement>(out var pe) || pe == null)
				return;

			if (record.Mass > 0f && IsFinite(record.Mass) && Mathf.Abs(pe.Mass - record.Mass) > 0.001f)
				pe.Mass = record.Mass;
			if (record.Temperature > 0f && IsFinite(record.Temperature) && Mathf.Abs(pe.Temperature - record.Temperature) > 0.01f)
				pe.Temperature = record.Temperature;
			if (pe.DiseaseIdx != record.DiseaseIdx || pe.DiseaseCount != record.DiseaseCount)
			{
				if (pe.DiseaseCount > 0 && pe.DiseaseIdx != byte.MaxValue)
					pe.ModifyDiseaseCount(-pe.DiseaseCount, "Carry storage sync");
				if (record.DiseaseIdx != byte.MaxValue && record.DiseaseCount > 0)
					pe.AddDisease(record.DiseaseIdx, record.DiseaseCount, "Carry storage sync");
			}
		}

		private static bool IsEntityManaged(GameObject go)
		{
			if (go == null)
				return false;
			if (go.TryGetComponent<CreatureBrain>(out _)
				|| go.TryGetComponent<Baggable>(out _)
				|| go.TryGetComponent<MinionIdentity>(out _)
				|| go.TryGetComponent<StoredMinionIdentity>(out _)
				|| go.TryGetComponent<WorkerBase>(out _))
				return true;
			return go.TryGetComponent<KPrefabID>(out var kpid) && kpid != null
				&& (kpid.HasTag(GameTags.Creature) || kpid.HasTag(GameTags.BaseMinion) || kpid.HasTag(GameTags.Egg));
		}

		private static bool IsFinite(float value)
		{
			return !float.IsNaN(value) && !float.IsInfinity(value);
		}
	}
}
