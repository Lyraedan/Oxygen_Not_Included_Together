using System;
using System.Collections.Generic;
using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// Which seeds a botanical analyzer may use.
	[SkipSaveFileSerialization]
	public class SeedAnalysisSyncer : NetworkBehaviour
	{
		private const char Separator = '\n';

		[SyncVar(Hook = nameof(OnForbiddenChanged), SendMode = (int)PacketSendMode.Reliable)]
		private string _forbidden = "";

		private GeneticAnalysisStation.StatesInstance _instance;
		private GeneticAnalysisStation.StatesInstance Smi => _instance ??= gameObject.GetSMI<GeneticAnalysisStation.StatesInstance>();
		private bool _applying;

		public override void OnSpawn()
		{
			base.OnSpawn();
			SyncInterval = 0.1f;
			Publish();
		}

		internal void Publish()
		{
			var names = new List<string>();
			if (Smi?.forbiddenSeeds != null)
				foreach (var seed in Smi.forbiddenSeeds)
					names.Add(seed.Name);
			names.Sort(StringComparer.Ordinal);
			_forbidden = string.Join(Separator.ToString(), names);
		}

		// False when the caller should let the game do it.
		internal bool TryRequest(Tag seed, bool forbidden)
		{
			if (_applying || !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
				return false;
			CallCommand(nameof(CmdSetForbidden), seed.Name, forbidden);
			return true;
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdSetForbidden(string seed, bool forbidden)
		{
			using var _ = Profiler.Scope();
			if (isServer && Assets.TryGetPrefab(seed) != null)
				Smi?.SetSeedForbidden(seed, forbidden);
		}

		private void OnForbiddenChanged(string oldValue, string newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || Smi == null)
				return;
			var wanted = new HashSet<Tag>();
			foreach (var name in newValue.Split(new[] { Separator }, StringSplitOptions.RemoveEmptyEntries))
				wanted.Add(new Tag(name));

			_applying = true;
			try
			{
				if (Smi.forbiddenSeeds != null)
					foreach (var seed in new List<Tag>(Smi.forbiddenSeeds))
						if (!wanted.Contains(seed))
							Smi.SetSeedForbidden(seed, false);
				foreach (var seed in wanted)
					Smi.SetSeedForbidden(seed, true);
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
