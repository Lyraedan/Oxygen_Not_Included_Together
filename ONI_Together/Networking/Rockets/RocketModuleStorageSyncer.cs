using System.Collections.Generic;
using System.Linq;
using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.States;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.Networking.Rockets
{
	/// <summary>
	/// What a rocket module holds, as the host has it: its storage (cargo, fuel, oxidizer, diamonds, data banks) and
	/// its radbolts. The same blob as StorageSyncer, but for every client: a module flies and lands on other worlds,
	/// while a world-chunk group stays with the pad it was built on. The client's own fuel burns are not made: the
	/// host's storages bring them.
	/// </summary>
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class RocketModuleStorageSyncer : NetworkBehaviour, ISim200ms
	{
		[MyCmpGet] private Storage storage;
		[MyCmpGet] private HighEnergyParticleStorage particles;
		private bool changed, askedHost;
		private int storageChangeHandle = -1;

		[SyncVar(Hook = nameof(OnHostStorage), SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _storage;

		// -1 until the host's value comes: a client does not empty its radbolts to the default 0
		[SyncVar(SendMode = (int)PacketSendMode.Reliable)]
		private float _particles = -1f;

		public override void OnSpawn()
		{
			// the identity first, so OxySync registers this behaviour under the module's NetId (not 0, shared with others)
			gameObject.AddOrGet<NetworkIdentity>().RegisterIdentity();
			base.OnSpawn();
			// the event, not Storage.OnStorageChange: a partial take (a pad port, an interior port) fires only this
			if (storage != null)
				storageChangeHandle = storage.Subscribe((int)GameHashes.OnStorageChange, OnStorageChange);
			// the first blob goes out even when the module was filled before the session began
			changed = true;
		}

		public override void OnCleanUp()
		{
			if (storage != null)
				storage.Unsubscribe(ref storageChangeHandle);
			base.OnCleanUp();
		}

		private void OnStorageChange(object _) => changed = true;

		public void Sim200ms(float dt)
		{
			if (!inSession)
				return;
			if (!isServer)
			{
				// SyncVars go out when they change: a client that came in later (a join, a hard sync) asks once
				if (!askedHost && GameClient.State == ClientState.InGame)
				{
					askedHost = true;
					CallCommand(nameof(CmdResend));
				}
				FollowParticles();
				return;
			}
			if (particles != null)
				_particles = particles.Particles;
			if (!changed || storage == null)
				return;
			changed = false;
			var blob = BuildingUtils.EncodeStorageToBytes(storage);
			if (_storage == null || !_storage.SequenceEqual(blob))
				_storage = blob;
		}

		[Command]
		private void CmdResend()
		{
			changed = true;
			MarkAllDirty();
		}

		/// <summary>The cargo bay's Empty Storage button. On the host CallCommand runs CmdEmpty right here.</summary>
		public void Empty() => CallCommand(nameof(CmdEmpty));

		/// <summary>The host drops; clients hear which items before the items themselves come (one ordered channel).</summary>
		[Command]
		private void CmdEmpty()
		{
			var dropped = new List<GameObject>();
			storage.DropAll(collect_dropped_items: dropped);
			var ids = new List<int>();
			foreach (var go in dropped)
			{
				if (go != null && go.TryGetComponent<NetworkIdentity>(out var id) && id.NetId != 0)
					ids.Add(id.NetId);
			}
			CallClientRpc(nameof(RpcDropped), ids.ToArray());
			foreach (var go in dropped)
			{
				if (go != null && go.TryGetComponent<Pickupable>(out var item) && item.storage == null)
					SpawnUtils.BroadcastResourceSpawn(go);
			}
		}

		/// <summary>
		/// A copy that has the NetId of a dropped item is that item (a chunk made in a storage gets the same NetId on
		/// both): it drops here too, and the item's spawn packet finds it. The other copies go.
		/// </summary>
		[ClientRpc]
		private void RpcDropped(int[] ids)
		{
			var dropped = new HashSet<int>(ids);
			for (int i = storage.items.Count - 1; i >= 0; i--)
			{
				var go = storage.items[i];
				if (go != null && go.TryGetComponent<NetworkIdentity>(out var id) && dropped.Contains(id.NetId))
				{
					storage.Drop(go);
					continue;
				}
				storage.items.RemoveAt(i);
				if (go != null)
					go.DeleteObject();
			}
		}

		/// <summary>
		/// The host's storage. A resend (another client joined) brings the same bytes in a new array, and a hook runs for
		/// any new array: the same contents are not rebuilt (the stored items, a selected one too, stay the objects they were).
		/// </summary>
		private void OnHostStorage(byte[] oldBlob, byte[] newBlob)
		{
			if (storage == null || newBlob == null)
				return;
			if (oldBlob != null && oldBlob.SequenceEqual(newBlob))
				return;
			BuildingUtils.RebuildStorageFromBytes(storage, newBlob);
		}

		/// <summary>
		/// The host's radbolts. Read each tick, not in a hook: an engine stores the radbolts that reach it
		/// (autoStore), and a change on the client alone would not make the host's value change again.
		/// </summary>
		private void FollowParticles()
		{
			if (particles == null || _particles < 0f || Mathf.Abs(_particles - particles.Particles) < 0.01f)
				return;
			float delta = _particles - particles.Particles;
			if (delta > 0f)
				particles.Store(delta);
			else
				particles.ConsumeAndGet(-delta);
		}
	}
}
