using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// The databank that comes with the texts in ruins. Everyone reads for themselves,
	// but the databank exists once and comes from the host.
	[SkipSaveFileSerialization]
	public class LoreSyncer : NetworkBehaviour
	{
		// Host only
		private bool _taken;

		// While a click runs whose databank must not appear.
		internal static bool SkipDatabank { get; private set; }

		internal void BeginRead(bool firstTime)
		{
			if (!firstTime || !MultiplayerSession.InActiveSession)
				return;
			if (MultiplayerSession.IsClient)
			{
				SkipDatabank = true;
				CallCommand(nameof(CmdTakeDatabank));
			}
			else
			{
				SkipDatabank = _taken;
				_taken = true;
			}
		}

		internal static void EndRead() => SkipDatabank = false;

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdTakeDatabank()
		{
			using var _ = Profiler.Scope();
			// One databank per ruin, you braindead vending machine, not one per player.
			if (!isServer || _taken || !DlcManager.IsExpansion1Active() || !TryGetComponent<LoreBearer>(out var lore) || lore.BeenClicked)
				return;
			_taken = true;
			// Clients get it through the patch on SpawnPrefab.
			Scenario.SpawnPrefab(Grid.PosToCell(gameObject), 0, 1, "OrbitalResearchDatabank", Grid.SceneLayer.Front).SetActive(true);
		}
	}
}
