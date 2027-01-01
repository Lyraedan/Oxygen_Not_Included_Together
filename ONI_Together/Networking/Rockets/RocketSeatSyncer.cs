using KSerialization;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.States;
using Shared.OxySync;
using Shared.OxySync.Attributes;

namespace ONI_Together.Networking.Rockets
{
	/// <summary>
	/// The seat of a base-game rocket module with a MinionStorage: the command module's pilot, the tourist module's
	/// tourist (CommandModuleConfig, TouristModuleConfig; base game only). A seat holds one dupe. Boarding is a host chore
	/// and leaving makes a new dupe, so a client follows the host's seat: it stores the same dupe when the host's is
	/// taken in, and lets it out under the host's NetId (MinionStorage.CopyMinion, see EscapePodPatches) once its own
	/// rocket is down. The host's seat is in SyncVars, so a client that joins or hard-syncs in between catches up.
	/// </summary>
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[SyncPriority(150)]
	public class RocketSeatSyncer : NetworkBehaviour, IRender200ms
	{
		private const int Reliable = (int)PacketSendMode.Reliable;

		/// <summary>The seat whose dupe is coming out right now (CommandModule / TouristModule.ReleaseAstronaut), or null.</summary>
		public static RocketSeatSyncer Releasing { get; private set; }

		// the host's seat holds a dupe; the NetId of the dupe it took in last and of the one it let out last; the flag of
		// that release (CommandModule: fill the bladder; TouristModule: the tourist's buff)
		[SyncVar(Hook = nameof(OnHostSeatFlag), SendMode = Reliable)]
		private bool _occupied;

		[SyncVar(Hook = nameof(OnHostSeatFlag), SendMode = Reliable)]
		private bool _releaseFlag;

		[SyncVar(Hook = nameof(OnHostSeatDupe), SendMode = Reliable)]
		private int _boarded;

		[SyncVar(Hook = nameof(OnHostSeatDupe), SendMode = Reliable)]
		private int _released;

#pragma warning disable CS0649 // [MyCmpReq] / [MyCmpGet] fields are set by KMonoBehaviour
		[MyCmpReq]
		private NetworkIdentity identity;

		[MyCmpReq]
		private MinionStorage storage;

		[MyCmpGet]
		private CommandModule commandModule;

		[MyCmpGet]
		private TouristModule touristModule;
#pragma warning restore CS0649

		private bool askedHost, hostSeatChanged, followingHost;
		private int releaseNetId; // client: the host's NetId for the dupe coming out here now

		private bool Holds => storage.GetStoredMinionInfo().Count > 0;

		public override void OnSpawn()
		{
			// the identity first, so OxySync registers this behaviour under the module's NetId
			identity.RegisterIdentity();
			base.OnSpawn();
			SyncInterval = 0.25f;
		}

		public void Render200ms(float dt)
		{
			if (!inSession)
				return;
			if (isServer)
			{
				_occupied = Holds;
				return;
			}
			// SyncVars go out when they change: a seat that appears here later (a join, a hard sync) asks for them once
			if (!askedHost && GameClient.State == ClientState.InGame)
			{
				askedHost = true;
				CallCommand(nameof(CmdResend));
			}
			if (hostSeatChanged)
				hostSeatChanged = !Follow();
		}

		[Command]
		private void CmdResend() => MarkAllDirty();

		// ------------------------------------------------------------------ host

		/// <summary>The host's dupe went in (CommandModuleWorkable.OnWorkTick stored it).</summary>
		public void HostBoarded(int minionNetId)
		{
			_boarded = minionNetId;
			RocketLog.Info($"host: {RocketLog.Describe(gameObject)} takes in #{minionNetId}");
		}

		/// <summary>
		/// Prefix of CommandModule / TouristModule.ReleaseAstronaut. On a client a seat lets its dupe out only when it
		/// follows the host's; on the host the release is noted with the new dupe.
		/// </summary>
		public bool BeginRelease(bool flag)
		{
			if (!inSession)
				return true;
			if (isClient && !followingHost)
				return false;
			Releasing = this;
			if (isServer)
				_releaseFlag = flag;
			return true;
		}

