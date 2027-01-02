using System;
using System.Collections.Generic;
using KSerialization;
using Shared.Intervals;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// Which artifacts the colony has analyzed.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class ArtifactSyncer : NetworkBehaviour, IIntervalTickable
	{
		private const float CheckInterval = 1f;
		private const char Separator = '\n';

		[SyncVar(Hook = nameof(OnAnalyzedChanged), SendMode = (int)PacketSendMode.Reliable)]
		private string _analyzed = "";

		public override void OnSpawn()
		{
			NetId = nameof(ArtifactSyncer).GetHashCode();
			base.OnSpawn();
			InterestGroup = -1;
		}

		[Every(CheckInterval)]
		private void CheckOnInterval()
		{
			if (!inSession || !isServer || ArtifactSelector.Instance == null)
				return;
			var selector = ArtifactSelector.Instance;
			_analyzed = Encode(selector.AnalyzedArtifactCount, selector.AnalyzedSpaceArtifactCount, selector.analyzedArtifatIDs);
		}

		private void OnAnalyzedChanged(string oldValue, string newValue)
		{
			using var _ = Profiler.Scope();
			var selector = ArtifactSelector.Instance;
			if (isServer || selector == null || !TryDecode(newValue, out int terrestrial, out int space, out var ids))
				return;
			selector.analyzedArtifactCount = terrestrial;
			selector.analyzedSpaceArtifactCount = space;
			selector.analyzedArtifatIDs = ids;
		}

		internal static string Encode(int terrestrial, int space, List<string> ids)
			=> string.Join(Separator.ToString(), terrestrial, space, string.Join(Separator.ToString(), ids));

		internal static bool TryDecode(string value, out int terrestrial, out int space, out List<string> ids)
		{
			space = 0;
			ids = new List<string>();
			var parts = value.Split(new[] { Separator }, StringSplitOptions.RemoveEmptyEntries);
			terrestrial = 0;
			if (parts.Length < 2 || !int.TryParse(parts[0], out terrestrial) || !int.TryParse(parts[1], out space))
				return false;
			for (int i = 2; i < parts.Length; i++)
				ids.Add(parts[i]);
			return true;
		}
	}
}
