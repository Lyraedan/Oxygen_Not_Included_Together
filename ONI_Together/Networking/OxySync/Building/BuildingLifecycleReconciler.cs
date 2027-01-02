using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Codecs.Building;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Building
{
	internal sealed class BuildingLifecyclePlan
	{
		public readonly List<BuildingLifecycleKey> Remove = new List<BuildingLifecycleKey>();
		public readonly List<BuildingLifecycleRecord> Spawn = new List<BuildingLifecycleRecord>();
		public readonly List<BuildingLifecycleRecord> Replace = new List<BuildingLifecycleRecord>();
		public readonly List<BuildingLifecycleRecord> Update = new List<BuildingLifecycleRecord>();
	}

	internal static class BuildingLifecycleReconciler
	{
		public static BuildingLifecyclePlan BuildPlan(
			IEnumerable<BuildingLifecycleRecord> localRecords,
			IEnumerable<BuildingLifecycleRecord> authoritativeRecords)
		{
			var local = new Dictionary<BuildingLifecycleKey, BuildingLifecycleRecord>();
			if (localRecords != null)
			{
				foreach (var record in localRecords)
				{
					if (record != null)
						local[record.Key] = record;
				}
			}

			var authoritative = new Dictionary<BuildingLifecycleKey, BuildingLifecycleRecord>();
			if (authoritativeRecords != null)
			{
				foreach (var record in authoritativeRecords)
				{
					if (record != null)
						authoritative[record.Key] = record;
				}
			}

			var plan = new BuildingLifecyclePlan();
			foreach (var key in local.Keys)
			{
				if (!authoritative.ContainsKey(key))
					plan.Remove.Add(key);
			}

			foreach (var kvp in authoritative)
			{
				var remote = kvp.Value;
				if (!local.TryGetValue(kvp.Key, out var current))
				{
					plan.Spawn.Add(remote);
					continue;
				}

				if (NeedsStructuralReplacement(current, remote))
				{
					plan.Replace.Add(remote);
					continue;
				}

				if (NeedsMetadataUpdate(current, remote))
					plan.Update.Add(remote);
			}

			return plan;
		}

		public static bool NeedsStructuralReplacement(BuildingLifecycleRecord local, BuildingLifecycleRecord remote)
		{
			if (local == null || remote == null)
				return local != remote;
			if (local.Phase != remote.Phase)
				return true;
			if (!string.Equals(local.PrefabId, remote.PrefabId))
				return true;
			if (local.Orientation != remote.Orientation)
				return true;
			if (local.IsReplacement != remote.IsReplacement)
				return true;
			return !MaterialsEqual(local.MaterialTags, remote.MaterialTags);
		}

		public static bool NeedsMetadataUpdate(BuildingLifecycleRecord local, BuildingLifecycleRecord remote)
		{
			if (local == null || remote == null)
				return local != remote;
			if (local.IsMarkedForDeconstruction != remote.IsMarkedForDeconstruction)
				return true;
			if (local.AllowDeconstruction != remote.AllowDeconstruction)
				return true;
			if (!FacadesEqual(local.FacadeId, remote.FacadeId))
				return true;
			if (local.HasPriority != remote.HasPriority)
				return true;
			if (local.HasPriority && (local.PriorityClass != remote.PriorityClass || local.PriorityValue != remote.PriorityValue))
				return true;
			if (!OwnersEqual(local, remote))
				return true;
			if (local.Phase == BuildingLifecyclePhase.UnderConstruction)
			{
				if (local.WorkTimeTotal != remote.WorkTimeTotal)
					return true;
				if (local.WorkTimeRemaining != remote.WorkTimeRemaining)
					return true;
			}
			return false;
		}

		public static bool LifecycleFieldsEqual(BuildingLifecycleRecord local, BuildingLifecycleRecord remote)
		{
			return !NeedsStructuralReplacement(local, remote) && !NeedsMetadataUpdate(local, remote);
		}

		/// <summary>
		/// Host-side change detection for lifecycle deltas. Work progress and temperature
		/// are deliberately excluded here: they change continuously and are already carried
		/// by their existing sync paths / the periodic full snapshot.
		/// </summary>
		public static bool NeedsHostOp(BuildingLifecycleRecord previous, BuildingLifecycleRecord current)
		{
			if (NeedsStructuralReplacement(previous, current))
				return true;
			if (previous.IsMarkedForDeconstruction != current.IsMarkedForDeconstruction)
				return true;
			if (previous.AllowDeconstruction != current.AllowDeconstruction)
				return true;
			if (!FacadesEqual(previous.FacadeId, current.FacadeId))
				return true;
			if (previous.HasPriority != current.HasPriority)
				return true;
			if (previous.HasPriority && (previous.PriorityClass != current.PriorityClass || previous.PriorityValue != current.PriorityValue))
				return true;
			if (!OwnersEqual(previous, current))
				return true;
			return false;
		}

		private static bool OwnersEqual(BuildingLifecycleRecord left, BuildingLifecycleRecord right)
		{
			if (left.HasOwner != right.HasOwner)
				return false;
			if (!left.HasOwner)
				return true;
			if (left.OwnerId != right.OwnerId)
				return false;
			return ColorsEqual(left.OwnerColor, right.OwnerColor);
		}

		private static bool ColorsEqual(Color left, Color right)
		{
			const float epsilon = 0.0001f;
			return Mathf.Abs(left.r - right.r) <= epsilon
				&& Mathf.Abs(left.g - right.g) <= epsilon
				&& Mathf.Abs(left.b - right.b) <= epsilon
				&& Mathf.Abs(left.a - right.a) <= epsilon;
		}

		private static bool FacadesEqual(string left, string right)
		{
			return string.Equals(NormalizeFacade(left), NormalizeFacade(right));
		}

		internal static string NormalizeFacade(string facade)
		{
			return string.IsNullOrEmpty(facade) ? "DEFAULT_FACADE" : facade;
		}

		private static bool MaterialsEqual(List<string> left, List<string> right)
		{
			int leftCount = left?.Count ?? 0;
			int rightCount = right?.Count ?? 0;
			if (leftCount != rightCount)
				return false;
			for (int i = 0; i < leftCount; i++)
			{
				if (!string.Equals(left[i], right[i]))
					return false;
			}
			return true;
		}
	}
}
