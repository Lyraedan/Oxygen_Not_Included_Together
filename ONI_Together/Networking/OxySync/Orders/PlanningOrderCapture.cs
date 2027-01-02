using System.Collections.Generic;
using ONI_Together.Networking.Orders;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Orders
{
	internal static class PlanningOrderCapture
	{
		public static void CaptureAll(List<PlanningOrderRecord> output)
		{
			output?.Clear();
			if (output == null)
				return;

			var seen = new HashSet<GameObject>();
			var prioritizables = global::Components.Prioritizables.Items;
			for (int i = 0; i < prioritizables.Count; i++)
			{
				var prioritizable = prioritizables[i];
				if (prioritizable == null || prioritizable.gameObject == null)
					continue;
				if (!prioritizable.IsPrioritizable())
					continue;
				if (seen.Add(prioritizable.gameObject))
					CaptureGameObject(prioritizable.gameObject, output, seen);
			}

			CaptureComponentList(global::Components.Diggables.Items, output, seen);
			CaptureComponentList(global::Components.HarvestDesignatables.Items, output, seen);
			CaptureComponentList(global::Components.Capturables.Items, output, seen);
			CaptureComponentList(global::Components.FactionAlignments.Items, output, seen);
		}

		private static void CaptureComponentList<T>(IReadOnlyList<T> items, List<PlanningOrderRecord> output, HashSet<GameObject> seen)
			where T : Component
		{
			if (items == null)
				return;
			for (int i = 0; i < items.Count; i++)
			{
				var item = items[i];
				if (item == null || item.gameObject == null)
					continue;
				if (seen.Add(item.gameObject))
					CaptureGameObject(item.gameObject, output, seen);
			}
		}

		public static void CaptureCell(int cell, List<PlanningOrderRecord> output)
		{
			output?.Clear();
			if (output == null || !Grid.IsValidCell(cell))
				return;

			var seenObjects = new HashSet<GameObject>();
			for (int layer = 0; layer < 45; layer++)
			{
				var go = Grid.Objects[cell, layer];
				if (go == null)
					continue;

				if (go.TryGetComponent(out Pickupable pickupable) && pickupable != null)
				{
					var item = pickupable.objectLayerListItem;
					while (item != null)
					{
						if (item.gameObject != null && seenObjects.Add(item.gameObject))
							CaptureGameObject(item.gameObject, output, null);
						item = item.nextItem;
					}
				}

				if (seenObjects.Add(go))
					CaptureGameObject(go, output, null);
			}
		}

		public static void CaptureGameObject(GameObject go, List<PlanningOrderRecord> output, HashSet<GameObject> alreadySeen)
		{
			if (go == null || output == null)
				return;
			int cell = Grid.PosToCell(go);
			if (!Grid.IsValidCell(cell))
				return;
			int worldId = go.GetMyWorldId();
			if (worldId < 0)
				return;

			int entityNetId = 0;
			var identity = go.GetExistingNetIdentity();
			if (identity != null && identity.NetId != 0)
				entityNetId = identity.NetId;

			GetMetadata(go, out bool hasPriority, out int priorityClass, out int priorityValue,
				out bool hasOwner, out ulong ownerId, out Color ownerColor);

			bool addedAny = false;
			void Add(PlanningOrderKind kind, int targetNetId, int recordCell, int flags)
			{
				var record = new PlanningOrderRecord
				{
					WorldId = worldId,
					TargetNetId = targetNetId,
					Cell = recordCell,
					Kind = kind,
					Flags = flags,
					HasPriority = hasPriority,
					PriorityClass = priorityClass,
					PriorityValue = priorityValue,
					HasOwner = hasOwner,
					OwnerId = ownerId,
					OwnerColor = ownerColor,
				};
				output.Add(record);
				addedAny = true;
			}

			if (go.TryGetComponent(out Diggable diggable) && diggable != null)
				Add(PlanningOrderKind.Dig, 0, cell, diggable.digTypeFlags);

			if (go.TryGetComponent(out Moppable moppable) && moppable != null)
				Add(PlanningOrderKind.Mop, 0, cell, 0);

			if (go.TryGetComponent(out Clearable clearable) && clearable != null && clearable.isMarkedForClear)
				Add(PlanningOrderKind.Clear, entityNetId, cell, 0);

			if (go.TryGetComponent(out Disinfectable disinfectable) && disinfectable != null && disinfectable.isMarkedForDisinfect)
				Add(PlanningOrderKind.Disinfect, entityNetId, cell, 0);

			if (go.TryGetComponent(out HarvestDesignatable harvest) && harvest != null
				&& (harvest.MarkedForHarvest || harvest.HarvestWhenReady))
				Add(PlanningOrderKind.Harvest, entityNetId, cell, 0);

			bool emptyPipe = false;
			if (go.TryGetComponent(out EmptyConduitWorkable emptyLiquid) && emptyLiquid != null && emptyLiquid.chore != null)
				emptyPipe = true;
			else if (go.TryGetComponent(out EmptySolidConduitWorkable emptySolid) && emptySolid != null && emptySolid.chore != null)
				emptyPipe = true;
			if (emptyPipe)
				Add(PlanningOrderKind.EmptyPipe, entityNetId, cell, 0);

			if (go.TryGetComponent(out Deconstructable deconstructable) && deconstructable != null
				&& deconstructable.IsMarkedForDeconstruction())
				Add(PlanningOrderKind.Deconstruct, entityNetId, cell, 0);

			if (go.TryGetComponent(out FactionAlignment faction) && faction != null && faction.IsPlayerTargeted())
				Add(PlanningOrderKind.Attack, entityNetId, cell, 0);

			if (go.TryGetComponent(out Capturable capturable) && capturable != null && capturable.IsMarkedForCapture)
				Add(PlanningOrderKind.Capture, entityNetId, cell, 0);

			if (go.TryGetComponent(out Constructable constructable) && constructable != null)
				Add(PlanningOrderKind.Construct, entityNetId, cell, 0);

			if (!addedAny
				&& go.TryGetComponent(out Prioritizable prioritizable) && prioritizable != null
				&& prioritizable.showIcon && prioritizable.IsPrioritizable())
				Add(PlanningOrderKind.Priority, entityNetId, cell, 0);
		}

		private static void GetMetadata(GameObject go,
			out bool hasPriority, out int priorityClass, out int priorityValue,
			out bool hasOwner, out ulong ownerId, out Color ownerColor)
		{
			hasPriority = false;
			priorityClass = 0;
			priorityValue = 5;
			if (go.TryGetComponent(out Prioritizable prioritizable) && prioritizable != null)
			{
				var priority = prioritizable.GetMasterPriority();
				hasPriority = true;
				priorityClass = (int)priority.priority_class;
				priorityValue = priority.priority_value;
			}

			hasOwner = false;
			ownerId = 0;
			ownerColor = Color.white;
			if (go.TryGetComponent(out PlanningOrderOwner owner) && owner != null && owner.HasOwner)
			{
				hasOwner = true;
				ownerId = owner.OwnerId;
				ownerColor = owner.SavedColor;
			}
		}
	}
}
