using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// Clients only show a geothermal vent. What comes out of it is world state from the host.
	[SkipSaveFileSerialization]
	public class GeothermalVentSyncer : NetworkBehaviour
	{
		private const float CheckInterval = 0.5f;

		[MyCmpGet]
		private GeothermalVent _vent;

		[MyCmpGet]
		private ConnectionManager _connection;

		[SyncVar(Hook = nameof(OnMassChanged), Epsilon = 1f, SendMode = (int)PacketSendMode.Reliable)]
		private float _mass;

		[SyncVar(Hook = nameof(OnRecentMassChanged), SendMode = (int)PacketSendMode.Reliable)]
		private float _recentMass = 1f;

		[SyncVar(Hook = nameof(OnFlagChanged), SendMode = (int)PacketSendMode.Reliable)]
		private bool _overpressure;

		[SyncVar(Hook = nameof(OnFlagChanged), SendMode = (int)PacketSendMode.Reliable)]
		private bool _connected;

		[SyncVar(Hook = nameof(OnFlagChanged), SendMode = (int)PacketSendMode.Reliable)]
		private bool _toggleQueued;

		[SyncVar(Hook = nameof(OnFlagChanged), SendMode = (int)PacketSendMode.Reliable)]
		private bool _questComplete;

		private float _timer;

		// A queued toggle is a change that is applied here, not a click.
		internal bool IsApplying { get; private set; }

		public override void OnSpawn()
		{
			base.OnSpawn();
			ReadVent();
		}

		private void Update()
		{
			if (!isServer || !inSession)
				return;
			_timer += Time.unscaledDeltaTime;
			if (_timer < CheckInterval)
				return;
			_timer = 0f;
			ReadVent();
		}

		private void ReadVent()
		{
			// The last bit has to arrive as zero, the client's vent stops at that.
			_mass = _vent.HasMaterial() ? Mathf.Max(_vent.MaterialAvailable(), 2f) : 0f;
			_recentMass = _vent.recentMass;
			_overpressure = _vent.overpressure;
			_connected = _connection.IsConnected;
			_toggleQueued = _connection.WaitingForToggle;
			_questComplete = !_vent.IsQuestEntombed();
		}

		internal void RequestToggle() => CallCommand(nameof(CmdToggle), _toggleQueued);

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdToggle(bool wasQueued)
		{
			if (isServer && _connection != null && _connection.WaitingForToggle == wasQueued)
				_connection.OnMenuToggle();
		}

		private void OnMassChanged(float oldValue, float newValue)
		{
			if (isServer || _vent == null)
				return;
			_vent.availableMaterial.Clear();
			// A vent that was running in the save would go on here forever.
			_vent.emitterInfo.element = default;
			_vent.emitterInfo.dirty = true;
			if (newValue > 0f)
				_vent.availableMaterial.Add(new GeothermalVent.ElementInfo { elementHash = SimHashes.Steam, elementIdx = ElementLoader.FindElementByHash(SimHashes.Steam).idx, mass = newValue, diseaseIdx = byte.MaxValue });
		}

		private void OnRecentMassChanged(float oldValue, float newValue)
		{
			if (!isServer && _vent != null)
				_vent.recentMass = newValue;
		}

		private void OnFlagChanged(bool oldValue, bool newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || _vent == null || _connection == null)
				return;
			_vent.overpressure = _overpressure;
			if (_questComplete && _vent.IsQuestEntombed())
				_vent.SetQuestComplete();
			if (_connection.IsConnected != _connected)
				_connection.IsConnected = _connected;
			if (_connection.WaitingForToggle != _toggleQueued)
			{
				IsApplying = true;
				try
				{
					_connection.OnMenuToggle();
				}
				finally
				{
					IsApplying = false;
				}
			}
			Game.Instance.userMenu.Refresh(gameObject);
		}
	}
}
