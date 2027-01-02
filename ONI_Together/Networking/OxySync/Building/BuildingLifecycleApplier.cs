using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Codecs.Building;
using ONI_Together.Networking.Orders;
using ONI_Together.Networking.Packets.Tools.Build;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Building
{
	internal enum HostPlacementResult
	{
		Rejected,
		Applied,
		AcceptedDeferred,
	}

	internal static class BuildingLifecycleApplier
	{
		private struct GridOccupancy
		{
			public BuildingDef Def;
			public int Cell;
			public Orientation Orientation;
		}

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

			var owner = constructable != null ? go.GetComponent<PlanningOrderOwner>() : null;
			if (owner != null && owner.HasOwner)
			{
				result.HasOwner = true;
				result.OwnerId = owner.OwnerId;
				result.OwnerColor = owner.SavedColor;
			}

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

			// Not yet here: a rocket is still in the way or its interior is still being made. The next manifest brings it.
			if (Rockets.RocketSyncer.BlocksBuilding(record))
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

			var occupancy = CaptureGridOccupancy(go);
			if (go.GetComponent<Constructable>() != null)
			{
				// Mirrors the vanilla cancel path (Cancellable.OnCancel + Constructable.OnCancel)
				// without sending commands while the lifecycle apply guard is active.
				bool hasCancellable = go.GetComponent<Cancellable>() != null;
				go.Trigger((int)GameHashes.Cancel);
				if (!hasCancellable && go != null)
					go.DeleteObject();
				ClearGridOccupancy(occupancy, go);
				return;
			}

			go.DeleteObject();
			ClearGridOccupancy(occupancy, go);
		}

		private static GridOccupancy CaptureGridOccupancy(GameObject go)
		{
			var occupancy = default(GridOccupancy);
			if (go == null || !go.TryGetComponent<global::Building>(out var building) || building == null || building.Def == null)
				return occupancy;
			occupancy.Def = building.Def;
			occupancy.Cell = Grid.PosToCell(go);
			occupancy.Orientation = building.Orientation;
			return occupancy;
		}

		private static void ClearGridOccupancy(GridOccupancy occupancy, GameObject go)
		{
			var def = occupancy.Def;
			if (def == null || !Grid.IsValidCell(occupancy.Cell))
				return;

			def.RunOnArea(occupancy.Cell, occupancy.Orientation, cell =>
			{
				if (!Grid.IsValidCell(cell))
					return;
				ClearGridLayer(cell, def.ObjectLayer, go);
				if (def.IsTilePiece)
					ClearGridLayer(cell, def.TileLayer, go);
				if (def.ReplacementLayer != ObjectLayer.NumLayers)
					ClearGridLayer(cell, def.ReplacementLayer, go);
				if (def.EquivalentReplacementLayers != null)
				{
					for (int i = 0; i < def.EquivalentReplacementLayers.Count; i++)
						ClearGridLayer(cell, def.EquivalentReplacementLayers[i], go);
				}
			});
		}

		private static void ClearGridLayer(int cell, ObjectLayer layer, GameObject go)
		{
			int index = (int)layer;
			if (index < 0 || index >= (int)ObjectLayer.NumLayers)
				return;
			if (ReferenceEquals(Grid.Objects[cell, index], go))
				Grid.Objects[cell, index] = null;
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

			// A client-local optimistic ghost exists in the grid before its OnSpawn registers it.
			if (TryAdoptGridObject(record, out _))
				return;

			var tags = ResolveTags(def, record.MaterialTags);
			if (tags == null || tags.Count == 0)
				return;

			if (record.IsReplacement)
				RemoveConflictingReplacementOccupants(def, record.Cell, orientation);

			string facade = string.IsNullOrEmpty(record.FacadeId) ? "DEFAULT_FACADE" : record.FacadeId;
			Vector3 pos = Grid.CellToPosCBC(record.Cell, Grid.SceneLayer.Building);
			GameObject visualizer = def.BuildingPreview != null ? Util.KInstantiate(def.BuildingPreview, pos) : null;
			GameObject go = null;

			try
			{
				if (record.IsReplacement)
				{
					go = def.TryReplaceTile(visualizer, pos, orientation, tags, facade);
				}
				else
				{
					go = def.TryPlace(visualizer, pos, orientation, tags, facade);
				}

				if (go == null && CanSpawnConstructableFallback(def, record, orientation))
					go = InstantiateConstructableFallback(def, pos, orientation, tags, facade, record.IsReplacement);

				if (go != null && record.IsReplacement && def.ReplacementLayer != ObjectLayer.NumLayers)
					Grid.Objects[record.Cell, (int)def.ReplacementLayer] = go;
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

		internal static bool IsConstructableGridOwner(GameObject go)
		{
			if (go == null)
				return false;
			if (!go.TryGetComponent<Constructable>(out var constructable) || constructable == null)
				return true;
			if (!go.TryGetComponent<global::Building>(out var building) || building == null || building.Def == null)
				return true;
			if (!constructable.IsReplacementTile || building.Def.ReplacementLayer == ObjectLayer.NumLayers)
				return true;
			int cell = Grid.PosToCell(go);
			if (!Grid.IsValidCell(cell))
				return false;
			return ReferenceEquals(Grid.Objects[cell, (int)building.Def.ReplacementLayer], go);
		}

		private static bool TryAdoptGridObject(BuildingLifecycleRecord record, out GameObject go)
		{
			go = null;
			if (record == null || !Grid.IsValidCell(record.Cell))
				return false;
			var def = Assets.GetBuildingDef(record.PrefabId);
			if (def == null)
				return false;

			if (TryAdoptCandidate(GetGridObject(record.Cell, record.Key.Layer), record, out go))
				return true;
			if (TryAdoptCandidate(GetGridObject(record.Cell, (int)def.ObjectLayer), record, out go))
				return true;
			if (def.TileLayer != ObjectLayer.NumLayers
				&& TryAdoptCandidate(GetGridObject(record.Cell, (int)def.TileLayer), record, out go))
				return true;
			if (def.ReplacementLayer != ObjectLayer.NumLayers
				&& TryAdoptCandidate(GetGridObject(record.Cell, (int)def.ReplacementLayer), record, out go))
				return true;
			if (def.EquivalentReplacementLayers != null)
			{
				for (int i = 0; i < def.EquivalentReplacementLayers.Count; i++)
				{
					if (TryAdoptCandidate(GetGridObject(record.Cell, (int)def.EquivalentReplacementLayers[i]), record, out go))
						return true;
				}
			}
			return false;
		}

		private static GameObject GetGridObject(int cell, int layer)
		{
			if (!Grid.IsValidCell(cell) || layer < 0 || layer >= (int)ObjectLayer.NumLayers)
				return null;
			return Grid.Objects[cell, layer];
		}

		private static bool TryAdoptCandidate(GameObject candidate, BuildingLifecycleRecord record, out GameObject go)
		{
			go = null;
			if (candidate == null || !candidate.activeInHierarchy)
				return false;
			if (!TryCaptureRecord(candidate, out var local) || local.Key != record.Key)
				return false;
			if (BuildingLifecycleReconciler.NeedsStructuralReplacement(local, record))
				return false;

			RegisterBuildingInternal(candidate, notify: false);
			var pe = candidate.GetComponent<PrimaryElement>();
			if (pe != null && record.Temperature > 0f && !float.IsNaN(record.Temperature) && !float.IsInfinity(record.Temperature))
				pe.Temperature = record.Temperature;
			if (candidate.TryGetComponent<KAnimGraphTileVisualizer>(out var visualizer) && visualizer != null && !visualizer.isSpawned)
				ApplySpawnedConnections(candidate, record);
			ApplyMetadata(candidate, record);
			go = candidate;
			return true;
		}

		private static void RemoveConflictingReplacementOccupants(BuildingDef def, int cell, Orientation orientation)
		{
			if (def == null || def.ReplacementLayer == ObjectLayer.NumLayers || !Grid.IsValidCell(cell))
				return;

			var removed = new HashSet<GameObject>();
			var layers = new List<int> { (int)def.ReplacementLayer };
			if (def.EquivalentReplacementLayers != null)
			{
				for (int i = 0; i < def.EquivalentReplacementLayers.Count; i++)
				{
					int layer = (int)def.EquivalentReplacementLayers[i];
					if (!layers.Contains(layer))
						layers.Add(layer);
				}
			}

			RemoveOccupantsAtCell(cell, layers, removed);
			if (def.PlacementOffsets != null)
			{
				for (int i = 0; i < def.PlacementOffsets.Length; i++)
				{
					var rotated = Rotatable.GetRotatedCellOffset(def.PlacementOffsets[i], orientation);
					int offsetCell = Grid.OffsetCell(cell, rotated);
					if (offsetCell != cell && Grid.IsValidCell(offsetCell))
						RemoveOccupantsAtCell(offsetCell, layers, removed);
				}
			}
		}

		private static void RemoveOccupantsAtCell(int cell, List<int> layers, HashSet<GameObject> removed)
		{
			for (int i = 0; i < layers.Count; i++)
			{
				var occupant = GetGridObject(cell, layers[i]);
				if (occupant == null || !removed.Add(occupant))
					continue;
				var occupancy = CaptureGridOccupancy(occupant);
				RemoveObject(occupant);
				ClearGridOccupancy(occupancy, occupant);
			}
		}

		private static bool CanSpawnConstructableFallback(BuildingDef def, BuildingLifecycleRecord record, Orientation orientation)
		{
			if (def == null || record == null || !Grid.IsValidCell(record.Cell))
				return false;
			Vector3 pos = Grid.CellToPosCBC(record.Cell, def.SceneLayer);
			if (record.IsReplacement)
			{
				if (def.ReplacementLayer == ObjectLayer.NumLayers)
					return false;
				if (IsReplacementLayerOccupiedInArea(def, record.Cell, orientation))
					return false;
				var candidate = def.GetReplacementCandidate(record.Cell);
				if (candidate == null || candidate.GetComponent<BuildingComplete>() == null)
					return false;
				return ValidatePlacement(def, pos, record.Cell, orientation, replaceTile: true);
			}

			if (def.ReplacementLayer != ObjectLayer.NumLayers && IsReplacementLayerOccupiedInArea(def, record.Cell, orientation))
				return false;
			return ValidatePlacement(def, pos, record.Cell, orientation, replaceTile: false);
		}

		private static bool ValidatePlacement(BuildingDef def, Vector3 pos, int cell, Orientation orientation, bool replaceTile)
		{
			GameObject visualizer = def.BuildingPreview != null ? Util.KInstantiate(def.BuildingPreview, pos) : null;
			try
			{
				return def.IsValidBuildLocation(visualizer, pos, orientation, replaceTile)
					&& def.IsValidPlaceLocation(visualizer, cell, orientation, replaceTile, out _);
			}
			finally
			{
				if (visualizer != null)
					Util.KDestroyGameObject(visualizer);
			}
		}

		internal static bool IsReplacementLayerOccupiedInArea(BuildingDef def, int cell, Orientation orientation)
		{
			if (def == null || def.ReplacementLayer == ObjectLayer.NumLayers)
				return false;
			if (Grid.IsValidCell(cell) && def.IsReplacementLayerOccupied(cell))
				return true;
			if (def.PlacementOffsets == null)
				return false;
			for (int i = 0; i < def.PlacementOffsets.Length; i++)
			{
				var rotated = Rotatable.GetRotatedCellOffset(def.PlacementOffsets[i], orientation);
				int offsetCell = Grid.OffsetCell(cell, rotated);
				if (Grid.IsValidCell(offsetCell) && def.IsReplacementLayerOccupied(offsetCell))
					return true;
			}
			return false;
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
				ApplyFacade(go, facade);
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
					var replOccupancy = CaptureGridOccupancy(replExisting);
					replExisting.DeleteObject();
					ClearGridOccupancy(replOccupancy, replExisting);
					Grid.Objects[cell, replLayer] = null;
				}
			}

			if (existing != null && CompleteBuildingMatchesRecord(existing, def, orientation, record))
			{
				ApplyCompleteMetadata(existing, def, record);
				return;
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
					var existingOccupancy = CaptureGridOccupancy(existing);
					existing.DeleteObject();
					ClearGridOccupancy(existingOccupancy, existing);
					Grid.Objects[cell, layerIndex] = null;
				}

				CompleteReplacement(replacementCandidate, def, tags, safeTemp, safeFacade, orientation, record);
				return;
			}

			if (existing != null)
			{
				var existingOccupancy = CaptureGridOccupancy(existing);
				existing.DeleteObject();
				ClearGridOccupancy(existingOccupancy, existing);
				Grid.Objects[cell, layerIndex] = null;
			}

			BuildAndFinalize(def, tags, safeTemp, safeFacade, orientation, record);
		}

		private static bool CompleteBuildingMatchesRecord(GameObject existing, BuildingDef def, Orientation orientation, BuildingLifecycleRecord record)
		{
			if (existing == null || def == null || record == null)
				return false;
			if (!existing.TryGetComponent<BuildingComplete>(out var complete) || complete == null)
				return false;
			if (!existing.TryGetComponent<KPrefabID>(out var kpid) || kpid == null || kpid.PrefabTag.Name != record.PrefabId)
				return false;
			if (complete.Orientation != orientation)
				return false;

			var recordMaterials = record.MaterialTags ?? new List<string>();
			var deconstructable = existing.GetComponent<Deconstructable>();
			if (deconstructable != null && deconstructable.constructionElements != null && deconstructable.constructionElements.Length > 0)
			{
				if (deconstructable.constructionElements.Length != recordMaterials.Count)
					return false;
				for (int i = 0; i < recordMaterials.Count; i++)
				{
					if (!string.Equals(deconstructable.constructionElements[i].ToString(), recordMaterials[i]))
						return false;
				}
				return true;
			}

			if (recordMaterials.Count == 0)
				return true;
			var defaults = def.DefaultElements();
			if (defaults == null || defaults.Count != recordMaterials.Count)
				return false;
			for (int i = 0; i < defaults.Count; i++)
			{
				if (!string.Equals(defaults[i].ToString(), recordMaterials[i]))
					return false;
			}
			return true;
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

		internal static bool ApplyFacade(GameObject go, string facadeId, bool shouldTryAnimate = false)
		{
			if (go == null)
				return false;
			if (!go.TryGetComponent<BuildingFacade>(out var facade) || facade == null)
				return false;
			if (!go.TryGetComponent<global::Building>(out var building) || building == null || building.Def == null)
				return false;

			const string defaultFacade = "DEFAULT_FACADE";
			string requested = string.IsNullOrEmpty(facadeId) ? defaultFacade : facadeId;
			var resource = requested == defaultFacade ? null : Db.GetBuildingFacades().TryGet(requested);
			bool available = resource != null
				&& building.Def.AvailableFacades != null
				&& building.Def.AvailableFacades.Contains(requested);

			if (!available)
			{
				if (facade.IsOriginal || string.Equals(facade.CurrentFacade, defaultFacade))
					return false;
				facade.ApplyDefaultFacade(shouldTryAnimate);
				return true;
			}

			if (string.Equals(facade.CurrentFacade, requested))
				return false;
			facade.ApplyBuildingFacade(resource, shouldTryAnimate);
			return true;
		}

		private static void ApplyCompleteMetadata(GameObject built, BuildingDef def, BuildingLifecycleRecord record)
		{
			if (built == null)
				return;

			ApplyFacade(built, record.FacadeId);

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

			ApplyFacade(go, record.FacadeId);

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

				if (record.HasOwner)
					PlanningOrderOwnership.Attach(go, record.OwnerId, record.OwnerColor, onlyIfMissing: false);
			}

			var complete = go.GetComponent<BuildingComplete>();
			if (complete != null && complete.creationTime != record.CreationTime)
				complete.SetCreationTime(record.CreationTime);
		}

		internal static HostPlacementResult HostPlaceBuilding(
			string prefabId,
			int cell,
			Orientation orientation,
			List<string> materialTags,
			string facadeId,
			PrioritySetting priority,
			bool instantBuild,
			out bool wasReplacement)
		{
			wasReplacement = false;
			if (!Grid.IsValidCell(cell))
				return HostPlacementResult.Rejected;

			var def = Assets.GetBuildingDef(prefabId);
			if (def == null)
			{
				DebugConsole.LogWarning($"[BuildingLifecycleSyncer] Unknown building def: {prefabId}");
				return HostPlacementResult.Rejected;
			}

			if (IsRepeat(def, cell, prefabId, orientation))
				return HostPlacementResult.Rejected;

			var selectedElements = ResolveTags(def, materialTags);
			if (selectedElements == null || selectedElements.Count == 0)
				return HostPlacementResult.Rejected;

			string safeFacade = string.IsNullOrEmpty(facadeId) ? "DEFAULT_FACADE" : facadeId;
			Vector3 pos = Grid.CellToPosCBC(cell, Grid.SceneLayer.Building);

			// Match BuildTool.TryBuild: normal placement first, then the replacement branch.
			GameObject builtItem = instantBuild
				? InstantBuildBuilding(def, selectedElements, pos, orientation, safeFacade)
				: QueueBuild(def, selectedElements, pos, orientation, safeFacade);
			if (builtItem != null)
			{
				SetPriority(builtItem, priority);
				return HostPlacementResult.Applied;
			}

			if (def.ReplacementLayer == ObjectLayer.NumLayers)
				return HostPlacementResult.Rejected;

			if (instantBuild)
			{
				var result = HandleReplacementInstant(def, selectedElements, pos, orientation, safeFacade, cell, priority);
				if (result != HostPlacementResult.Rejected)
					wasReplacement = true;
				return result;
			}

			builtItem = HandleReplacementQueued(def, selectedElements, pos, orientation, safeFacade, cell);
			if (builtItem == null)
				return HostPlacementResult.Rejected;

			SetPriority(builtItem, priority);
			wasReplacement = true;
			return HostPlacementResult.Applied;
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

		private static bool IsRepeat(BuildingDef def, int cell, string prefabId, Orientation orientation)
		{
			if (Time.frameCount != _frame)
			{
				_frame = Time.frameCount;
				_appliedThisFrame.Clear();
			}
			if (!_appliedThisFrame.Add((cell, prefabId, (int)def.ObjectLayer)))
				return true;
			return HasSameDefConstructableInArea(def, cell, orientation);
		}

		private static bool HasSameDefConstructableInArea(BuildingDef def, int cell, Orientation orientation)
		{
			if (def.PlacementOffsets == null || def.PlacementOffsets.Length == 0)
				return HasSameDefConstructableAt(def, cell);
			for (int i = 0; i < def.PlacementOffsets.Length; i++)
			{
				var rotated = Rotatable.GetRotatedCellOffset(def.PlacementOffsets[i], orientation);
				int offsetCell = Grid.OffsetCell(cell, rotated);
				if (Grid.IsValidCell(offsetCell) && HasSameDefConstructableAt(def, offsetCell))
					return true;
			}
			return false;
		}

		private static bool HasSameDefConstructableAt(BuildingDef def, int cell)
		{
			if (IsSameDef<Constructable>(Grid.Objects[cell, (int)def.ObjectLayer], def))
				return true;
			if (def.IsTilePiece && IsSameDef<Constructable>(Grid.Objects[cell, (int)def.TileLayer], def))
				return true;
			if (def.ReplacementLayer != ObjectLayer.NumLayers && IsSameDef<Constructable>(Grid.Objects[cell, (int)def.ReplacementLayer], def))
				return true;
			if (def.EquivalentReplacementLayers != null)
			{
				for (int i = 0; i < def.EquivalentReplacementLayers.Count; i++)
				{
					int layer = (int)def.EquivalentReplacementLayers[i];
					if (layer >= 0 && layer < (int)ObjectLayer.NumLayers && IsSameDef<Constructable>(Grid.Objects[cell, layer], def))
						return true;
				}
			}
			return false;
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

		private static bool TryValidateReplacementCandidate(
			BuildingDef def,
			GameObject replacementCandidate,
			List<Tag> selectedElements,
			out BuildingComplete complete)
		{
			complete = replacementCandidate != null ? replacementCandidate.GetComponent<BuildingComplete>() : null;
			if (complete == null || complete.Def == null || !complete.Def.Replaceable)
				return false;
			if (!def.CanReplace(replacementCandidate))
				return false;
			if (selectedElements == null || selectedElements.Count == 0)
				return false;

			var primaryElement = replacementCandidate.GetComponent<PrimaryElement>();
			if (primaryElement == null || primaryElement.Element == null)
				return false;
			Tag tag = primaryElement.Element.tag;
			if (tag.GetHash() == (int)SimHashes.StableSnow)
				tag = SimHashes.Snow.CreateTag();
			if (complete.Def == def && selectedElements[0] == tag)
				return false;
			return true;
		}

		private static bool ValidateReplacementPlacement(BuildingDef def, Vector3 pos, Orientation orientation)
		{
			return ValidatePlacement(def, pos, Grid.PosToCell(pos), orientation, replaceTile: true);
		}

		private static GameObject HandleReplacementQueued(
			BuildingDef def,
			List<Tag> selectedElements,
			Vector3 pos,
			Orientation orientation,
			string facade,
			int cell)
		{
			if (IsReplacementLayerOccupiedInArea(def, cell, orientation))
				return null;
			GameObject replacementCandidate = def.GetReplacementCandidate(cell);
			if (!TryValidateReplacementCandidate(def, replacementCandidate, selectedElements, out _))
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
			if (!ValidatePlacement(def, pos, cell, orientation, replaceTile: false))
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

		private static HostPlacementResult HandleReplacementInstant(
			BuildingDef def,
			List<Tag> selectedElements,
			Vector3 pos,
			Orientation orientation,
			string facade,
			int cell,
			PrioritySetting priority)
		{
			if (IsReplacementLayerOccupiedInArea(def, cell, orientation))
				return HostPlacementResult.Rejected;

			GameObject replacementCandidate = def.GetReplacementCandidate(cell);
			if (!TryValidateReplacementCandidate(def, replacementCandidate, selectedElements, out _))
				return HostPlacementResult.Rejected;

			if (!ValidateReplacementPlacement(def, pos, orientation))
				return HostPlacementResult.Rejected;

			if (def.PlacementOffsets != null && def.PlacementOffsets.Length > 1)
			{
				def.RunOnArea(cell, orientation, offsetCell =>
				{
					if (offsetCell == cell)
						return;
					var neighbor = def.GetReplacementCandidate(offsetCell);
					if (neighbor == null)
						return;
					var neighborSim = neighbor.GetComponent<SimCellOccupier>();
					if (neighborSim != null)
						neighborSim.DestroySelf(() =>
						{
							if (neighbor != null)
								UnityEngine.Object.Destroy(neighbor);
						});
					else
						UnityEngine.Object.Destroy(neighbor);
				});
			}

			float temp = Mathf.Min(def.Temperature, ElementLoader.GetMinMeltingPointAmongElements(selectedElements) - 10f);
			bool finishStarted = false;
			System.Action finish = () =>
			{
				if (finishStarted)
					return;
				finishStarted = true;
				try
				{
					if (replacementCandidate != null)
						UnityEngine.Object.Destroy(replacementCandidate);
					GameObject builtItem = def.Build(
						cell,
						orientation,
						null,
						selectedElements,
						temp,
						facade,
						playsound: false,
						GameClock.Instance != null ? GameClock.Instance.GetTime() : 0f);
					SetPriority(builtItem, priority);
				}
				catch (Exception ex)
				{
					DebugConsole.LogError($"[BuildingLifecycleApplier] Instant replacement {def.PrefabID} at cell {cell} failed: {ex}");
				}
			};

			var simCellOccupier = replacementCandidate.GetComponent<SimCellOccupier>();
			if (simCellOccupier == null)
			{
				finish();
				return HostPlacementResult.Applied;
			}

			// SimCellOccupier.DestroySelf invokes finish synchronously unless the element
			// replacement goes through the sim callback.
			simCellOccupier.DestroySelf(finish);
			return finishStarted ? HostPlacementResult.Applied : HostPlacementResult.AcceptedDeferred;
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
