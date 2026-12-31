using System;
using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// The direction radbolt generators and reflectors shoot in.
	// One stupid little arrow, and it took us this long. Embarrassing as hell.
	[SkipSaveFileSerialization]
	[SyncPriority(180)]
	public class RadboltDirectionSyncer : NetworkBehaviour
	{
		private IHighEnergyParticleDirection _building;

		[SyncVar(Hook = nameof(OnDirectionChanged), SendMode = (int)PacketSendMode.Reliable)]
		private int _direction;

		// What the host has, or was asked to use
		private int _known;

		public override void OnSpawn()
		{
			base.OnSpawn();
			SyncInterval = 0.1f;
			_building = GetComponent<IHighEnergyParticleDirection>();
			_known = _direction = (int)_building.Direction;
		}

		private void Update()
		{
			if (_building == null || (int)_building.Direction == _known)
				return;
			_known = (int)_building.Direction;
			if (isServer || !inSession)
				_direction = _known;
			else
				CallCommand(nameof(CmdSetDirection), _known);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdSetDirection(int direction)
		{
			if (!isServer || !Enum.IsDefined(typeof(EightDirection), direction))
				return;
			Apply(direction);
			_direction = direction;
		}

		private void OnDirectionChanged(int oldValue, int newValue)
		{
			if (!isServer && _building != null)
				Apply(newValue);
		}

		private void Apply(int direction)
		{
			using var _ = Profiler.Scope();
			_known = direction;
			if ((int)_building.Direction == direction)
				return;
			_building.Direction = (EightDirection)direction;
			// The side screen does this too, for the arrows in the radiation overlay.
			Game.Instance.ForceOverlayUpdate(clearLastMode: true);
			var details = DetailsScreen.Instance;
			if (details != null && details.target == gameObject && details.gameObject.activeInHierarchy)
				details.Refresh(gameObject);
		}
	}
}
