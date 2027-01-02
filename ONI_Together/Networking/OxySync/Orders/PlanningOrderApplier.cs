using ONI_Together.Networking.Orders;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Orders
{
	internal static class PlanningOrderApplier
	{
		private const int CancelEvent = 2127324410;

		public static bool ApplyUpsert(PlanningOrderRecord record)
		{
			if (record == null || !Grid.IsValidCell(record.Cell))
				return true;

			int cell = record.Cell;
			GameObject target = null;

			switch (record.Kind)
			{
				case PlanningOrderKind.Dig:
					target = EnsureDig(cell, record.Flags);
					break;
				case PlanningOrderKind.Mop:
					target = EnsureMop(cell);
					break;
				case PlanningOrderKind.Clear:
					if (TryResolveTarget(record, cell, out target)
						&& target.TryGetComponent(out Clearable clearable) && clearable != null)
					{
						if (!clearable.isMarkedForClear)
							clearable.MarkForClear();
					}
					break;
				case PlanningOrderKind.Disinfect:
					if (TryResolveTarget(record, cell, out target)
						&& target.TryGetComponent(out Disinfectable disinfectable) && disinfectable != null)
					{
						if (!disinfectable.isMarkedForDisinfect)
							disinfectable.MarkForDisinfect();
					}
					break;
				case PlanningOrderKind.Harvest:
					if (TryResolveTarget(record, cell, out target)
						&& target.TryGetComponent(out HarvestDesignatable harvest) && harvest != null)
					{
						if (!harvest.MarkedForHarvest && !harvest.HarvestWhenReady)
							harvest.SetHarvestWhenReady(true);
					}
					break;
				case PlanningOrderKind.EmptyPipe:
					if (TryResolveTarget(record, cell, out target))
					{
						if (target.TryGetComponent(out EmptyConduitWorkable emptyLiquid) && emptyLiquid != null)
						{
							if (emptyLiquid.chore == null)
								emptyLiquid.MarkForEmptying();
						}
						else if (target.TryGetComponent(out EmptySolidConduitWorkable emptySolid) && emptySolid != null)
						{
							if (emptySolid.chore == null)
								emptySolid.MarkForEmptying();
						}
					}
					break;
				case PlanningOrderKind.Deconstruct:
					if (TryResolveTarget(record, cell, out target)
						&& target.TryGetComponent(out Deconstructable deconstructable) && deconstructable != null)
					{
						if (!deconstructable.IsMarkedForDeconstruction())
							deconstructable.QueueDeconstruction(true);
					}
					break;
				case PlanningOrderKind.Attack:
					if (TryResolveTarget(record, cell, out target)
						&& target.TryGetComponent(out FactionAlignment faction) && faction != null)
					{
						if (!faction.IsPlayerTargeted())
							faction.SetPlayerTargeted(true);
					}
					break;
				case PlanningOrderKind.Capture:
					if (TryResolveTarget(record, cell, out target)
						&& target.TryGetComponent(out Capturable capturable) && capturable != null)
					{
						var priority = GetPrioritySetting(record);
						if (!capturable.IsMarkedForCapture)
							capturable.MarkForCapture(true, priority, true);
						else
							capturable.MarkForCapture(true, priority, true);
					}
					break;
				case PlanningOrderKind.Construct:
					TryResolveTarget(record, cell, out target);
					break;
				case PlanningOrderKind.Priority:
					if (!TryResolveTarget(record, cell, out target)
						&& record.TargetNetId == 0)
						TryFindPrioritizableAtCell(cell, out target);
					break;
			}

			if (target == null)
				return false;

			ApplyMetadata(target, record);
			return true;
		}

		public static void RemoveRecord(PlanningOrderRecord record)
		{
			if (record == null)
				return;
			if (record.TargetNetId == 0 && !Grid.IsValidCell(record.Cell))
				return;

			int cell = record.Cell;
			switch (record.Kind)
			{
				case PlanningOrderKind.Dig:
					if (Grid.Objects[cell, 7] != null)
						Grid.Objects[cell, 7].DeleteObject();
					break;
				case PlanningOrderKind.Mop:
					if (Grid.Objects[cell, 8] != null)
						Grid.Objects[cell, 8].DeleteObject();
					break;
				case PlanningOrderKind.Clear:
					if (TryResolveTarget(record, cell, out var clearTarget)
						&& clearTarget.TryGetComponent(out Clearable clearable) && clearable != null)
						clearable.CancelClearing();
					break;
				case PlanningOrderKind.Disinfect:
					if (TryResolveTarget(record, cell, out var disinfectTarget)
						&& disinfectTarget.TryGetComponent(out Disinfectable disinfectable) && disinfectable != null
						&& disinfectable.isMarkedForDisinfect)
						disinfectTarget.Trigger(CancelEvent);
					break;
				case PlanningOrderKind.Harvest:
					if (TryResolveTarget(record, cell, out var harvestTarget)
						&& harvestTarget.TryGetComponent(out HarvestDesignatable harvest) && harvest != null)
					{
						if (harvest.HarvestWhenReady)
							harvest.SetHarvestWhenReady(false);
						if (harvest.MarkedForHarvest)
							harvestTarget.Trigger(CancelEvent);
					}
					break;
				case PlanningOrderKind.EmptyPipe:
					if (TryResolveTarget(record, cell, out var pipeTarget))
					{
						if (pipeTarget.TryGetComponent(out EmptyConduitWorkable emptyLiquid) && emptyLiquid != null && emptyLiquid.chore != null)
							pipeTarget.Trigger(CancelEvent);
						else if (pipeTarget.TryGetComponent(out EmptySolidConduitWorkable emptySolid) && emptySolid != null && emptySolid.chore != null)
							pipeTarget.Trigger(CancelEvent);
					}
					break;
				case PlanningOrderKind.Deconstruct:
					if (TryResolveTarget(record, cell, out var deconstructTarget)
						&& deconstructTarget.TryGetComponent(out Deconstructable deconstructable) && deconstructable != null
						&& deconstructable.IsMarkedForDeconstruction())
						deconstructable.CancelDeconstruction();
					break;
				case PlanningOrderKind.Attack:
					if (TryResolveTarget(record, cell, out var attackTarget)
						&& attackTarget.TryGetComponent(out FactionAlignment faction) && faction != null
						&& faction.IsPlayerTargeted())
						faction.SetPlayerTargeted(false);
					break;
				case PlanningOrderKind.Capture:
					if (TryResolveTarget(record, cell, out var captureTarget)
						&& captureTarget.TryGetComponent(out Capturable capturable) && capturable != null
						&& capturable.IsMarkedForCapture)
						capturable.MarkForCapture(false);
					break;
				case PlanningOrderKind.Priority:
				case PlanningOrderKind.Construct:
					break;
			}
		}

		private static GameObject EnsureDig(int cell, int flags)
		{
			var existing = Grid.Objects[cell, 7];
			if (existing != null)
			{
				if (existing.TryGetComponent(out Diggable current) && current != null && current.digTypeFlags != flags)
					current.SetDigTypeFlags(flags, true);
				return existing;
			}

			if (!Grid.Solid[cell] || Grid.Foundation[cell] || DebugHandler.InstantBuildMode)
				return null;

			var prefab = Assets.GetPrefab(new Tag("DigPlacer"));
			if (prefab == null)
				return null;

			var go = Util.KInstantiate(prefab);
			var diggable = go.GetComponent<Diggable>();
			if (diggable == null)
				return null;
			diggable.digTypeFlags = flags;
			go.SetActive(true);
			Grid.Objects[cell, 7] = go;
			Grid.SceneLayer layer = DigTool.Instance != null ? DigTool.Instance.visualizerLayer : Grid.SceneLayer.Move;
			var position = Grid.CellToPosCBC(cell, layer);
			position.z -= 0.15f;
			go.transform.SetPosition(position);
			return go;
		}

		private static GameObject EnsureMop(int cell)
		{
			var existing = Grid.Objects[cell, 8];
			if (existing != null)
				return existing;

			if (Grid.Solid[cell] || Grid.Element[cell] == null || !Grid.Element[cell].IsLiquid)
				return null;
			if (!Grid.IsValidCell(Grid.CellBelow(cell)) || !Grid.Solid[Grid.CellBelow(cell)]
				|| Grid.Mass[cell] > MopTool.maxMopAmt)
				return null;

			var prefab = Assets.GetPrefab(new Tag("MopPlacer"));
			if (prefab == null)
				return null;

			var go = Util.KInstantiate(prefab);
			if (go.GetComponent<Moppable>() == null)
				return null;
			Grid.SceneLayer layer = MopTool.Instance != null ? MopTool.Instance.visualizerLayer : Grid.SceneLayer.Move;
			var position = Grid.CellToPosCBC(cell, layer);
			position.z -= 0.15f;
			go.transform.SetPosition(position);
			go.SetActive(true);
			Grid.Objects[cell, 8] = go;
			return go;
		}

		private static bool TryResolveTarget(PlanningOrderRecord record, int cell, out GameObject target)
		{
			target = null;
			if (record.TargetNetId != 0)
			{
				if (NetworkIdentityRegistry.TryGet(record.TargetNetId, out var identity)
					&& identity != null && identity.gameObject != null)
				{
					target = identity.gameObject;
					return true;
				}
				return false;
			}

			return TryFindCellObjectForKind(cell, record.Kind, out target);
		}

		private static bool TryFindCellObjectForKind(int cell, PlanningOrderKind kind, out GameObject target)
		{
			target = null;
			for (int layer = 0; layer < 45; layer++)
			{
				var go = Grid.Objects[cell, layer];
				if (go == null)
					continue;

				if (MatchesKind(go, kind))
				{
					target = go;
					return true;
				}

				if (go.TryGetComponent(out Pickupable pickupable) && pickupable != null)
				{
					var item = pickupable.objectLayerListItem;
					while (item != null)
					{
						if (item.gameObject != null && MatchesKind(item.gameObject, kind))
						{
							target = item.gameObject;
							return true;
						}
						item = item.nextItem;
					}
				}
			}
			return false;
		}

		private static bool MatchesKind(GameObject go, PlanningOrderKind kind)
		{
			switch (kind)
			{
				case PlanningOrderKind.Clear: return go.GetComponent<Clearable>() != null;
				case PlanningOrderKind.Disinfect: return go.GetComponent<Disinfectable>() != null;
				case PlanningOrderKind.Harvest: return go.GetComponent<HarvestDesignatable>() != null;
				case PlanningOrderKind.EmptyPipe:
					return go.GetComponent<EmptyConduitWorkable>() != null || go.GetComponent<EmptySolidConduitWorkable>() != null;
				case PlanningOrderKind.Deconstruct: return go.GetComponent<Deconstructable>() != null;
				case PlanningOrderKind.Attack: return go.GetComponent<FactionAlignment>() != null;
				case PlanningOrderKind.Capture: return go.GetComponent<Capturable>() != null;
				case PlanningOrderKind.Priority:
				case PlanningOrderKind.Construct:
					return go.GetComponent<Prioritizable>() != null || go.GetComponent<Constructable>() != null;
				default:
					return false;
			}
		}

		private static bool TryFindPrioritizableAtCell(int cell, out GameObject target)
		{
			target = null;
			for (int layer = 0; layer < 45; layer++)
			{
				var go = Grid.Objects[cell, layer];
				if (go == null)
					continue;
				if (go.TryGetComponent(out Prioritizable prioritizable) && prioritizable != null && prioritizable.showIcon && prioritizable.IsPrioritizable())
				{
					target = go;
					return true;
				}
				if (go.TryGetComponent(out Pickupable pickupable) && pickupable != null)
				{
					var item = pickupable.objectLayerListItem;
					while (item != null)
					{
						if (item.gameObject != null
							&& item.gameObject.TryGetComponent(out Prioritizable itemPrioritizable) && itemPrioritizable != null
							&& itemPrioritizable.showIcon && itemPrioritizable.IsPrioritizable())
						{
							target = item.gameObject;
							return true;
						}
						item = item.nextItem;
					}
				}
			}
			return false;
		}

		private static void ApplyMetadata(GameObject target, PlanningOrderRecord record)
		{
			if (target == null)
				return;

			if (record.HasPriority && target.TryGetComponent(out Prioritizable prioritizable) && prioritizable != null)
			{
				var wanted = GetPrioritySetting(record);
				if (!prioritizable.GetMasterPriority().Equals(wanted))
					prioritizable.SetMasterPriority(wanted);
			}

			if (record.HasOwner)
				PlanningOrderOwnership.Attach(target, record.OwnerId, record.OwnerColor, onlyIfMissing: false);
		}

		private static PrioritySetting GetPrioritySetting(PlanningOrderRecord record)
		{
			return record.HasPriority
				? new PrioritySetting((PriorityScreen.PriorityClass)record.PriorityClass, record.PriorityValue)
				: new PrioritySetting(PriorityScreen.PriorityClass.basic, 5);
		}
	}
}
