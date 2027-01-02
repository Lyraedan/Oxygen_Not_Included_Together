using KSerialization;
using Shared.Intervals;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// How full the power banks in a charger or discharger are, for the bar on the building.
	// The banks themselves come with BuildingContentsSyncer, but as new and full copies.
	[SkipSaveFileSerialization]
	public class PowerBankBuildingSyncer : NetworkBehaviour, IIntervalTickable
	{
		private const float CheckInterval = 1f;
		private const float Unknown = -1f;

		[MyCmpGet]
		private ElectrobankDischarger _discharger;

		private ElectrobankCharger.Instance _charger;

		// 1 kJ of 120
		[SyncVar(Epsilon = 1000f, SendMode = (int)PacketSendMode.Reliable)]
		private float _joules = Unknown;

		public override void OnSpawn()
		{
			base.OnSpawn();
			_charger = gameObject.GetSMI<ElectrobankCharger.Instance>();
		}

		[Every(CheckInterval)]
		private void CheckOnInterval()
		{
			if (!inSession)
				return;

			using var _ = Profiler.Scope();
			if (isServer)
				_joules = _discharger != null ? _discharger.ElectrobankJoulesStored : _charger?.sm.internalChargeAmount.Get(_charger) ?? Unknown;
			else if (_joules >= 0f)
				Apply();
		}

		private void Apply()
		{
			if (_discharger != null)
			{
				float left = _joules;
				foreach (var bank in _discharger.storedCells)
				{
					if (bank == null)
						continue;
					bank.charge = Mathf.Min(left, Electrobank.capacity);
					left -= bank.charge;
				}
				_discharger.UpdateMeter();
			}
			else if (_charger != null && _charger.sm.hasElectrobank.Get(_charger))
			{
				_charger.sm.internalChargeAmount.Set(Mathf.Min(_joules, Electrobank.capacity - 1f), _charger);
				_charger.UpdateMeter();
			}
		}
	}
}
