using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Codecs.Building;
using ONI_Together.Networking.Packets.Tools.Build;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Building
{
	internal static class BuildingLifecycleApplier
	{
		private static readonly Dictionary<BuildingLifecycleKey, GameObject> TrackedObjects =
			new Dictionary<BuildingLifecycleKey, GameObject>();
		private static readonly Dictionary<GameObject, BuildingLifecycleKey> ObjectKeys =
			new Dictionary<GameObject, BuildingLifecycleKey>();
		private static readonly Dictionary<BuildingLifecycleKey, List<BuildingChunkKey>> KeyChunks =
			new Dictionary<BuildingLifecycleKey, List<BuildingChunkKey>>();
		private static readonly Dictionary<BuildingChunkKey, HashSet<BuildingLifecycleKey>> ChunkKeys =
			new Dictionary<BuildingChunkKey, HashSet<BuildingLifecycleKey>>();
		private static bool _didInitialScan;
		private static bool _inInitialScan;

		private static int _frame = -1;
		private static readonly HashSet<(int, string, int)> _appliedThisFrame = new HashSet<(int, string, int)>();

		public static bool RegisterBuilding(GameObject go)
		{
			return RegisterBuildingInternal(go, notify: true);
		}

		private static bool RegisterBuildingInternal(GameObject go, bool notify)
		{
			if (go == null || !go.activeInHierarchy)
				return false;

			if (ObjectKeys.TryGetValue(go, out var existingKey))
				RemoveRegistration(existingKey, go, notify: false);

			if (!TryGetKey(go, out var key))
				return false;

			if (TrackedObjects.TryGetValue(key, out var existing) && existing != null && existing != go)
				RemoveRegistration(key, existing, notify: false);

			var building = go.GetComponent<global::Building>();
			var chunks = building != null && building.Def != null
				? BuildingLifecycleChunks.GetChunkKeys(key.WorldId, key.Cell, building.Def, building.Orientation)
				: new List<BuildingChunkKey> { new BuildingChunkKey(key.WorldId, 0, 0) };
			if (chunks.Count == 0)
				chunks.Add(new BuildingChunkKey(key.WorldId, 0, 0));

			TrackedObjects[key] = go;
			ObjectKeys[go] = key;
			KeyChunks[key] = chunks;
			for (int i = 0; i < chunks.Count; i++)
			{
				var chunk = chunks[i];
				if (!ChunkKeys.TryGetValue(chunk, out var keys))
				{
					keys = new HashSet<BuildingLifecycleKey>();
					ChunkKeys[chunk] = keys;
				}
				keys.Add(key);
			}

			if (notify && !_inInitialScan)
				BuildingLifecycleSyncer.NotifyObjectRegistered(go);
			return true;
		}

		public static void UnregisterBuilding(GameObject go)
		{
			if (go == null)
				return;

			if (ObjectKeys.TryGetValue(go, out var key))
			{
				RemoveRegistration(key, go, notify: true);
				return;
			}

			if (TryGetKey(go, out key))
				RemoveRegistration(key, go, notify: false);
		}

		private static void RemoveRegistration(BuildingLifecycleKey key, GameObject go, bool notify)
		{
			if (!TrackedObjects.TryGetValue(key, out var existing) || existing != go)
				return;

			TrackedObjects.Remove(key);
			ObjectKeys.Remove(go);
			if (KeyChunks.TryGetValue(key, out var chunks))
			{
				for (int i = 0; i < chunks.Count; i++)
				{
					var chunk = chunks[i];
					if (!ChunkKeys.TryGetValue(chunk, out var keys))
						continue;
					keys.Remove(key);
					if (keys.Count == 0)
						ChunkKeys.Remove(chunk);
				}
				KeyChunks.Remove(key);
			}

			if (notify && !_inInitialScan)
				BuildingLifecycleSyncer.NotifyObjectUnregistered(key);
		}

		public static void ResetTracking()
		{
			TrackedObjects.Clear();
			ObjectKeys.Clear();
			KeyChunks.Clear();
			ChunkKeys.Clear();
			_didInitialScan = false;
		}

		public static void PrepareWorldTracking()
		{
			List<BuildingLifecycleKey> dead = null;
			foreach (var kvp in TrackedObjects)
			{
				if (kvp.Value == null)
				{
					dead ??= new List<BuildingLifecycleKey>();
					dead.Add(kvp.Key);
				}
			}
			if (dead != null)
			{
				for (int i = 0; i < dead.Count; i++)
				{
					if (TrackedObjects.TryGetValue(dead[i], out var go))
						RemoveRegistration(dead[i], go, notify: false);
				}
			}
			_didInitialScan = true;
			_inInitialScan = false;
		}

		private static void EnsureInitialScan()
		{
			if (_didInitialScan || Grid.WidthInCells == 0)
				return;

			_didInitialScan = true;
			_inInitialScan = true;
			try
			{
				var completes = global::Components.BuildingCompletes.Items;
				for (int i = 0; i < completes.Count; i++)
				{
					var building = completes[i];
					if (building != null)
						RegisterBuildingInternal(building.gameObject, notify: false);
				}
			}
			catch (Exception ex)
			{
				DebugConsole.LogWarning($"[BuildingLifecycleApplier] Initial building scan failed: {ex.Message}");
			}
			finally
			{
				_inInitialScan = false;
			}
		}

		internal static List<BuildingLifecycleRecord> CaptureAllRecords()
		{
			EnsureInitialScan();
			var records = new List<BuildingLifecycleRecord>();
			foreach (var kvp in CaptureLocalMap())
			{
				if (TryCaptureRecord(kvp.Value, out var record))
					records.Add(record);
			}
			return records;
		}

		internal static Dictionary<BuildingLifecycleKey, GameObject> CaptureLocalMap()
		{
			EnsureInitialScan();
			var map = new Dictionary<BuildingLifecycleKey, GameObject>(TrackedObjects.Count);
			foreach (var kvp in TrackedObjects)
			{
				if (kvp.Value != null)
					map[kvp.Key] = kvp.Value;
			}
			return map;
		}

		internal static Dictionary<BuildingLifecycleKey, GameObject> CaptureLocalMapForChunk(BuildingChunkKey chunk)
		{
			EnsureInitialScan();
			var map = new Dictionary<BuildingLifecycleKey, GameObject>();
			if (!ChunkKeys.TryGetValue(chunk, out var keys))
				return map;
			foreach (var key in keys)
			{
				if (TrackedObjects.TryGetValue(key, out var go) && go != null)
					map[key] = go;
			}
			return map;
		}

		internal static bool TryGetKey(GameObject go, out BuildingLifecycleKey key)
		{
			key = default;
			if (go == null)
				return false;

			if (!go.TryGetComponent<global::Building>(out var building) || building == null || building.Def == null)
				return false;

			// Rocket modules move (launch, landing, reordering), so a cell does not name one: RocketSyncer syncs them.
			if (go.TryGetComponent<RocketModuleCluster>(out _))
				return false;

			int cell = Grid.PosToCell(go);
			if (!Grid.IsValidCell(cell))
				return false;

			int worldId = go.GetMyWorldId();
			if (worldId < 0)
				worldId = 0;

			int layer = (int)building.Def.ObjectLayer;
			if (go.TryGetComponent<Constructable>(out var constructable) && constructable != null
				&& constructable.IsReplacementTile
				&& building.Def.ReplacementLayer != ObjectLayer.NumLayers)
			{
				layer = (int)building.Def.ReplacementLayer;
			}

			key = new BuildingLifecycleKey(worldId, cell, layer);
			return true;
		}

		internal static bool TryFindLocalObject(BuildingLifecycleKey key, out GameObject go)
		{
			EnsureInitialScan();
			if (TrackedObjects.TryGetValue(key, out go) && go != null)
				return true;
			if (go != null)
				RemoveRegistration(key, go, notify: false);
			go = null;
			return false;
		}

		internal static bool TryCaptureRecord(GameObject go, out BuildingLifecycleRecord record)
		{
			record = null;
			if (go == null)
				return false;
			if (!go.TryGetComponent<global::Building>(out var building) || building == null || building.Def == null)
				return false;
			if (!TryGetKey(go, out var key))
				return false;

			var def = building.Def;
			var constructable = go.GetComponent<Constructable>();
			var complete = go.GetComponent<BuildingComplete>();
			if (constructable == null && complete == null)
				return false;

			var deconstructable = go.GetComponent<Deconstructable>();
			var result = new BuildingLifecycleRecord
			{
				WorldId = key.WorldId,
				Cell = key.Cell,
				Layer = key.Layer,
				Phase = constructable != null ? BuildingLifecyclePhase.UnderConstruction : BuildingLifecyclePhase.Complete,
				PrefabId = def.PrefabID,
				Orientation = (int)building.Orientation,
				FacadeId = go.GetComponent<BuildingFacade>()?.CurrentFacade ?? "DEFAULT_FACADE",
				IsReplacement = constructable != null && constructable.IsReplacementTile,
				CreationTime = complete != null ? complete.creationTime : -1f,
				IsMarkedForDeconstruction = deconstructable != null && deconstructable.IsMarkedForDeconstruction(),
				AllowDeconstruction = deconstructable == null || deconstructable.allowDeconstruction,
			};

			if (constructable != null && constructable.SelectedElementsTags != null)
			{
				foreach (var tag in constructable.SelectedElementsTags)
				{
					if (tag.IsValid)
						result.MaterialTags.Add(tag.ToString());
				}
			}
			else if (deconstructable != null && deconstructable.constructionElements != null && deconstructable.constructionElements.Length > 0)
			{
				foreach (var tag in deconstructable.constructionElements)
				{
					if (tag.IsValid)
						result.MaterialTags.Add(tag.ToString());
				}
			}
			else
			{
				var defaults = def.DefaultElements();
				if (defaults != null)
				{
					foreach (var tag in defaults)
					{
						if (tag.IsValid)
							result.MaterialTags.Add(tag.ToString());
					}
				}
			}

			var prioritizable = go.GetComponent<Prioritizable>();
			if (prioritizable != null)
			{
				var priority = prioritizable.GetMasterPriority();
				result.HasPriority = true;
				result.PriorityClass = (int)priority.priority_class;
				result.PriorityValue = priority.priority_value;
			}

			var pe = go.GetComponent<PrimaryElement>();
			float temperature = pe != null ? pe.Temperature : def.Temperature;
			result.Temperature = SanitizeFloat(temperature, def.Temperature);

			if (constructable != null)
			{
				result.WorkTimeTotal = SanitizeNonNegative(constructable.GetWorkTime());
				result.WorkTimeRemaining = SanitizeNonNegative(constructable.WorkTimeRemaining);
			}

			var visualizer = go.GetComponent<KAnimGraphTileVisualizer>();
			if (visualizer != null)
				result.UtilityConnections = (int)visualizer.Connections;

			record = result;
			return true;
		}

		internal static void ApplyFullSnapshot(BuildingLifecycleSnapshot snapshot)
		{
			if (snapshot == null)
				return;

			var localObjects = CaptureLocalMap();
			var localRecords = new List<BuildingLifecycleRecord>(localObjects.Count);
			foreach (var kvp in localObjects)
			{
				if (TryCaptureRecord(kvp.Value, out var local))
					localRecords.Add(local);
			}

			var plan = BuildingLifecycleReconciler.BuildPlan(localRecords, snapshot.Records);
			var changedKeys = new HashSet<BuildingLifecycleKey>();
			ExecutePlan(plan, localObjects, changedKeys);
			BuildingLifecycleSyncer.Instance?.RefreshClientPresenceForKeys(changedKeys);
		}

		internal static void ApplyChunkSnapshot(BuildingChunkKey chunk, BuildingLifecycleSnapshot snapshot)
		{
			if (snapshot == null)
				return;

			var localObjects = CaptureLocalMapForChunk(chunk);
			var localRecords = new List<BuildingLifecycleRecord>(localObjects.Count);
			foreach (var kvp in localObjects)
			{
				if (TryCaptureRecord(kvp.Value, out var local))
					localRecords.Add(local);
			}

			var plan = BuildingLifecycleReconciler.BuildPlan(localRecords, snapshot.Records);
			var changedKeys = new HashSet<BuildingLifecycleKey>();
			ExecutePlan(plan, localObjects, changedKeys);
			BuildingLifecycleSyncer.Instance?.RefreshClientPresenceForKeys(changedKeys);
		}

		private static void ExecutePlan(
			BuildingLifecyclePlan plan,
			Dictionary<BuildingLifecycleKey, GameObject> localObjects,
			HashSet<BuildingLifecycleKey> changedKeys)
		{
			foreach (var key in plan.Remove)
			{
				changedKeys.Add(key);
				if (localObjects.TryGetValue(key, out var go) && go != null)
					RemoveObject(go);
			}

			foreach (var record in plan.Replace)
			{
				changedKeys.Add(record.Key);
				if (localObjects.TryGetValue(record.Key, out var go) && go != null)
				{
					if (record.Phase == BuildingLifecyclePhase.Complete)
						ApplyCompleteBuilding(record);
					else
					{
						RemoveObject(go);
						SpawnConstructable(record);
					}
				}
				else
				{
					SpawnRecord(record);
				}
			}

			foreach (var record in plan.Spawn)
			{
				changedKeys.Add(record.Key);
				SpawnRecord(record);
			}

			foreach (var record in plan.Update)
			{
				changedKeys.Add(record.Key);
				if (localObjects.TryGetValue(record.Key, out var go) && go != null)
					ApplyMetadata(go, record);
			}
		}

		internal static void ApplyDelta(BuildingLifecycleDelta delta)
		{
			if (delta == null || delta.Ops == null)
				return;

			var changedKeys = new HashSet<BuildingLifecycleKey>();
			foreach (var op in delta.Ops)
			{
				if (op?.Record == null)
					continue;

				changedKeys.Add(op.Record.Key);
				if (op.Kind == BuildingLifecycleOpKind.Remove)
				{
					if (TryFindLocalObject(op.Record.Key, out var go) && go != null)
						RemoveObject(go);
					continue;
				}

				ApplyRecord(op.Record);
			}
			BuildingLifecycleSyncer.Instance?.RefreshClientPresenceForKeys(changedKeys);
		}

		private static void ApplyRecord(BuildingLifecycleRecord record)
		{
			if (record == null)
				return;

			if (!TryFindLocalObject(record.Key, out var go) || go == null)
			{
				SpawnRecord(record);
				return;
			}

			if (TryCaptureRecord(go, out var local) && BuildingLifecycleReconciler.NeedsStructuralReplacement(local, record))
			{
				if (record.Phase == BuildingLifecyclePhase.Complete)
				{
					ApplyCompleteBuilding(record);
				}
				else
				{
					RemoveObject(go);
					SpawnConstructable(record);
				}
				return;
			}

			ApplyMetadata(go, record);
		}

		private static void SpawnRecord(BuildingLifecycleRecord record)
		{
			if (record == null)
				return;

			// A new rocket interior: its buildings can arrive before this client has made that world, whose
			// template brings them. Whatever still differs then comes with the next manifest.
			if (Grid.IsValidCell(record.Cell) && record.WorldId > 0 && Grid.WorldIdx[record.Cell] != record.WorldId)
				return;

			if (record.Phase == BuildingLifecyclePhase.Complete)
				ApplyCompleteBuilding(record);
			else
				SpawnConstructable(record);
		}

		private static void RemoveObject(GameObject go)
		{
			using var _ = Profiler.Scope();
			if (go == null)
				return;

			if (go.GetComponent<Constructable>() != null)
			{
				// Mirrors the vanilla cancel path (Cancellable.OnCancel + Constructable.OnCancel)
				// without sending commands while the lifecycle apply guard is active.
				bool hasCancellable = go.GetComponent<Cancellable>() != null;
				go.Trigger((int)GameHashes.Cancel);
				if (!hasCancellable && go != null)
					go.DeleteObject();
				return;
			}

			go.DeleteObject();
		}

		internal static bool ArePlacementCellsValid(BuildingDef def, int cell, Orientation orientation)
		{
			if (def == null || !Grid.IsValidCell(cell))
				return false;
			if (def.PlacementOffsets == null || def.PlacementOffsets.Length == 0)
				return true;

			for (int i = 0; i < def.PlacementOffsets.Length; i++)
			{
				var rotated = Rotatable.GetRotatedCellOffset(def.PlacementOffsets[i], orientation);
				int placementCell = Grid.OffsetCell(cell, rotated);
				if (!Grid.IsValidCell(placementCell))
					return false;
			}
			return true;
		}

		// Applies initial connection bits only when creating/transitioning a building.
		// Never call this from metadata/update reconciliation: for real conduits/wires
		// SetConnections mutates the live UtilityNetworkManager grid, and arbitrary host
		// bits applied to an already-built local graph can clear one side of an edge
		// without clearing the inverse side.
		private static void ApplySpawnedConnections(GameObject go, BuildingLifecycleRecord record)
		{
			if (go == null || record == null)
				return;
			var visualizer = go.GetComponent<KAnimGraphTileVisualizer>();
			if (visualizer == null)
				return;

			var connections = (UtilityConnections)record.UtilityConnections;
			if (!visualizer.isSpawned)
			{
				// Matches Constructable.FinishConstruction: seed Connections before OnSpawn
				// so KAnimGraphTileVisualizer.OnSpawn registers them with the network manager.
				visualizer.Connections = connections;
			}
			else
			{
				visualizer.UpdateConnections(connections);
				var building = go.GetComponent<global::Building>();
				if (building != null && building.Def != null)
				{
					int cell = Grid.PosToCell(go);
					TileVisualizer.RefreshCell(cell, building.Def.TileLayer, building.Def.ReplacementLayer);
				}
			}
		}

		private static void SpawnConstructable(BuildingLifecycleRecord record)
		{
			var def = Assets.GetBuildingDef(record.PrefabId);
			if (def == null || !Grid.IsValidCell(record.Cell))
				return;

			var orientation = (Orientation)record.Orientation;
			if (!ArePlacementCellsValid(def, record.Cell, orientation))
			{
				DebugConsole.LogWarning($"[BuildingLifecycleApplier] Ignoring invalid constructable placement {record.PrefabId} at cell {record.Cell} orientation {orientation}.");
				return;
			}

			var tags = ResolveTags(def, record.MaterialTags);
			if (tags == null || tags.Count == 0)
				return;

			string facade = string.IsNullOrEmpty(record.FacadeId) ? "DEFAULT_FACADE" : record.FacadeId;
			Vector3 pos = Grid.CellToPosCBC(record.Cell, Grid.SceneLayer.Building);
			GameObject visualizer = def.BuildingPreview != null ? Util.KInstantiate(def.BuildingPreview, pos) : null;
			GameObject go = null;

			try
			{
				if (record.IsReplacement)
				{
					go = def.TryReplaceTile(visualizer, pos, orientation, tags, facade);
					if (go != null && def.ReplacementLayer != ObjectLayer.NumLayers)
						Grid.Objects[record.Cell, (int)def.ReplacementLayer] = go;
				}
				else
				{
					go = def.TryPlace(visualizer, pos, orientation, tags, facade);
				}

				if (go == null)
					go = InstantiateConstructableFallback(def, pos, orientation, tags, facade, record.IsReplacement);
			}
			catch (Exception ex)
			{
				DebugConsole.LogWarning($"[BuildingLifecycleApplier] Spawn constructable {record.PrefabId} at {record.Cell} failed: {ex.Message}");
			}
			finally
			{
				if (visualizer != null)
					Util.KDestroyGameObject(visualizer);
			}

			if (go == null)
				return;

			var constructable = go.GetComponent<Constructable>();
			if (constructable != null && constructable.IsReplacementTile != record.IsReplacement)
				constructable.IsReplacementTile = record.IsReplacement;

			var pe = go.GetComponent<PrimaryElement>();
			if (pe != null && record.Temperature > 0f && !float.IsNaN(record.Temperature) && !float.IsInfinity(record.Temperature))
				pe.Temperature = record.Temperature;

			ApplySpawnedConnections(go, record);
			ApplyMetadata(go, record);
		}

		private static GameObject InstantiateConstructableFallback(
			BuildingDef def, Vector3 pos, Orientation orientation, List<Tag> tags, string facade, bool isReplacement)
		{
			if (def == null)
				return null;
			int cell = Grid.PosToCell(pos);
			if (!ArePlacementCellsValid(def, cell, orientation))
			{
				DebugConsole.LogWarning($"[BuildingLifecycleApplier] Refusing invalid fallback placement for {def.PrefabID} at cell {cell} orientation {orientation}.");
				return null;
			}

			GameObject go = null;
			var prefabConstructable = def.BuildingUnderConstruction != null
				? def.BuildingUnderConstruction.GetComponent<Constructable>()
				: null;
			bool previousReplacement = prefabConstructable != null && prefabConstructable.IsReplacementTile;
			try
			{
				if (prefabConstructable != null)
					prefabConstructable.IsReplacementTile = isReplacement;
				go = def.Instantiate(pos, orientation, tags);
			}
			finally
			{
				if (prefabConstructable != null)
					prefabConstructable.IsReplacementTile = previousReplacement;
			}

			if (go != null)
			{
				var rotatable = go.GetComponent<Rotatable>();
				if (rotatable != null && orientation != Orientation.Neutral)
					rotatable.SetOrientation(orientation);
				if (!string.IsNullOrEmpty(facade) && facade != "DEFAULT_FACADE")
				{
					var facadeComponent = go.GetComponent<BuildingFacade>();
					var facadeResource = Db.GetBuildingFacades().Get(facade);
					if (facadeComponent != null && facadeResource != null)
						facadeComponent.ApplyBuildingFacade(facadeResource);
				}
			}

			return go;
		}

		private static void ApplyCompleteBuilding(BuildingLifecycleRecord record)
		{
			var def = Assets.GetBuildingDef(record.PrefabId);
			if (def == null || !Grid.IsValidCell(record.Cell))
				return;

			var orientation = (Orientation)record.Orientation;
			if (!ArePlacementCellsValid(def, record.Cell, orientation))
			{
				DebugConsole.LogWarning($"[BuildingLifecycleApplier] Ignoring invalid complete building placement {record.PrefabId} at cell {record.Cell} orientation {orientation}.");
				return;
			}

			var tags = ResolveTags(def, record.MaterialTags);
			if (tags == null || tags.Count == 0)
				return;

			float safeTemp = record.Temperature > 1f && !float.IsNaN(record.Temperature) && !float.IsInfinity(record.Temperature)
				? record.Temperature
				: def.Temperature;
			string safeFacade = string.IsNullOrEmpty(record.FacadeId) ? "DEFAULT_FACADE" : record.FacadeId;
			int cell = record.Cell;
			int layerIndex = (int)def.ObjectLayer;

			bool isBridge = def.BuildingComplete.GetComponent<ConduitBridgeBase>()
				|| def.BuildingComplete.GetComponent<WireUtilityNetworkLink>()
				|| def.BuildingComplete.GetComponent<LogicUtilityNetworkLink>()
				|| def.PrefabID == ContactConductivePipeBridgeConfig.ID;

			GameObject existing = Grid.Objects[cell, layerIndex];
			if (existing == null && isBridge)
			{
				bool vertical = orientation == Orientation.R90 || orientation == Orientation.R270;
				int firstToCheck = vertical ? Grid.CellAbove(cell) : Grid.CellLeft(cell);
				int secondToCheck = vertical ? Grid.CellBelow(cell) : Grid.CellRight(cell);
				existing = FindMatchingBridgeConstructable(firstToCheck, layerIndex, record.PrefabId)
					?? FindMatchingBridgeConstructable(secondToCheck, layerIndex, record.PrefabId);
			}

			bool hasReplacementLayer = def.ReplacementLayer != ObjectLayer.NumLayers && def.ReplacementLayer != def.ObjectLayer;
			if (hasReplacementLayer)
			{
				int replLayer = (int)def.ReplacementLayer;
				GameObject replExisting = Grid.Objects[cell, replLayer];
				if (replExisting != null && replExisting.TryGetComponent<Constructable>(out var replConstructable) && replConstructable != null)
				{
					replExisting.DeleteObject();
					Grid.Objects[cell, replLayer] = null;
				}
			}

			if (existing != null)
			{
				if (existing.TryGetComponent<BuildingComplete>(out var existingComplete)
					&& existing.TryGetComponent<KPrefabID>(out var existingKpid)
					&& existingKpid.PrefabTag.Name == record.PrefabId
					&& existingComplete.Orientation == orientation)
				{
					ApplyCompleteMetadata(existing, def, record);
					return;
				}
			}

			bool existingIsConstructable = existing != null && existing.GetComponent<Constructable>() != null;
			bool existingIsComplete = existing != null && existing.GetComponent<BuildingComplete>() != null;
			GameObject replacementCandidate = hasReplacementLayer ? def.GetReplacementCandidate(cell) : null;
			bool candidateIsRealReplacement = replacementCandidate != null
				&& !existingIsConstructable
				&& (!existingIsComplete
					|| (existing != replacementCandidate)
					|| (existing.TryGetComponent<global::Building>(out var existingBuilding)
						&& existingBuilding.Def != def));

			if (candidateIsRealReplacement)
			{
				if (existing != null && existing != replacementCandidate)
				{
					existing.DeleteObject();
					Grid.Objects[cell, layerIndex] = null;
				}

				CompleteReplacement(replacementCandidate, def, tags, safeTemp, safeFacade, orientation, record);
				return;
			}

			if (existing != null)
			{
				existing.DeleteObject();
				Grid.Objects[cell, layerIndex] = null;
			}

			BuildAndFinalize(def, tags, safeTemp, safeFacade, orientation, record);
		}

		private static void CompleteReplacement(
			GameObject replacementCandidate,
			BuildingDef def,
			List<Tag> tags,
			float safeTemp,
			string safeFacade,
			Orientation orientation,
			BuildingLifecycleRecord record)
		{
			bool deferBuild = false;
			System.Action finish = () => BuildAndFinalize(def, tags, safeTemp, safeFacade, orientation, record);

			SimCellOccupier simCellOccupier = replacementCandidate.GetComponent<SimCellOccupier>();
			Conduit conduit = replacementCandidate.GetComponent<Conduit>();
			BuildingComplete replacementComplete = replacementCandidate.GetComponent<BuildingComplete>();

			if (simCellOccupier != null)
			{
				deferBuild = true;
				simCellOccupier.DestroySelf(finish);
			}
			else if (conduit != null)
			{
				conduit.GetFlowManager().MarkForReplacement(record.Cell);
				if (replacementComplete != null)
				{
					deferBuild = true;
					replacementComplete.Subscribe((int)GameHashes.BuildingCompleteDestroyed, destroyed => finish());
				}
			}
			else if (replacementComplete != null)
			{
				deferBuild = true;
				replacementComplete.Subscribe((int)GameHashes.BuildingCompleteDestroyed, destroyed => finish());
			}

			if (replacementCandidate.TryGetComponent<KAnimGraphTileVisualizer>(out var tileVisualizer) && tileVisualizer != null)
				tileVisualizer.skipCleanup = true;

			Constructable.ReplaceCallbackParameters replaceParameters = default;
			replaceParameters.TileLayer = def.TileLayer;
			replaceParameters.Worker = null;
			Boxed<Constructable.ReplaceCallbackParameters> boxed = Boxed<Constructable.ReplaceCallbackParameters>.Get(replaceParameters);
			replacementCandidate.Trigger((int)GameHashes.ObjectReplaced, boxed);
			Boxed<Constructable.ReplaceCallbackParameters>.Release(boxed);
			replacementCandidate.DeleteObject();

			if (!deferBuild)
				finish();
		}

		private static void BuildAndFinalize(
			BuildingDef def,
			List<Tag> tags,
			float safeTemp,
			string safeFacade,
			Orientation orientation,
			BuildingLifecycleRecord record)
		{
			try
			{
				var builtObj = def.Build(
					record.Cell,
					orientation,
					null,
					tags,
					safeTemp,
					safeFacade,
					playsound: false,
					record.CreationTime
				);

				if (builtObj != null)
				{
					ApplySpawnedConnections(builtObj, record);
					ApplyCompleteMetadata(builtObj, def, record);
					RequestEntityStateIfClient(builtObj);
				}

				if (def.TileLayer != ObjectLayer.NumLayers)
					TileVisualizer.RefreshCell(record.Cell, def.TileLayer, def.ReplacementLayer);
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[BuildingLifecycleApplier] Failed to build {record.PrefabId} at cell {record.Cell}: {ex}");
			}
		}

		private static void ApplyCompleteMetadata(GameObject built, BuildingDef def, BuildingLifecycleRecord record)
		{
			if (built == null)
				return;

			if (record.HasPriority)
			{
				var prioritizable = built.GetComponent<Prioritizable>();
				if (prioritizable != null)
					prioritizable.SetMasterPriority(new PrioritySetting((PriorityScreen.PriorityClass)record.PriorityClass, record.PriorityValue));
			}

			var complete = built.GetComponent<BuildingComplete>();
			if (complete != null && complete.creationTime != record.CreationTime)
				complete.SetCreationTime(record.CreationTime);

			var deconstructable = built.GetComponent<Deconstructable>();
			if (deconstructable != null)
			{
				deconstructable.allowDeconstruction = record.AllowDeconstruction;
				if (record.IsMarkedForDeconstruction && !deconstructable.IsMarkedForDeconstruction())
					deconstructable.QueueDeconstruction(false);
				else if (!record.IsMarkedForDeconstruction && deconstructable.IsMarkedForDeconstruction())
					deconstructable.CancelDeconstruction();
			}
		}

		private static void ApplyMetadata(GameObject go, BuildingLifecycleRecord record)
		{
			if (go == null)
				return;

			if (record.HasPriority)
			{
				var prioritizable = go.GetComponent<Prioritizable>();
				if (prioritizable != null)
					prioritizable.SetMasterPriority(new PrioritySetting((PriorityScreen.PriorityClass)record.PriorityClass, record.PriorityValue));
			}

			var deconstructable = go.GetComponent<Deconstructable>();
			if (deconstructable != null)
			{
				deconstructable.allowDeconstruction = record.AllowDeconstruction;
				if (record.IsMarkedForDeconstruction && !deconstructable.IsMarkedForDeconstruction())
					deconstructable.QueueDeconstruction(false);
				else if (!record.IsMarkedForDeconstruction && deconstructable.IsMarkedForDeconstruction())
					deconstructable.CancelDeconstruction();
			}

			var constructable = go.GetComponent<Constructable>();
			if (constructable != null)
			{
				if (record.WorkTimeTotal > 0f && Mathf.Abs(constructable.GetWorkTime() - record.WorkTimeTotal) > 0.001f)
					constructable.SetWorkTime(record.WorkTimeTotal);
				if (record.WorkTimeRemaining >= 0f)
				{
					constructable.WorkTimeRemaining = record.WorkTimeRemaining;
					constructable.ShowProgressBar(record.WorkTimeRemaining > 0f && record.WorkTimeRemaining < constructable.GetWorkTime());
				}
			}

			var complete = go.GetComponent<BuildingComplete>();
			if (complete != null && complete.creationTime != record.CreationTime)
				complete.SetCreationTime(record.CreationTime);
		}

		internal static GameObject HostPlaceBuilding(
			string prefabId,
			int cell,
			Orientation orientation,
			List<string> materialTags,
			string facadeId,
			PrioritySetting priority,
			bool instantBuild)
		{
			if (!Grid.IsValidCell(cell))
				return null;

			var def = Assets.GetBuildingDef(prefabId);
			if (def == null)
			{
				DebugConsole.LogWarning($"[BuildingLifecycleSyncer] Unknown building def: {prefabId}");
				return null;
			}

			if (IsRepeat(def, cell, prefabId))
				return null;

			var selectedElements = ResolveTags(def, materialTags);
			if (selectedElements == null || selectedElements.Count == 0)
				return null;

			string safeFacade = string.IsNullOrEmpty(facadeId) ? "DEFAULT_FACADE" : facadeId;
			Vector3 pos = Grid.CellToPosCBC(cell, Grid.SceneLayer.Building);

			GameObject builtItem = null;
			if (!IsSameDef<BuildingComplete>(Grid.Objects[cell, (int)def.ObjectLayer], def))
			{
				if (instantBuild)
					builtItem = InstantBuildBuilding(def, selectedElements, pos, orientation, safeFacade);
				else
					builtItem = QueueBuild(def, selectedElements, pos, orientation, safeFacade);
			}

			if (builtItem == null && def.ReplacementLayer != ObjectLayer.NumLayers)
			{
				builtItem = HandleReplacementInstant(def, pos, selectedElements, orientation, safeFacade, instantBuild)
					?? HandleReplacementQueued(def, pos, selectedElements, orientation, safeFacade);
			}

			SetPriority(builtItem, priority);
			return builtItem;
		}

		internal static bool HostPlaceUtilityPath(
			string prefabId,
			ulong[] pathChunks,
			List<string> materialTags,
			string facadeId,
			PrioritySetting priority,
			bool instantBuild)
		{
			if (pathChunks == null || pathChunks.Length == 0)
				return false;

			var packet = new UtilityBuildPacket
			{
				PrefabID = prefabId ?? string.Empty,
				FacadeID = facadeId ?? string.Empty,
				PathChunks = pathChunks,
				MaterialTags = materialTags ?? new List<string>(),
				Priority = priority,
				InstantBuild = instantBuild,
			};
			packet.OnDispatched();
			return true;
		}

		internal static bool HostDeconstructCell(int cell)
		{
			if (!Grid.IsValidCell(cell) || DeconstructTool.Instance == null)
				return false;
			DeconstructTool.Instance.DeconstructCell(cell);
			return true;
		}

		internal static bool HostQueueDeconstruct(BuildingLifecycleKey key, out bool changed)
		{
			changed = false;
			if (!TryFindLocalObject(key, out var go) || go == null)
				return false;
			if (!go.TryGetComponent<Deconstructable>(out var deconstructable) || deconstructable == null)
				return false;
			deconstructable.QueueDeconstruction(true);
			changed = true;
			return true;
		}

		internal static bool HostCancelDeconstruct(BuildingLifecycleKey key, out bool changed)
		{
			changed = false;
			if (!TryFindLocalObject(key, out var go) || go == null)
				return false;
			if (!go.TryGetComponent<Deconstructable>(out var deconstructable) || deconstructable == null)
				return false;
			deconstructable.CancelDeconstruction();
			changed = true;
			return true;
		}

		internal static bool HostCancelConstruction(BuildingLifecycleKey key, out bool changed)
		{
			changed = false;
			if (!TryFindLocalObject(key, out var go) || go == null)
				return false;
			if (go.GetComponent<Constructable>() == null)
				return false;
			bool hasCancellable = go.GetComponent<Cancellable>() != null;
			go.Trigger((int)GameHashes.Cancel);
			if (!hasCancellable && go != null)
				go.DeleteObject();
			changed = true;
			return true;
		}

		private static bool IsRepeat(BuildingDef def, int cell, string prefabId)
		{
			if (Time.frameCount != _frame)
			{
				_frame = Time.frameCount;
				_appliedThisFrame.Clear();
			}
			if (!_appliedThisFrame.Add((cell, prefabId, (int)def.ObjectLayer)))
				return true;
			if (IsSameDef<Constructable>(Grid.Objects[cell, (int)def.ObjectLayer], def))
				return true;
			return def.ReplacementLayer != ObjectLayer.NumLayers && IsSameDef<Constructable>(Grid.Objects[cell, (int)def.ReplacementLayer], def);
		}

		private static bool IsSameDef<T>(GameObject go, BuildingDef def) where T : Component
		{
			return go != null && go.TryGetComponent<global::Building>(out var building) && building.Def == def && go.TryGetComponent<T>(out _);
		}

		private static GameObject QueueBuild(BuildingDef def, List<Tag> selectedElements, Vector3 pos, Orientation orientation, string facade)
		{
			GameObject visualizer = def.BuildingPreview != null ? Util.KInstantiate(def.BuildingPreview, pos) : null;
			try
			{
				return def.TryPlace(visualizer, pos, orientation, selectedElements, facade);
			}
			finally
			{
				if (visualizer != null)
					Util.KDestroyGameObject(visualizer);
			}
		}

		private static GameObject HandleReplacementQueued(
			BuildingDef def, Vector3 pos, List<Tag> selectedElements, Orientation orientation, string facade)
		{
			int cell = Grid.PosToCell(pos);
			GameObject replacementCandidate = def.GetReplacementCandidate(cell);
			if (replacementCandidate == null || def.IsReplacementLayerOccupied(cell))
				return null;

			BuildingComplete component = replacementCandidate.GetComponent<BuildingComplete>();
			if (component == null || !component.Def.Replaceable || !def.CanReplace(replacementCandidate))
				return null;

			Tag tag = replacementCandidate.GetComponent<PrimaryElement>().Element.tag;
			if (tag.GetHash() == (int)SimHashes.StableSnow)
				tag = SimHashes.Snow.CreateTag();
			if (component.Def == def && selectedElements[0] == tag)
				return null;

			GameObject visualizer = def.BuildingPreview != null ? Util.KInstantiate(def.BuildingPreview, pos) : null;
			try
			{
				GameObject builtItem = def.TryReplaceTile(visualizer, pos, orientation, selectedElements, facade);
				if (builtItem != null && def.ReplacementLayer != ObjectLayer.NumLayers)
					Grid.Objects[cell, (int)def.ReplacementLayer] = builtItem;
				return builtItem;
			}
			finally
			{
				if (visualizer != null)
					Util.KDestroyGameObject(visualizer);
			}
		}

		private static GameObject InstantBuildBuilding(
			BuildingDef def, List<Tag> selectedElements, Vector3 pos, Orientation orientation, string facade)
		{
			int cell = Grid.PosToCell(pos);
			if (!def.IsValidBuildLocation(null, pos, orientation) || !def.IsValidPlaceLocation(null, pos, orientation, out _))
				return null;

			if (def.ObjectLayer == ObjectLayer.Building)
			{
				def.RunOnArea(cell, orientation, offset_cell =>
				{
					if (Uprootable.CanUproot(Grid.Objects[offset_cell, (int)def.ObjectLayer], out var uprootable))
						uprootable.CompleteWork(null);
				});
			}
			else if (def.ObjectLayer == ObjectLayer.Backwall)
			{
				def.RunOnArea(cell, orientation, offset_cell =>
				{
					if (BackwallManager.HasBackwall(offset_cell))
						SimMessages.Dig(offset_cell, -1, skipEvent: true, backwall: true);
				});
			}

			float temp = Mathf.Min(def.Temperature, ElementLoader.GetMinMeltingPointAmongElements(selectedElements) - 10f);
			return def.Build(cell, orientation, null, selectedElements, temp, facade, playsound: false,
				GameClock.Instance != null ? GameClock.Instance.GetTime() : 0f);
		}

		private static GameObject HandleReplacementInstant(
			BuildingDef def, Vector3 pos, List<Tag> selectedElements, Orientation orientation, string facade, bool instantBuild)
		{
			if (!instantBuild)
				return null;

			int cell = Grid.PosToCell(pos);
			GameObject replacementCandidate = def.GetReplacementCandidate(cell);
			if (replacementCandidate == null || def.IsReplacementLayerOccupied(cell))
				return null;

			BuildingComplete component = replacementCandidate.GetComponent<BuildingComplete>();
			if (component == null || !component.Def.Replaceable || !def.CanReplace(replacementCandidate))
				return null;

			Tag tag = replacementCandidate.GetComponent<PrimaryElement>().Element.tag;
			if (tag.GetHash() == (int)SimHashes.StableSnow)
				tag = SimHashes.Snow.CreateTag();
			if (component.Def == def && selectedElements[0] == tag)
				return null;

			if (!def.IsValidBuildLocation(null, pos, orientation, replace_tile: true)
				|| !def.IsValidPlaceLocation(null, pos, orientation, replace_tile: true, out _))
				return null;

			float temp = Mathf.Min(def.Temperature, ElementLoader.GetMinMeltingPointAmongElements(selectedElements) - 10f);
			return def.Build(cell, orientation, null, selectedElements, temp, facade, playsound: false,
				GameClock.Instance != null ? GameClock.Instance.GetTime() : 0f);
		}

		private static void SetPriority(GameObject gameObject, PrioritySetting priority)
		{
			if (gameObject == null)
				return;
			var prioritizable = gameObject.GetComponent<Prioritizable>();
			prioritizable?.SetMasterPriority(priority);
		}

		private static List<Tag> ResolveTags(BuildingDef def, List<string> rawTags)
		{
			var defaults = def.DefaultElements();
			int requiredCount = def.CraftRecipe?.Ingredients != null && def.CraftRecipe.Ingredients.Count > 0
				? def.CraftRecipe.Ingredients.Count
				: (defaults != null && defaults.Count > 0 ? defaults.Count : 1);

			var tags = new List<Tag>(requiredCount);
			for (int i = 0; i < requiredCount; i++)
			{
				Tag candidate = Tag.Invalid;
				if (rawTags != null && i < rawTags.Count && !string.IsNullOrEmpty(rawTags[i]))
					candidate = TagManager.Create(rawTags[i]);

				bool valid = candidate.IsValid
					&& (ElementLoader.GetElement(candidate) != null || Assets.TryGetPrefab(candidate) != null);
				if (!valid)
				{
					Tag fallback = defaults != null && i < defaults.Count && defaults[i].IsValid
						? defaults[i]
						: (defaults != null && defaults.Count > 0 ? defaults[0] : SimHashes.SandStone.CreateTag());
					candidate = fallback;
				}
				if (candidate.IsValid)
					tags.Add(candidate);
			}
			return tags;
		}

		private static GameObject FindMatchingBridgeConstructable(int checkCell, int layerIndex, string expectedPrefabId)
		{
			if (!Grid.IsValidCell(checkCell))
				return null;

			GameObject candidate = Grid.Objects[checkCell, layerIndex];
			if (candidate == null)
				return null;

			if (candidate.TryGetComponent<Constructable>(out _)
				&& candidate.TryGetComponent<global::Building>(out var building)
				&& building.Def != null
				&& building.Def.PrefabID == expectedPrefabId)
			{
				return candidate;
			}

			return null;
		}

		private static void RequestEntityStateIfClient(GameObject go)
		{
			if (!MultiplayerSession.IsClient || !MultiplayerSession.InActiveSession || go == null)
				return;
			var identity = go.GetComponent<NetworkIdentity>();
			if (identity == null)
				return;
			if (identity.NetId == 0)
				identity.RegisterIdentity();
			if (identity.NetId != 0)
				BuildingLifecycleSyncer.RequestEntityState(identity.NetId);
		}

		private static float SanitizeFloat(float value, float fallback)
		{
			if (float.IsNaN(value) || float.IsInfinity(value))
				return fallback;
			return value;
		}

		private static float SanitizeNonNegative(float value)
		{
			if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f)
				return 0f;
			return value;
		}
	}
}
