using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// The selected bit of a ribbon reader or writer.
	[SkipSaveFileSerialization]
	public class RibbonSyncer : NetworkBehaviour
	{
		private ILogicRibbonBitSelector _ribbon;

		[SyncVar(Hook = nameof(OnBitChanged), SendMode = (int)PacketSendMode.Reliable)]
		private int _bit;

		private bool _applying;

		public override void OnSpawn()
		{
			base.OnSpawn();
			SyncInterval = 0.1f;
			_ribbon = GetComponent<ILogicRibbonBitSelector>();
			Publish();
		}

		internal void Publish() => _bit = _ribbon.GetBitSelection();

		// False when the caller should let the game do it.
		internal bool TryRequest(int bit)
		{
			if (_applying || !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
				return false;
			CallCommand(nameof(CmdSetBit), bit);
			return true;
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdSetBit(int bit)
		{
			using var _ = Profiler.Scope();
			if (isServer && bit >= 0 && bit < _ribbon.GetBitDepth())
				_ribbon.SetBitSelection(bit);
		}

		private void OnBitChanged(int oldValue, int newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || _ribbon == null)
				return;
			_applying = true;
			try
			{
				_ribbon.SetBitSelection(newValue);
			}
			finally
			{
				_applying = false;
			}
			var details = DetailsScreen.Instance;
			if (details != null && details.target == gameObject && details.gameObject.activeInHierarchy)
				details.Refresh(gameObject);
		}
	}
}
