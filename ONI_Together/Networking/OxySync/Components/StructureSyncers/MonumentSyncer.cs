using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// The look of a monument part and whether it is flipped.
	[SkipSaveFileSerialization]
	public class MonumentSyncer : NetworkBehaviour
	{
		[MyCmpGet]
		private MonumentPart _part;
		[MyCmpGet]
		private Rotatable _rotatable;

		[SyncVar(Hook = nameof(OnLookChanged), SendMode = (int)PacketSendMode.Reliable)]
		private string _look = "";

		[SyncVar(Hook = nameof(OnOrientationChanged), SendMode = (int)PacketSendMode.Reliable)]
		private int _orientation;

		private bool _applying;

		public override void OnSpawn()
		{
			base.OnSpawn();
			SyncInterval = 0.1f;
			// Hooks only run on a change, so start from what the save says.
			ReadState();
		}

		private void Update()
		{
			if (isServer && inSession)
				ReadState();
		}

		private void ReadState()
		{
			_look = _part.chosenState ?? "";
			_orientation = (int)_rotatable.Orientation;
		}

		// Both return false when the caller should let the game do it.
		internal bool TryRequestLook(string look)
		{
			if (_applying || !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
				return false;
			CallCommand(nameof(CmdSetLook), look);
			return true;
		}

		internal bool TryRequestFlip()
		{
			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
				return false;
			CallCommand(nameof(CmdFlip));
			return true;
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdSetLook(string look)
		{
			using var _ = Profiler.Scope();
			// SetState would happily put a head where the feet belong. Absolute clown of a method.
			if (isServer && Db.GetMonumentParts().TryGet(look)?.part == _part.part)
				_part.SetState(look);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdFlip()
		{
			if (isServer)
				_rotatable.Rotate();
		}

		private void OnLookChanged(string oldValue, string newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || string.IsNullOrEmpty(newValue) || _part.chosenState == newValue)
				return;
			_applying = true;
			try
			{
				_part.SetState(newValue);
			}
			finally
			{
				_applying = false;
			}
		}

		private void OnOrientationChanged(int oldValue, int newValue)
		{
			if (!isServer)
				_rotatable.SetOrientation((Orientation)newValue);
		}
	}
}
