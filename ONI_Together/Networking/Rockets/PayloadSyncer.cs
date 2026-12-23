using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Networking.States;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ONI_Together.Networking.Rockets
{
	/// <summary>
	/// A payload (RailGunPayload state machine: a rocket's debris, an orbital cargo pod, an interplanetary
	/// launcher's shot) as the host has it. The host makes it; a client gets it from the host's spawn broadcast,
	/// then takes the host's route, its hex on the starmap and the x it lands at (StartLand picks a random one on
	/// each peer). Its contents are the host's too; when a dupe empties it on the host, the dropped items go to the
	/// clients with the host's NetIds.
	/// </summary>
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class PayloadSyncer : NetworkBehaviour, ISim200ms
	{
		private const int Reliable = (int)PacketSendMode.Reliable;
		private const int NoHex = int.MinValue;

		// the host's route (RailGunPayload Launch / Travel): launched from a world or sent from a hex, takeoff speed,
		// source, destination; a client takes it in its tick once _toQ, sent last, has come
		[SyncVar(SendMode = Reliable)]
		private bool _launched;

		[SyncVar(SendMode = Reliable)]
		private float _takeoffVelocity;

		[SyncVar(SendMode = Reliable)]
		private int _fromR, _fromQ, _toR, _toQ = NoHex;

		[SyncVar(SendMode = Reliable)]
		private int _hexR = NoHex, _hexQ = NoHex;

		[SyncVar(SendMode = Reliable)]
		private float _landX = -1f;

		// the host's storage blob (BuildingUtils)
		[SyncVar(SendMode = Reliable)]
		private byte[] _contents;

		// the host's empty order (DropAllWorkable's chore)
		[SyncVar(SendMode = Reliable)]
		private bool _emptyOrdered;

		[MyCmpGet] private Pickupable pickupable;
		[MyCmpGet] private Storage storage;
		[MyCmpGet] private ClusterGridEntity entity;
		[MyCmpGet] private ClusterDestinationSelector selector;
		[MyCmpGet] private DropAllWorkable workable;
		private bool askedHost, routeTaken, fromHost;
		// set by the game before this behaviour has spawned (OxySync would take it as already sent): goes out in the tick
		private (AxialI from, AxialI to, bool launched, float takeoffVelocity)? hostRoute;
		private byte[] appliedContents;
		// the blob is built only when the storage changes (as StorageSyncer's _storageDirty); held: what DroppedAll dropped
		private bool changed = true;
		private readonly List<GameObject> held = new List<GameObject>();
		private int storageChangeHandle = -1, droppedAllHandle = -1;

		/// <summary>True while this client takes the host's empty order: DropAll then is no request.</summary>
		public bool ApplyingEmpty { get; private set; }

		public override void OnPrefabInit()
		{
			base.OnPrefabInit();
			// debris and cargo pods come off the grid (in space, as the host's are after MoveToSpace); a launcher's shot
			// comes on the grid, on top of the launcher
			if (!MultiplayerSession.IsClient || !SpawnPrefabPacket.ProcessingIncoming)
				return;
			// made here from the host's spawn broadcast (not loaded from a save): it takes the host's route
			fromHost = true;
			if (!Grid.IsValidCell(Grid.PosToCell(transform.GetPosition())))
				pickupable.deleteOffGrid = false;
		}

		/// <summary>The host's game sends it off (RailGunPayload Launch / Travel); it goes out in the next tick.</summary>
		public void HostRoute(AxialI from, AxialI to, bool launched, float takeoffVelocity)
			=> hostRoute = (from, to, launched, takeoffVelocity);

		public override void OnSpawn()
		{
			// the identity first, so OxySync registers this behaviour under the payload's NetId
			gameObject.AddOrGet<NetworkIdentity>().RegisterIdentity();
			base.OnSpawn();
			storageChangeHandle = storage.Subscribe((int)GameHashes.OnStorageChange, _ => changed = true);
			droppedAllHandle = Subscribe((int)GameHashes.DroppedAll, OnDroppedAll);
			storage.onDestroyItemsDropped += OnDestroyItemsDropped;
		}

		public override void OnCleanUp()
		{
			storage.Unsubscribe(ref storageChangeHandle);
			Unsubscribe(ref droppedAllHandle);
			base.OnCleanUp();
		}

		/// <summary>
		/// A storage drops what it holds when its object goes. The client's contents are copies of the host's, whose
		/// items come as spawns: the copies go with the payload.
		/// </summary>
		private void OnDestroyItemsDropped(List<GameObject> items)
		{
			if (!MultiplayerSession.IsClient)
				return;
			foreach (var item in items)
				Util.KDestroyGameObject(item);
		}

		public void Sim200ms(float dt)
		{
			if (!inSession)
				return;
			var smi = gameObject.GetSMI<RailGunPayload.StatesInstance>();
			if (smi == null || !smi.IsRunning())
				return;
			if (isServer)
			{
				ReadHost(smi);
				return;
			}
			if (GameClient.State != ClientState.InGame)
				return;
			if (!askedHost)
			{
				// SyncVars go out when they change: a client that came in later (a join, a hard sync) asks once
				askedHost = true;
				CallCommand(nameof(CmdResend));
			}
			Follow(smi);
		}

		[Command]
		private void CmdResend() => MarkAllDirty();

		/// <summary>
		/// The Empty / Cancel Empty button of a client: its chore here is the host's order, so it asks for the other state.
		/// Not before the payload has spawned here: a saved order calls DropAll from DropAllWorkable.OnSpawn.
		/// </summary>
		public void RequestEmpty()
		{
			if (isSpawned)
				CallCommand(nameof(CmdEmpty), workable.Chore == null);
		}

		[Command]
		private void CmdEmpty(bool on)
		{
			var smi = gameObject.GetSMI<RailGunPayload.StatesInstance>();
			if (smi == null || !smi.IsInsideState(smi.sm.grounded))
				return;
			bool ordered = workable.Chore != null;
			if (on != ordered)
				workable.DropAll();
		}

		/// <summary>A dupe emptied the host's payload: what fell out goes to the clients (the payload deletes itself now).</summary>
		private void OnDroppedAll(object _)
		{
			if (!isServer || !inSession)
				return;
			foreach (var go in held)
			{
				if (go != null && go.TryGetComponent<Pickupable>(out var item) && item.storage == null)
					SpawnUtils.BroadcastResourceSpawn(go);
			}
			held.Clear();
		}

		private void ReadHost(RailGunPayload.StatesInstance smi)
		{
			_emptyOrdered = workable.Chore != null;
			if (hostRoute.HasValue)
			{
				var route = hostRoute.Value;
				hostRoute = null;
				_launched = route.launched;
				_takeoffVelocity = route.takeoffVelocity;
				_fromR = route.from.r;
				_fromQ = route.from.q;
				_toR = route.to.r;
				_toQ = route.to.q;
			}
			if (smi.IsInsideState(smi.sm.takeoff) || smi.IsInsideState(smi.sm.travel))
			{
				_hexR = entity.Location.r;
				_hexQ = entity.Location.q;
			}
			else
			{
				if (_landX < 0f && smi.IsInsideState(smi.sm.landing))
					_landX = transform.GetPosition().x;
				_hexR = NoHex;
				_hexQ = NoHex;
			}
			if (!changed)
				return;
			changed = false;
			_contents = BuildingUtils.EncodeStorageToBytes(storage);
			held.Clear();
			held.AddRange(storage.items);
		}

		/// <summary>
		/// The host's route once (a payload that is already on its way here, loaded from the save, keeps it); in space
		/// the host's hex (its arrival lands it here too); falling, the host's x; and the host's contents.
		/// </summary>
		private void Follow(RailGunPayload.StatesInstance smi)
		{
			if (fromHost && !routeTaken && _toQ != NoHex && smi.IsInsideState(smi.sm.grounded))
			{
				routeTaken = true;
				TakeRoute(smi);
			}
			if (smi.IsInsideState(smi.sm.travel))
			{
				// the host's hex; once the host's has come down, its destination (arriving there lands it here too)
				var hex = entity.Location;
				if (_hexR != NoHex)
					hex = new AxialI(_hexR, _hexQ);
				else if (_landX >= 0f)
					hex = selector.GetDestination();
				if (entity.Location != hex)
					RocketSyncer.Hop(entity, hex, 0f);
			}
			else if (_landX >= 0f && smi.IsInsideState(smi.sm.landing.landing))
			{
				var pos = transform.GetPosition();
				if (Mathf.Abs(pos.x - _landX) > 0.01f)
					transform.SetPosition(new Vector3(_landX, pos.y, pos.z));
			}
			if (_emptyOrdered != (workable.Chore != null))
			{
				// the game's own order here (client dupes do no chores): its status item, and the menu's Cancel Empty
				ApplyingEmpty = true;
				workable.DropAll();
				ApplyingEmpty = false;
				Game.Instance.userMenu.Refresh(gameObject);
			}
			if (_contents == null || ReferenceEquals(_contents, appliedContents))
				return;
			bool same = appliedContents != null && _contents.SequenceEqual(appliedContents);
			appliedContents = _contents;
			if (same)
				return;
			BuildingUtils.RebuildStorageFromBytes(storage, _contents);
			// in space the items would delete themselves when they spawn, as the host's would without MoveToSpace
			if (!Grid.IsValidCell(Grid.PosToCell(transform.GetPosition())))
				storage.SetContentsDeleteOffGrid(false);
		}

		private void TakeRoute(RailGunPayload.StatesInstance smi)
		{
			var from = new AxialI(_fromR, _fromQ);
			var to = new AxialI(_toR, _toQ);
			if (_launched)
			{
				smi.takeoffVelocity = _takeoffVelocity;
				smi.Launch(from, to);
			}
			else
				smi.Travel(from, to);
			RocketLog.Info($"client: payload #{NetId} {gameObject.PrefabID()} goes {from.q},{from.r} -> {to.q},{to.r} as on the host");
		}
	}
}
