using KSerialization;
using ONI_Together.Networking.States;
using Shared.OxySync;
using Shared.OxySync.Attributes;

namespace ONI_Together.Networking.Rockets
{
	/// <summary>
	/// The base game's starmap (SpacecraftManager; not added under Spaced Out): which destination the telescopes analyse,
	/// their scores and the destinations' research. Only the host's dupes work a telescope, and a client's clicks on the
	/// analyse button go to the host as a Command. A client takes the scores through EarnDestinationAnalysisPoints, so
	/// the game reveals destinations and unlocks their entries there as on the host.
	/// </summary>
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[SyncPriority(170)]
	public class StarmapSyncer : NetworkBehaviour, IRender200ms
	{
		private const int Reliable = (int)PacketSendMode.Reliable;

		/// <summary>True while this client applies the host's state: the game methods it calls then are no requests.</summary>
		public static bool Applying { get; private set; }

		[SyncVar(Hook = nameof(OnHostTarget), SendMode = Reliable)]
		private int _target = -1;

		// the host's destinations and their analysis scores, pair by pair (a DLC can add a destination on one peer only)
		[SyncVar(Hook = nameof(OnHostIds), SendMode = Reliable)]
		private int[] _destinationIds = new int[0];

		[SyncVar(Hook = nameof(OnHostScores), SendMode = Reliable)]
		private float[] _scores = new float[0];

#pragma warning disable CS0649 // [MyCmpReq] fields are set by KMonoBehaviour
		[MyCmpReq]
		private SpacecraftManager manager;
#pragma warning restore CS0649

		private bool askedHost, hostAnalysisChanged;

		public override void OnSpawn()
		{
			// SpacecraftManager sits on the clock's object, whose NetId GameTimeSyncer sets in its OnSpawn: that one is
			// added at GameClock.OnPrefabInit and this one at SpacecraftManager.OnSpawn, so the NetId is there by now.
			// Both behaviours go under it; their BehaviourIds tell them apart.
			base.OnSpawn();
			SyncInterval = 1f;
			RocketLog.Info($"starmap sync under NetId {NetId}");
		}

		public void Render200ms(float dt)
		{
			if (!inSession || manager.destinations == null)
				return;
			if (isServer)
			{
				HostCapture();
				return;
			}
			if (!askedHost && GameClient.State == ClientState.InGame)
			{
				askedHost = true;
				CallCommand(nameof(CmdResend));
			}
			if (hostAnalysisChanged)
			{
				hostAnalysisChanged = false;
				ApplyHostAnalysis();
			}
		}

		[Command]
		private void CmdResend() => MarkAllDirty();

		/// <summary>SpacecraftManager.GetDestination without its error log: the host's id may not be here.</summary>
		public static SpaceDestination FindDestination(int id)
		{
			foreach (var destination in SpacecraftManager.instance.destinations)
			{
				if (destination.id == id)
					return destination;
			}
			return null;
		}

		// ------------------------------------------------------------------ analysis

		private void HostCapture()
		{
			_target = manager.GetStarmapAnalysisDestinationID();
			var destinations = manager.destinations;
			var ids = new int[destinations.Count];
			var scores = new float[destinations.Count];
			for (int i = 0; i < destinations.Count; i++)
			{
				ids[i] = destinations[i].id;
				scores[i] = manager.GetDestinationAnalysisScore(ids[i]);
			}
			_destinationIds = ids;
			_scores = scores;
		}

		private void OnHostTarget(int oldId, int newId) => hostAnalysisChanged = true;

		private void OnHostIds(int[] oldIds, int[] newIds) => hostAnalysisChanged = true;

		private void OnHostScores(float[] oldScores, float[] newScores) => hostAnalysisChanged = true;

		/// <summary>
		/// The scores first, while this client still has the host's last target: the game completes (and unlocks) only the
		/// destination being analysed, and then clears the target itself.
		/// </summary>
		private void ApplyHostAnalysis()
		{
			if (_scores.Length != _destinationIds.Length)
				return; // the two arrays go out together: the other one is on its way
			Applying = true;
			try
			{
				for (int i = 0; i < _destinationIds.Length; i++)
				{
					int id = _destinationIds[i];
					if (FindDestination(id) == null)
					{
						RocketLog.Warn($"client: the host's starmap destination {id} is not here; its analysis not applied");
						continue;
					}
					float local = manager.GetDestinationAnalysisScore(id);
					if (local == _scores[i])
						continue;
					manager.EarnDestinationAnalysisPoints(id, _scores[i] - local);
					manager.destinationAnalysisScores[id] = _scores[i];
				}
				if (manager.GetStarmapAnalysisDestinationID() != _target)
					manager.SetStarmapAnalysisDestinationID(_target);
			}
			catch (System.Exception e)
			{
				RocketLog.Warn($"client: the host's starmap analysis threw: {e}");
			}
			finally
			{
				Applying = false;
			}
		}

		public void RequestAnalysis(int destinationId)
		{
			RocketLog.Info($"client: asks the host to analyse destination {destinationId}");
			CallCommand(nameof(CmdAnalysis), destinationId);
		}

		/// <summary>As StarmapScreen.RefreshAnalyzeButton: any analysis can be suspended (-1), only an unfinished one started.</summary>
		[Command]
		private void CmdAnalysis(int destinationId)
		{
			if (destinationId != -1)
			{
				var destination = FindDestination(destinationId);
				if (destination == null || manager.GetDestinationAnalysisState(destination) == SpacecraftManager.DestinationAnalysisState.Complete)
				{
					RocketLog.Warn($"host: a client asked to analyse destination {destinationId}, which cannot be analysed here");
					return;
				}
			}
			manager.SetStarmapAnalysisDestinationID(destinationId);
		}

		// ------------------------------------------------------------------ research

		/// <summary>
		/// The host completed a research opportunity of a destination (SpaceDestination.TryCompleteResearchOpportunity, at a
		/// research module's landing). Its rare element gets a random roll there: the clients take the host's.
		/// </summary>
		public void HostResearchDone(SpaceDestination destination, SpaceDestination.ResearchOpportunity opportunity)
		{
			int index = destination.researchOpportunities.IndexOf(opportunity);
			float rareRoll = 0f;
			if (opportunity.discoveredRareResource != SimHashes.Void)
				destination.recoverableElements.TryGetValue(opportunity.discoveredRareResource, out rareRoll);
			RocketLog.Info($"host: research {index} of destination {destination.id} done");
			CallClientRpc(nameof(RpcResearchDone), destination.id, index, rareRoll);
		}

		/// <summary>SpaceDestination.ResearchOpportunity.TryComplete with the host's roll.</summary>
		[ClientRpc]
		private void RpcResearchDone(int destinationId, int index, float rareRoll)
		{
			var destination = FindDestination(destinationId);
			if (destination == null || index < 0 || index >= destination.researchOpportunities.Count)
			{
				RocketLog.Warn($"client: the host's research {index} of destination {destinationId} is not here");
				return;
			}
			var opportunity = destination.researchOpportunities[index];
			opportunity.completed = true;
			var rare = opportunity.discoveredRareResource;
			if (rare != SimHashes.Void && !destination.recoverableElements.ContainsKey(rare))
				destination.recoverableElements.Add(rare, rareRoll);
			RocketLog.Info($"client: research {index} of destination {destinationId} done as on the host");
		}
	}
}