		/// <summary>Finalizer of CommandModule / TouristModule.ReleaseAstronaut.</summary>
		public static void EndRelease() => Releasing = null;

		/// <summary>The host's seat lets its dupe out (MinionStorage.CopyMinion): the new dupe has its NetId.</summary>
		public void HostReleases(MinionIdentity minion)
		{
			_released = minion.GetNetId();
			RocketLog.Info($"host: {RocketLog.Describe(gameObject)} lets out #{_released}");
		}

		/// <summary>
		/// The host's module is deconstructed (before the building reconciliation removes it there): its dupe
		/// comes out now, as its OnCleanUp would let it out, and the clients let theirs out with the new dupe's NetId while
		/// they still have the module. Its SyncVars would not go out: the module is gone by then.
		/// </summary>
		public void HostDeconstructed()
		{
			if (!Holds)
				return;
			int last = _released;
			ReleaseAstronaut(false);
			if (_released != last)
				CallClientRpc(nameof(RpcReleased), _released);
		}

		[ClientRpc]
		private void RpcReleased(int minionNetId)
		{
			if (Holds)
				Release(minionNetId, false);
		}

		// ------------------------------------------------------------------ client

		private void OnHostSeatFlag(bool oldValue, bool newValue) => hostSeatChanged = true;

		private void OnHostSeatDupe(int oldNetId, int newNetId) => hostSeatChanged = true;

		/// <summary>Brings this seat to the host's. False: the release waits for this client's own rocket to come down.</summary>
		private bool Follow()
		{
			if (_occupied && !Holds)
			{
				if (_boarded == 0 || !NetworkIdentityRegistry.TryGetComponent<MinionIdentity>(_boarded, out var minion))
				{
					RocketLog.Warn($"client: {RocketLog.Describe(gameObject)} has no dupe #{_boarded} here to take in as on the host");
					return true;
				}
				// the host's dupe finished its chore going in; this one only showed it
				if (minion.TryGetComponent<WorkerBase>(out var worker) && worker.GetWorkable() != null)
					worker.StopWork();
				storage.SerializeMinion(minion.gameObject);
				RocketLog.Info($"client: {RocketLog.Describe(gameObject)} takes in #{_boarded} as on the host");
				return true;
			}
			if (!_occupied && Holds)
			{
				if (_released == 0)
				{
					RocketLog.Warn($"client: {RocketLog.Describe(gameObject)} holds a dupe the host's seat does not, and no NetId for it");
					return true;
				}
				// the host's rocket landed first: this one is still coming down (or the dupe would come out in the sky)
				if (gameObject.HasTag(GameTags.RocketNotOnGround))
					return false;
				Release(_released, _releaseFlag);
			}
			return true;
		}

		private void Release(int minionNetId, bool flag)
		{
			followingHost = true;
			releaseNetId = minionNetId;
			try
			{
				ReleaseAstronaut(flag);
			}
			finally
			{
				followingHost = false;
				releaseNetId = 0;
			}
		}

		private void ReleaseAstronaut(bool flag)
		{
			if (commandModule != null)
				commandModule.ReleaseAstronaut(flag);
			else
				touristModule.ReleaseAstronaut(null, flag);
		}

		/// <summary>A client's seat lets its dupe out (MinionStorage.CopyMinion): it takes the host's NetId before its state is copied in.</summary>
		public void ClientReleases(MinionIdentity minion)
		{
			if (releaseNetId == 0)
				return;
			minion.gameObject.AddOrGet<NetworkIdentity>().OverrideNetId(releaseNetId);
			RocketLog.Info($"client: {RocketLog.Describe(gameObject)} lets out #{releaseNetId} as on the host");
			releaseNetId = 0; // one dupe per seat: the host's NetId goes to one dupe only
		}
	}
}
