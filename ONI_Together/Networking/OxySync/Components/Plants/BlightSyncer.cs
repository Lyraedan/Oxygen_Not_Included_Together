using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	[SkipSaveFileSerialization]
	public class BlightSyncer : NetworkBehaviour
	{
		[MyCmpGet]
		private BlightVulnerable _plant;

		[SyncVar(Hook = nameof(OnBlightChanged), SendMode = (int)PacketSendMode.Reliable)]
		private bool _blighted;

		private bool _applying;

		public override void OnSpawn()
		{
			base.OnSpawn();
			Publish();
		}

		internal void Publish() => _blighted = _plant.smi.sm.isBlighted.Get(_plant.smi);

		// Only the host decides which plant gets sick.
		internal bool MayBlight() => _applying || !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient;

		private void OnBlightChanged(bool oldValue, bool newValue)
		{
			using var _ = Profiler.Scope();
			// A plant never recovers, it only gets removed.
			if (isServer || !newValue)
				return;
			_applying = true;
			try
			{
				_plant.MakeBlighted();
			}
			finally
			{
				_applying = false;
			}
		}
	}
}
