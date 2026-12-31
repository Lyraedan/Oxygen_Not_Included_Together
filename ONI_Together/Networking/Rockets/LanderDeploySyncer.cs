using ONI_Together.Networking.Components;
using ONI_Together.Networking.States;
using ONI_Together.Scripts.Creatures;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.Networking.Rockets
{
	/// <summary>
	/// The lander of a Pioneer or Scout module (JettisonableCargoModule) and its deploy, as state. The host's module says
	/// which lander and rover it holds and, once its lander left, which one, where and with which dupe; a client's module
	/// follows: it makes the host's lander and rover with the host's NetIds, and deploys its copy as the host did. A client
	/// that loads a save made before the host's deploy has the lander from that save, with the host's NetId, and deploys it
	/// then. A client's placing is a Command the host checks as the game's screen and place tool do; a Pioneer's dupe
	/// comes out of the lander with <see cref="DupeLanderSyncer"/>.
	/// </summary>
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[SyncPriority(140)]
	public class LanderDeploySyncer : NetworkBehaviour, ISim200ms
	{
		private const int Reliable = (int)PacketSendMode.Reliable;
		[MyCmpGet] private RocketModuleCluster module;
		private bool clientMayDeploy, askedHost;
		// host: the dupe the game put in a Pioneer lander; it is a stored dupe, without a NetId, when the lander leaves
		private int deployingDupe;

		// what the host's module holds: its lander's and rover's NetIds (0 = none) and the lander's material
		[SyncVar(SendMode = Reliable)]
		private int _lander;
		[SyncVar(SendMode = Reliable)]
		private int _rover;
		[SyncVar(SendMode = Reliable)]
		private int _element;
		// the host's lander that left the module, the dupe in it, and its cell (-1 = none since the module was loaded)
		[SyncVar(SendMode = Reliable)]
		private int _deployLander;
		[SyncVar(SendMode = Reliable)]
		private int _deployDupe;
		[SyncVar(SendMode = Reliable)]
		private int _deployCell = -1;
		// the host's state is here (the fields above are the host's, not their defaults); a batch sets it last
		[SyncVar(SendMode = Reliable)]
		private bool _hostState;

		/// <summary>The host's lander is leaving its module (FinalDeploy): what it moves goes with it, not as stores.</summary>
		public static bool HostDeploying { get; private set; }

		/// <summary>A client's lander leaves its module only when the host's did.</summary>
		public bool ClientMayDeploy => clientMayDeploy;

		/// <summary>
		/// This rover is here, still in its module or lander (a client that came in from a save made before the host's
		/// lander let it out): it comes out of the lander here too, so the entity reconciliation makes no second one.
		/// </summary>
		public static bool HoldsRover(int netId)
			=> NetworkIdentityRegistry.TryGetGameObject(netId, out var rover) && rover != null
				&& rover.PrefabID() == ScoutRoverConfig.ID && rover.HasTag(GameTags.Stored);

		public override void OnSpawn()
		{
			// the identity first, so OxySync registers this behaviour under the module's NetId (not 0, shared with others)
			gameObject.AddOrGet<NetworkIdentity>().RegisterIdentity();
			base.OnSpawn();
		}

		private JettisonableCargoModule.StatesInstance Cargo => gameObject.GetSMI<JettisonableCargoModule.StatesInstance>();

		private Clustercraft Craft => module.CraftInterface.GetComponent<Clustercraft>();

		public void Sim200ms(float dt)
		{
			if (!inSession)
				return;
			var cargo = Cargo;
			if (cargo == null)
				return;
			if (isServer)
			{
				HostState(cargo);
				return;
			}
			if (GameClient.State != ClientState.InGame)
				return;
			// SyncVars go out when they change: a module that appears here later (a join, a hard sync) asks for them once
			if (!askedHost)
			{
				askedHost = true;
				CallCommand(nameof(CmdResend));
			}
			if (!_hostState)
				return;
			if (_deployCell >= 0)
				FollowDeploy(cargo);
			else if (_lander != 0)
				FollowCargo(cargo);
		}

		[Command]
		private void CmdResend() => MarkAllDirty();

		/// <summary>The host's module: read each tick (a lander made into it is stored in the frame it is made, before it spawns and registers its NetId).</summary>
		private void HostState(JettisonableCargoModule.StatesInstance cargo)
		{
			_hostState = true;
			var lander = cargo.landerContainer.FindFirst(cargo.def.landerPrefabID);
			if (lander == null)
			{
				_lander = 0;
				_rover = 0;
				return;
			}
			_lander = lander.GetNetIdentity().NetId;
			_element = (int)lander.GetComponent<PrimaryElement>().ElementID;
			var rover = cargo.landerContainer.FindFirst(ScoutRoverConfig.ID);
			_rover = 0;
			if (rover != null)
				_rover = rover.GetNetIdentity().NetId;
			// a lander again: no deploy to follow
			_deployCell = -1;
		}

		/// <summary>
		/// A client's player placed the lander (JettisonableCargoModule.StatesInstance.OnLanderPlaced): the host deploys it.
		/// Here only the screen part of OnLanderPlaced runs, back to the rocket on the cluster map.
		/// </summary>
		public void ClientPlaced(JettisonableCargoModule.StatesInstance cargo, int cell)
		{
			int dupeNetId = 0;
			if (cargo.ChooseDuplicant && cargo.ChosenDuplicant != null)
				dupeNetId = cargo.ChosenDuplicant.GetNetId();
			RocketLog.Info($"client: asks to deploy the lander of module #{NetId} at cell {cell}, dupe #{dupeNetId}");
			CallCommand(nameof(CmdDeploy), cell, dupeNetId);
			ManagementMenu.Instance.ToggleClusterMap();
			ClusterMapScreen.Instance.SelectEntity(Craft.GetComponent<ClusterGridEntity>(), frameDelay: true);
		}

		/// <summary>
		/// The host's lander takes its dupe (MinionStorage.SerializeMinion, in the callback of the move chore that
		/// OpenMoveChoreForChosenDuplicant opens): the one the game serializes, for the clients when the lander leaves.
		/// </summary>
		public void HostLoadsDupe(MinionIdentity dupe) => deployingDupe = dupe.GetNetId();

		[Command]
		private void CmdDeploy(int cell, int dupeNetId)
		{
			var cargo = Cargo;
			GameObject lander = null;
			if (cargo != null && Grid.IsValidCell(cell))
				lander = cargo.landerContainer.FindFirst(cargo.def.landerPrefabID);
			if (lander == null)
			{
				RocketLog.Info($"host: module #{NetId} has no lander or cell {cell} is not valid, as a client asked");
				return;
			}
			// the host player's own choice stays when the request is turned down
			var hostChoice = cargo.ChosenDuplicant;
			if (cargo.ChooseDuplicant)
			{
				if (!TryGetCrewDupe(dupeNetId, out var dupe))
				{
					RocketLog.Info($"host: dupe #{dupeNetId} may not take the lander of module #{NetId}, as a client asked");
					return;
				}
				cargo.ChosenDuplicant = dupe;
			}
			if (!cargo.CanEmptyCargo())
			{
				cargo.ChosenDuplicant = hostChoice;
				RocketLog.Info($"host: module #{NetId} may not deploy its lander now, as a client asked");
				return;
			}
			// what ChooseLanderLocation sets before the place tool checks a cell
			var placeable = lander.GetComponent<Placeable>();
			placeable.restrictWorldId = Craft.GetStableOrbitAsteroid().GetComponent<WorldContainer>().id;
			if (!placeable.IsValidPlaceLocation(cell, out string reason))
			{
				cargo.ChosenDuplicant = hostChoice;
				RocketLog.Info($"host: module #{NetId} may not put its lander at cell {cell} ({reason}), as a client asked");
				return;
			}
			RocketLog.Info($"host: module #{NetId} deploys its lander at cell {cell}, dupe #{dupeNetId}, as a client asked");
			// OnLanderPlaced without its screen part: the placing player's view is on the client
			cargo.landerPlaced = true;
			cargo.landerPlacementCell = cell;
			if (lander.TryGetComponent<MinionStorage>(out _))
				cargo.OpenMoveChoreForChosenDuplicant();
			cargo.sm.emptyCargo.Trigger(cargo);
		}

		/// <summary>The dupes the side screen offers: in the rocket, not chosen for another of its modules (CanEmptyCargo checks it is alive).</summary>
		private bool TryGetCrewDupe(int dupeNetId, out MinionIdentity dupe)
		{
			var craft = Craft;
			if (!NetworkIdentityRegistry.TryGetComponent(dupeNetId, out dupe)
				|| !craft.TryGetComponent<WorldContainer>(out var interior) || dupe.GetMyWorldId() != interior.id)
				return false;
			foreach (var moduleRef in craft.ModuleInterface.ClusterModules)
			{
				var other = moduleRef.Get();
				if (other == null || other.gameObject == gameObject)
					continue;
				var otherCargo = other.GetSMI<IEmptyableCargo>();
				if (otherCargo != null && otherCargo.ChosenDuplicant == dupe)
					return false;
			}
			return true;
		}

		/// <summary>The host's lander is leaving its module (JettisonableCargoModule.StatesInstance.FinalDeploy).</summary>
		public static void HostDeployStarts() => HostDeploying = MultiplayerSession.IsHostInSession;

		public static void HostDeployEnds() => HostDeploying = false;

		/// <summary>The host's lander left its module: which one, where and with which dupe, for the clients.</summary>
		public void HostDeployed(JettisonableCargoModule.StatesInstance cargo, GameObject lander)
		{
			if (lander == null)
				return;
			int dupeNetId = 0;
			if (lander.TryGetComponent<MinionStorage>(out _))
				dupeNetId = deployingDupe;
			_deployLander = lander.GetNetIdentity().NetId;
			_deployDupe = dupeNetId;
			_deployCell = cargo.landerPlacementCell;
			_lander = 0;
			_rover = 0;
			RocketLog.Info($"host: module #{NetId} deployed lander #{_deployLander} at cell {_deployCell}, dupe #{dupeNetId}");
		}

		/// <summary>
		/// The host's lander left the module: this client's copy (made here, or from the save of a client that came in
		/// before the deploy) leaves as the host's did (FinalDeploy), with, for a Pioneer, this client's copy of the dupe.
		/// </summary>
		private void FollowDeploy(JettisonableCargoModule.StatesInstance cargo)
		{
			var storage = cargo.landerContainer;
			GameObject lander = null;
			foreach (var item in storage.items)
				if (item != null && item.PrefabID() == cargo.def.landerPrefabID
					&& item.TryGetExistingNetIdentity(out var identity) && identity.NetId == _deployLander)
					lander = item;
			if (lander == null)
				return;
			// FinalDeploy puts all the module holds into the lander, which drops it where it lands: here only what the host's
			// held. A deleted object stays in the storage until the frame ends, and FinalDeploy takes the first lander it
			// finds: the deploy waits a tick.
			bool removed = false;
			for (int i = storage.items.Count - 1; i >= 0; i--)
			{
				var item = storage.items[i];
				if (item != null && item != lander && item.PrefabID() != ScoutRoverConfig.ID)
				{
					item.DeleteObject();
					removed = true;
				}
			}
			if (removed)
				return;
			if (lander.TryGetComponent<MinionStorage>(out var crew) && crew.GetStoredMinionInfo().Count == 0)
			{
				if (NetworkIdentityRegistry.TryGetComponent<MinionIdentity>(_deployDupe, out var dupe))
					crew.SerializeMinion(dupe.gameObject);
				else
					RocketLog.Warn($"client: module #{NetId} has no dupe #{_deployDupe} here for the host's lander #{_deployLander}");
			}
			cargo.landerPlacementCell = _deployCell;
			clientMayDeploy = true;
			try
			{
				cargo.FinalDeploy();
			}
			finally
			{
				clientMayDeploy = false;
			}
			// where the host's module goes after FinalDeploy (not_grounded.emptying)
			cargo.GoTo(cargo.sm.not_grounded.empty);
			RocketLog.Info($"client: module #{NetId} deployed lander #{_deployLander} at cell {_deployCell}, as on the host");
		}

		/// <summary>
		/// The host's module holds a lander (and a rover): this client's holds the same objects, with the host's NetIds.
		/// A copy with another NetId goes first; the new one comes a tick later, so two objects never share a NetId.
		/// </summary>
		private void FollowCargo(JettisonableCargoModule.StatesInstance cargo)
		{
			var storage = cargo.landerContainer;
			bool hasLander = false, hasRover = _rover == 0, removed = false;
			for (int i = storage.items.Count - 1; i >= 0; i--)
			{
				var item = storage.items[i];
				if (item == null)
					continue;
				var prefab = item.PrefabID();
				if (prefab != cargo.def.landerPrefabID && prefab != ScoutRoverConfig.ID)
					continue;
				bool hasId = item.TryGetExistingNetIdentity(out var identity);
				if (prefab == cargo.def.landerPrefabID && hasId && identity.NetId == _lander)
				{
					hasLander = true;
					continue;
				}
				if (prefab == ScoutRoverConfig.ID && _rover != 0 && hasId && identity.NetId == _rover)
				{
					hasRover = true;
					continue;
				}
				item.DeleteObject();
				removed = true;
			}
			if (removed)
				return;
			if (!hasLander)
				Make(storage, cargo.def.landerPrefabID, _lander, (SimHashes)_element);
			if (!hasRover)
				Make(storage, ScoutRoverConfig.ID, _rover, SimHashes.Void);
		}

		/// <summary>
		/// The host's object made here with its NetId (set before it spawns: its behaviours register under it). A rover
		/// the host made is sent as a spawn (it is not stored yet then): this client's has the NetId already.
		/// </summary>
		private void Make(Storage storage, Tag prefab, int netId, SimHashes element)
		{
			if (NetworkIdentityRegistry.TryGetGameObject(netId, out var existing) && existing != null)
			{
				if (existing.PrefabID() != prefab || existing.HasTag(GameTags.Stored))
				{
					RocketLog.Warn($"client: module #{NetId} finds #{netId} as {existing.PrefabID().Name} here, not a free {prefab.Name}");
					return;
				}
				storage.Store(existing, true);
				RocketLog.Info($"client: module #{NetId} holds the host's {prefab.Name} #{netId} (already here)");
				return;
			}
			var go = Util.KInstantiate(Assets.GetPrefab(prefab), transform.GetPosition());
			var identity = go.AddOrGet<NetworkIdentity>();
			// as SpawnPrefabPacket: the host's NetId before SetActive, so whatever registers there takes it, then into the registry now
			identity.NetId = netId;
			if (element != SimHashes.Void)
				go.GetComponent<PrimaryElement>().SetElement(element, addTags: false);
			// a rover counts as a critter: a client-made one is rejected in its OnSpawn
			if (go.TryGetComponent<CreatureMultiplayerInitializer>(out var initializer))
				initializer.MarkHostSpawned();
			go.SetActive(true);
			identity.OverrideNetId(netId);
			storage.Store(go, true);
			RocketLog.Info($"client: module #{NetId} holds the host's {prefab.Name} #{netId}");
		}
	}
}
