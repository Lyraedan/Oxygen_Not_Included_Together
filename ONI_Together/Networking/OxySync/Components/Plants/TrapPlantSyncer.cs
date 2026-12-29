using KSerialization;
using Shared.Intervals;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// Whether a critter trap plant has eaten. Growth and animations already come with the other plants.
	[SkipSaveFileSerialization]
	public class TrapPlantSyncer : NetworkBehaviour, IIntervalTickable
	{
		private const float CheckInterval = 1f;
		private const int Unknown = 0;
		private const int Hungry = 1;
		private const int Full = 2;

		[MyCmpGet]
		private CritterTrapPlant _plant;

		[SyncVar(Hook = nameof(OnStateChanged), SendMode = (int)PacketSendMode.Reliable)]
		private int _state = Unknown;

		// Only a name in the info panel.
		[SyncVar(SendMode = (int)PacketSendMode.Reliable)]
		private string _victim = "";

		[Every(CheckInterval)]
		private void CheckOnInterval()
		{
			if (!inSession || _plant == null || _plant.smi == null)
				return;

			using var _ = Profiler.Scope();
			var smi = _plant.smi;
			if (isServer)
			{
				_victim = smi.lastConsumedEntityPrefabID ?? "";
				_state = smi.sm.hasEatenCreature.Get(smi) ? Full : Hungry;
				return;
			}
			if (_victim.Length > 0)
				smi.lastConsumedEntityPrefabID = _victim;
			Apply();
		}

		private void OnStateChanged(int oldValue, int newValue)
		{
			if (!isServer && _plant != null && _plant.smi != null)
				Apply();
		}

		private void Apply()
		{
			if (_state == Unknown)
				return;
			var smi = _plant.smi;
			var sm = smi.sm;
			bool full = _state == Full;
			if (sm.hasEatenCreature.Get(smi) != full)
				sm.hasEatenCreature.Set(full, smi);
			// The game only leaves these states by itself after a harvest, and that happens on the host.
			if (!full && (smi.IsInsideState(sm.trap.digesting) || smi.IsInsideState(sm.fruiting)))
				smi.GoTo(sm.trap.open);
		}
	}
}
