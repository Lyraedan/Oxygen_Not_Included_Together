using KSerialization;
using Shared.Intervals;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// Every new copy of an artifact starts as not analyzed, so clients got theirs back wrapped up again.
	// Somebody really thought "looks done, ship it". It was us.
	[SkipSaveFileSerialization]
	public class ArtifactCharmSyncer : NetworkBehaviour, IIntervalTickable
	{
		private const float CheckInterval = 1f;

		[MyCmpGet]
		private SpaceArtifact _artifact;

		[SyncVar(Hook = nameof(OnAnalyzedChanged), SendMode = (int)PacketSendMode.Reliable)]
		private bool _analyzed;

		[Every(CheckInterval)]
		private void CheckOnInterval()
		{
			if (!inSession)
				return;
			if (isServer)
				_analyzed = !gameObject.HasTag(GameTags.CharmedArtifact);
			else
				Apply();
		}

		private void OnAnalyzedChanged(bool oldValue, bool newValue) => Apply();

		private void Apply()
		{
			using var _ = Profiler.Scope();
			if (!isServer && _analyzed && _artifact != null && gameObject.HasTag(GameTags.CharmedArtifact))
				_artifact.RemoveCharm();
		}
	}
}
