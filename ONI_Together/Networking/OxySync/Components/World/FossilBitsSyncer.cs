using KSerialization;
using Shared.Intervals;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// The excavate button of loose fossils.
	[SkipSaveFileSerialization]
	public class FossilBitsSyncer : NetworkBehaviour, IIntervalTickable
	{
		private const float CheckInterval = 1f;
		private const int Unknown = 0;
		private const int Unmarked = 1;
		private const int Marked = 2;

		[MyCmpGet]
		private FossilBits _fossil;

		[SyncVar(Hook = nameof(OnMarkChanged), SendMode = (int)PacketSendMode.Reliable)]
		private int _mark = Unknown;

		[Every(CheckInterval)]
		private void CheckOnInterval()
		{
			if (isServer && inSession && _fossil != null)
				_mark = _fossil.MarkedForDig ? Marked : Unmarked;
		}

		internal void Request() => CallCommand(nameof(CmdSetMark), !_fossil.MarkedForDig);

		// "On" or "off" instead of "toggle", or two players would cancel each other.
		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdSetMark(bool marked)
		{
			using var _ = Profiler.Scope();
			if (isServer && _fossil != null && _fossil.MarkedForDig != marked)
				_fossil.OnSidescreenButtonPressed();
		}

		private void OnMarkChanged(int oldValue, int newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || newValue == Unknown || _fossil == null)
				return;
			bool marked = newValue == Marked;
			_fossil.MarkedForDig = marked;
			_fossil.SetShouldShowSkillPerkStatusItem(marked);
			_fossil.SetEntombStatusItemVisibility(marked);
		}

		internal void Finish() => CallClientRpc(nameof(RpcExcavated));

		// The items come from the host.
		[ClientRpc(InterestGroup = -1, SendMode = (int)PacketSendMode.Reliable)]
		private void RpcExcavated()
		{
			if (!isServer)
				Util.KDestroyGameObject(gameObject);
		}
	}
}
