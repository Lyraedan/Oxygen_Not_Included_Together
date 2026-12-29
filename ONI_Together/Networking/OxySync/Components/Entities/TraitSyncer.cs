using System;
using System.Collections.Generic;
using KSerialization;
using Klei.AI;
using Shared.Intervals;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// The traits of a duplicant. Clients roll new ones when they have to recreate it.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class TraitSyncer : NetworkBehaviour, IIntervalTickable
	{
		private const float CheckInterval = 1f;
		private const char Separator = '\n';

		[MyCmpGet]
		private Traits _traits;

		[SyncVar(Hook = nameof(OnTraitsChanged), SendMode = (int)PacketSendMode.Reliable)]
		private string _ids = "";

		private bool _requested;

		public override void OnSpawn()
		{
			base.OnSpawn();
			InterestGroup = -1;
		}

		[Every(CheckInterval)]
		private void CheckOnInterval()
		{
			if (!inSession || _traits == null)
				return;

			if (isServer)
			{
				_ids = Read();
			}
			else if (!_requested && NetId != 0)
			{
				// This duplicant may be a new copy.
				_requested = true;
				CallCommand(nameof(CmdRequestTraits), MultiplayerSession.LocalUserID);
			}
		}

		private string Read()
		{
			var ids = new List<string>();
			foreach (var trait in _traits.TraitList)
				if (trait.ShouldSave && !ids.Contains(trait.Id))
					ids.Add(trait.Id);
			ids.Sort(StringComparer.Ordinal);
			return string.Join(Separator.ToString(), ids);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestTraits(ulong player)
		{
			if (isServer)
				CallTargetRpc(player, nameof(TargetSetTraits), Read());
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetSetTraits(string ids) => OnTraitsChanged("", ids);

		private void OnTraitsChanged(string oldValue, string newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || _traits == null || Read() == newValue)
				return;
			var wanted = new HashSet<string>(newValue.Split(new[] { Separator }, StringSplitOptions.RemoveEmptyEntries));
			foreach (var trait in new List<Trait>(_traits.TraitList))
				if (trait.ShouldSave && !wanted.Remove(trait.Id))
					_traits.Remove(trait);
			foreach (var id in wanted)
			{
				var trait = Db.Get().traits.TryGet(id);
				if (trait != null)
					_traits.Add(trait);
			}
		}
	}
}
