using KSerialization;
using Shared.Intervals;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// How far an underwater vent is blocked. Everything it shows depends on this one number.
	[SkipSaveFileSerialization]
	public class UnderwaterVentSyncer : NetworkBehaviour, IIntervalTickable
	{
		private const float CheckInterval = 2f;
		private const float Unknown = -1f;
		private const float Tolerance = 0.02f;

		[SyncVar(Hook = nameof(OnBuildUpChanged), Epsilon = 0.01f, SendMode = (int)PacketSendMode.Reliable)]
		private float _buildUp = Unknown;

		private UnderwaterVent.Instance _vent;

		private bool TryGetVent()
		{
			_vent ??= gameObject.GetSMI<UnderwaterVent.Instance>();
			return _vent != null;
		}

		[Every(CheckInterval)]
		private void CheckOnInterval()
		{
			if (isServer && inSession && TryGetVent())
				_buildUp = _vent.BuildUpProgress;
		}

		private void OnBuildUpChanged(float oldValue, float newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || newValue < 0f || !TryGetVent())
				return;
			// 0 and 1 change what it does, so they have to be exact.
			if (newValue > 0f && newValue < 1f && System.Math.Abs(_vent.BuildUpProgress - newValue) < Tolerance)
				return;
			_vent.sm.BuildUp.Set(newValue, _vent);
			_vent.RefreshBuildUpMeter();
		}
	}
}
