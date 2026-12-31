using KSerialization;
using ONI_Together.Misc;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// "Analyze" on geysers. Sent to everyone, because the Geotuner lists analyzed geysers that are out of view.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[SyncPriority(0)]
	public class StudyableSyncer : NetworkBehaviour
	{
		[MyCmpGet]
		private Studyable _studyable;

		[SyncVar(Hook = nameof(OnStateChanged), SendMode = (int)PacketSendMode.Reliable)]
		private bool _marked;

		[SyncVar(Hook = nameof(OnStateChanged), SendMode = (int)PacketSendMode.Reliable)]
		private bool _studied;

		public override void OnSpawn()
		{
			using var _ = Profiler.Scope();
			base.OnSpawn();
			SyncInterval = 0.1f;
			// Hooks only run on a change, so start from what the save says.
			ReadState();
			if (isClient && inSession)
				CallCommand(nameof(CmdRequestState), MultiplayerSession.LocalUserID);
		}

		private void Update()
		{
			if (isServer && inSession)
				ReadState();
		}

		private void ReadState()
		{
			if (_studyable == null)
				return;
			_marked = _studyable.markedForStudy;
			_studied = _studyable.studied;
		}

		public void RequestToggle()
		{
			if (_studyable != null)
				CallCommand(nameof(CmdSetMarked), !_studyable.markedForStudy);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdSetMarked(bool marked)
		{
			using var _ = Profiler.Scope();
			// Two players may click at the same time.
			if (!isServer || _studyable == null || _studyable.studied || _studyable.markedForStudy == marked)
				return;
			_studyable.OnSidescreenButtonPressed();
			RefreshDetails();
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestState(ulong requesterId)
		{
			using var _ = Profiler.Scope();
			if (!isServer || !MultiplayerSession.ConnectedPlayers.ContainsKey(requesterId))
				return;
			ReadState();
			OxySyncManager.SendFullStateForEntityToPlayer(requesterId, NetId);
		}

		private void OnStateChanged(bool oldValue, bool newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || _studyable == null)
				return;
			_studyable.markedForStudy = _marked;
			_studyable.studied = _studied;
			if (_studied)
				_studyable.CancelChore();
			_studyable.Refresh();
			RefreshDetails();
		}

		private void RefreshDetails()
		{
			var details = DetailsScreen.Instance;
			if (details != null && details.target == gameObject && details.gameObject.activeInHierarchy && !Utils.IsEditingInputField())
				details.Refresh(gameObject);
		}
	}
}
