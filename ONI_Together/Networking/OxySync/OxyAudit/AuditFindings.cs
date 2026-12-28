using System.Collections.Generic;

namespace ONI_Together.Networking.OxySync.OxyAudit
{
	internal sealed class AuditFinding
	{
		public int NetId;
		public int GroupId;
		public int Checks;
		public float FirstSeen;
		public bool Confirmed;
		public List<StorageDifference> Differences;
	}

	// The normal sync takes up to a second, so one mismatch proves nothing.
	// A storage only counts as wrong when several checks in a row disagree.
	internal sealed class AuditFindings
	{
		private const int ChecksToConfirm = 3;
		private const float SecondsToConfirm = 4f;

		private readonly Dictionary<int, AuditFinding> _findings = new Dictionary<int, AuditFinding>();

		// Replaced as a whole, because the overlay reads it from worker threads.
		public HashSet<int> ConfirmedGroups { get; private set; } = new HashSet<int>();

		public IEnumerable<AuditFinding> All => _findings.Values;

		// Returns the finding when this check confirmed it.
		public AuditFinding Report(int netId, int groupId, List<StorageDifference> differences, float now)
		{
			if (differences.Count == 0)
			{
				if (_findings.Remove(netId))
					RefreshGroups();
				return null;
			}

			if (!_findings.TryGetValue(netId, out var finding))
				_findings[netId] = finding = new AuditFinding { NetId = netId, FirstSeen = now };
			finding.GroupId = groupId;
			finding.Differences = differences;
			finding.Checks++;

			if (finding.Confirmed || finding.Checks < ChecksToConfirm || now - finding.FirstSeen < SecondsToConfirm)
				return null;
			finding.Confirmed = true;
			RefreshGroups();
			return finding;
		}

		public void ClearGroup(int groupId) => RemoveWhere(finding => finding.GroupId == groupId);

		public void KeepGroups(HashSet<int> groups) => RemoveWhere(finding => !groups.Contains(finding.GroupId));

		public void Clear() => RemoveWhere(_ => true);

		private void RemoveWhere(System.Predicate<AuditFinding> match)
		{
			List<int> remove = null;
			foreach (var finding in _findings.Values)
			{
				if (match(finding))
					(remove ??= new List<int>()).Add(finding.NetId);
			}
			if (remove == null)
				return;
			foreach (int netId in remove)
				_findings.Remove(netId);
			RefreshGroups();
		}

		private void RefreshGroups()
		{
			var groups = new HashSet<int>();
			foreach (var finding in _findings.Values)
			{
				if (finding.Confirmed)
					groups.Add(finding.GroupId);
			}
			ConfirmedGroups = groups;
		}
	}
}
