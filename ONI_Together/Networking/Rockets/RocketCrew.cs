using ONI_Together.Networking.Components;
using UnityEngine;

namespace ONI_Together.Networking.Rockets
{
	/// <summary>
	/// The crew of a rocket: the members of its passenger module's assignment group
	/// (AssignmentGroupController). The host sends every change of a crew group, whoever made it (the crew
	/// side screen, or passengers left on another world at a landing); a client's crew side screen asks the
	/// host instead of changing the group itself.
	/// </summary>
	internal static class RocketCrew
	{
		/// <summary>True while this client applies a crew change from the host.</summary>
		public static bool Applying { get; private set; }

		private static AssignmentGroupController CrewController(Clustercraft craft)
		{
			var passengers = craft != null && craft.ModuleInterface != null ? craft.ModuleInterface.GetPassengerModule() : null;
			return passengers != null ? passengers.GetComponent<AssignmentGroupController>() : null;
		}

		// ------------------------------------------------------------------ host

		/// <summary>Postfix of AssignmentGroup.AddMember / RemoveMember.</summary>
		public static void OnHostChanged(AssignmentGroup group, IAssignableIdentity member, bool added)
		{
			if (!MultiplayerSession.IsHostInSession || group == null)
				return;
			foreach (var craft in global::Components.Clustercrafts.Items)
			{
				var crew = CrewController(craft);
				if (crew == null || crew.AssignmentGroupID != group.id || !craft.TryGetComponent<RocketSyncer>(out var syncer))
					continue;
				int minionNetId = MinionNetId(member);
				RocketLog.Info($"host: crew of rocket #{syncer.NetId} {(added ? "+" : "-")} {member?.GetProperName()} #{minionNetId}");
				if (minionNetId != 0)
					syncer.SendCrew(minionNetId, added);
				return;
			}
		}

		public static void RunRequestOnHost(Clustercraft craft, int minionNetId, bool allowed)
		{
			var crew = CrewController(craft);
			var proxy = FindProxy(minionNetId);
			if (crew == null || proxy == null)
			{
				RocketLog.Warn($"host: a client asked for a crew change of rocket #{craft.GetNetId()} with duplicant #{minionNetId}: {(crew == null ? "the rocket has no crew" : "the duplicant is not here")}");
				return;
			}
			RocketLog.Info($"host: runs a client's crew change: {(allowed ? "+" : "-")} {proxy.GetProperName()} in {crew.AssignmentGroupID}");
			crew.SetMember(proxy, allowed);
		}

		// ------------------------------------------------------------------ client

		public static void OnHostCrew(Clustercraft craft, int minionNetId, bool add)
		{
			var crew = CrewController(craft);
			var proxy = FindProxy(minionNetId);
			AssignmentGroup group = null;
			if (crew == null || proxy == null || !Game.Instance.assignmentManager.assignment_groups.TryGetValue(crew.AssignmentGroupID, out group) || group == null)
			{
				RocketLog.Warn($"client: crew change of rocket #{craft.GetNetId()} with duplicant #{minionNetId} not applied: {(crew == null || group == null ? "the crew group" : "the duplicant")} is not here");
				return;
			}
			if (group.HasMember(proxy) == add)
				return;
			Applying = true;
			try
			{
				if (add)
					group.AddMember(proxy);
				else
					group.RemoveMember(proxy);
			}
			finally
			{
				Applying = false;
			}
			RocketLog.Info($"client: crew {group.id} {(add ? "+" : "-")} {proxy.GetProperName()} as on the host");
		}

		/// <summary>Prefix of AssignmentGroupController.SetMember: on a client the change is a request to the host.</summary>
		public static bool ClientMaySetMember(AssignmentGroupController agc, MinionAssignablesProxy minion, bool isAllowed)
		{
			if (!MultiplayerSession.IsClient || Applying)
				return true;
			var syncer = RocketSyncer.Of(agc);
			if (syncer == null)
				return true;
			int minionNetId = MinionNetId(minion);
			RocketLog.Info($"client: asks the host to {(isAllowed ? "add" : "remove")} {minion?.GetProperName()} #{minionNetId} in crew {agc.AssignmentGroupID}");
			syncer.RequestCrew(minionNetId, isAllowed);
			return false;
		}

		// ------------------------------------------------------------------ helpers

		private static int MinionNetId(IAssignableIdentity member)
		{
			GameObject go = member is MinionAssignablesProxy proxy ? proxy.GetTargetGameObject() : (member as KMonoBehaviour)?.gameObject;
			return go != null && go.TryGetComponent<NetworkIdentity>(out var ni) ? ni.NetId : 0;
		}

		private static MinionAssignablesProxy FindProxy(int minionNetId)
		{
			if (minionNetId == 0 || !NetworkIdentityRegistry.TryGetComponent<MinionIdentity>(minionNetId, out var minion) || minion == null)
				return null;
			return minion.assignableProxy?.Get();
		}
	}
}
