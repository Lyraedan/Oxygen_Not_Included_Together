using KSerialization;
using ONI_Together.Networking.Components;
using Shared.Intervals;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// The caught critter of a trap, and whether the trap is armed.
	// Clients hide a critter when the host stores it, so it is put into the trap here and shown again.
	[SkipSaveFileSerialization]
	public class TrapSyncer : NetworkBehaviour, IIntervalTickable
	{
		private const float CheckInterval = 0.25f;
		// Not longer: a dupe that carries the critter away hides it too.
		private const float ShowTime = 2f;

		[MyCmpGet]
		private TrapTrigger _trigger;
		[MyCmpGet]
		private Storage _storage;
		// The single use traps
		[MyCmpGet]
		private Trap _trap;

		private ReusableTrap.Instance _smi;
		private ReusableTrap.Instance Smi => _smi ??= gameObject.GetSMI<ReusableTrap.Instance>();

		[SyncVar(Hook = nameof(OnCritterChanged), SendMode = (int)PacketSendMode.Reliable)]
		private int _critterNetId;

		[SyncVar(Hook = nameof(OnArmedChanged), SendMode = (int)PacketSendMode.Reliable)]
		private bool _armed;

		private float _caughtAt = float.NegativeInfinity;

		private GameObject Critter => _storage.items.Count > 0 ? _storage.items[0] : null;

		public override void OnSpawn()
		{
			base.OnSpawn();
			SyncInterval = 0.1f;
			// Hooks only run on a change, so start from what the save says.
			ReadState();
		}

		private void Update()
		{
			if (isServer && inSession && _storage != null)
				ReadState();
		}

		[Every(CheckInterval)]
		private void ApplyOnInterval()
		{
			if (isServer || !inSession || _storage == null)
				return;
			// The packet that hides the critter may arrive after the state. Out of view the state may be old.
			if (InterestGroupManager.IsPlayerInGroup(MultiplayerSession.LocalUserID, InterestGroup))
				ApplyState();
		}

		private void ReadState()
		{
			_critterNetId = GetNetId(Critter);
			_armed = Smi != null && Smi.sm.IsArmed.Get(Smi);
		}

		private static int GetNetId(GameObject go)
		{
			return go != null && go.TryGetComponent<NetworkIdentity>(out var identity) ? identity.NetId : 0;
		}

		private void OnCritterChanged(int oldValue, int newValue) => ApplyState();

		private void OnArmedChanged(bool oldValue, bool newValue) => ApplyState();

		private void ApplyState()
		{
			using var _ = Profiler.Scope();
			if (isServer || _storage == null || !isSpawned)
				return;

			if (GetNetId(Critter) != _critterNetId)
			{
				// Lets it out, the trap notices that by itself.
				if (Critter != null)
					_storage.DropAll();
				if (_critterNetId != 0)
					Catch();
			}
			else if (Critter != null && !Critter.activeSelf && Time.unscaledTime - _caughtAt < ShowTime)
			{
				Show(Critter);
			}

			if (Smi != null && Critter == null && Smi.sm.IsArmed.Get(Smi) != _armed)
			{
				Smi.sm.IsArmed.Set(_armed, Smi);
				// The game has no way back from armed except through a catch or a disabled trap.
				if (!_armed && Smi.IsInsideState(Smi.sm.operational.armed))
					Smi.GoTo(Smi.sm.operational.unarmed);
			}
		}

		private void Catch()
		{
			if (!NetworkIdentityRegistry.TryGet(_critterNetId, out var identity) || identity == null)
				return;

			var critter = identity.gameObject;
			Show(critter);
			_storage.Store(critter, hide_popups: true);
			_trigger.SetStoredPosition(critter);
			_caughtAt = Time.unscaledTime;
			if (Smi != null)
				Smi.GoTo(Smi.sm.operational.capture);
			else if (_trap != null)
				Trigger((int)GameHashes.TrapTriggered, critter);
		}

		private static void Show(GameObject critter)
		{
			critter.SetActive(true);
			if (critter.TryGetComponent<Baggable>(out var baggable))
				baggable.SetVisible(true);
		}
	}
}
