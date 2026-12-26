using ONI_Together.Networking.OxySync.Codecs.Building;
using Shared.OxySync.Attributes;
using System;
using TUNING;
using UnityEngine;

namespace ONI_Together.Networking.Rockets
{
	/// <summary>
	/// The interior world of a habitat module. The game makes it when the module's door spawns and gives it the
	/// lowest free world id and the first free place on the grid, which depend on what else that peer holds in
	/// that very frame (an interior that was just taken down still keeps its place for a frame). So the host's
	/// interior is the one: its id and place are SyncVars, and a client makes its interior there, never on its
	/// own (see ClusterManager_CreateRocketInteriorWorld_Patch). Everything inside is addressed by cell.
	/// </summary>
	public partial class RocketSyncer
	{
		private const float InteriorWaitForNew = 5f;
		private const float InteriorRetryInterval = 0.1f;

		// _interiorCount goes up with every interior the host makes for this rocket: a new one can land on the
		// same id and place as the one before, and a client must not take the old numbers for it.
		[SyncVar(Hook = nameof(OnHostState), SendMode = Reliable)]
		private int _interiorWorld = -1, _interiorX, _interiorY, _interiorCount;

		// host
		private WorldContainer capturedInterior;

		// client: the door that asked for an interior and waits for the host's
		private bool interiorAsked, interiorWake;
		private string interiorTemplate;
		private System.Action interiorCallback;
		private float interiorAskedAt;
		private int interiorMadeFor = -1;
		private bool interiorStamping;

		private void CaptureInterior()
		{
			TryGetComponent<WorldContainer>(out var interior);
			if (interior != capturedInterior)
			{
				capturedInterior = interior;
				if (interior != null)
					_interiorCount++;
			}
			if (interior == null)
			{
				_interiorWorld = -1;
				return;
			}
			_interiorWorld = interior.id;
			_interiorX = interior.WorldOffset.x;
			_interiorY = interior.WorldOffset.y;
		}

		/// <summary>A client's door asks for its interior (ClusterManager.CreateRocketInteriorWorld): it comes with the host's numbers.</summary>
		public void ClientAsksInterior(string template, System.Action callback)
		{
			interiorAsked = true;
			interiorTemplate = template;
			interiorCallback = callback;
			interiorAskedAt = Time.unscaledTime;
			interiorWake = true; // looked at in the next Update
			RocketLog.Detail($"client: rocket #{NetId} interior waits for the host's");
		}

		/// <summary>Makes the interior a door waits for, once the host's is known and its place is free here. Null: nothing to wait for.</summary>
		private string FollowInterior()
		{
			if (!interiorAsked)
				return HeldInterior();
			var door = WaitingDoor();
			if (door == null)
			{
				interiorAsked = false; // the module is gone again
				return null;
			}
			if (_interiorWorld < 0)
				return "the host has not made its interior yet";
			// the count of the interior this client had last: the host's new one has not come yet. Not for
			// long, so a client that lost its interior on its own still gets one.
			if (_interiorCount == interiorMadeFor && Time.unscaledTime - interiorAskedAt < InteriorWaitForNew)
				return "the host has not made its new interior yet";
			var size = ROCKETRY.ROCKET_INTERIOR_SIZE;
			var offset = new Vector2I(_interiorX, _interiorY);
			if (!PlaceIsFree(_interiorWorld, offset, size))
				return $"the place of its interior (world {_interiorWorld} at {offset.x},{offset.y}) is still taken here";

			interiorAsked = false;
			interiorMadeFor = _interiorCount;
			var world = MakeInterior(_interiorWorld, offset, size, interiorTemplate, interiorCallback);
			door.targetWorldId = world.id; // what the door does with the world the game returns
			interiorTemplate = null;
			interiorCallback = null;
			RocketLog.Info($"client: rocket #{NetId} interior made where the host's is: world {world.id} at {offset.x},{offset.y}");
			return null;
		}

		private ClustercraftExteriorDoor WaitingDoor()
		{
			foreach (var r in craft.ModuleInterface.ClusterModules)
			{
				var module = r?.Get();
				if (module != null && module.TryGetComponent<ClustercraftExteriorDoor>(out var door) && door.targetWorldId < 0)
					return door;
			}
			return null;
		}

		private bool PlaceIsFree(int worldId, Vector2I offset, Vector2I size)
		{
			if (offset.x < 0 || offset.y < 0 || offset.x + size.x > Grid.WidthInCells || offset.y + size.y > Grid.HeightInCells)
				return false;
			bool Overlaps(Vector2I at, Vector2I its)
				=> offset.x < at.x + its.x && at.x < offset.x + size.x && offset.y < at.y + its.y && at.y < offset.y + size.y;
			foreach (var world in ClusterManager.Instance.WorldContainers)
			{
				if (world != null && (world.id == worldId || Overlaps(world.WorldOffset, world.WorldSize)))
					return false;
			}
			// an interior taken down this frame keeps its place until the next one
			foreach (var pending in ClusterManager.Instance.PendingRocketInteriorDestructions)
			{
				if (Overlaps(pending.position, pending.size))
					return false;
			}
			return !TryGetComponent<WorldContainer>(out _);
		}

		/// <summary>
		/// ClusterManager.CreateRocketInteriorWorld with a given id and place instead of the first free ones
		/// (Grid.GetFreeGridSpace and GetNextWorldId); the rest is that method step by step.
		/// </summary>
		private WorldContainer MakeInterior(int worldId, Vector2I offset, Vector2I size, string template, System.Action callback)
		{
			var gridSize = new Vector2I(Grid.WidthInCells, Math.Max(offset.y + size.y, Grid.HeightInCells));
			SimMessages.SimDataResizeGridAndInitializeVacuumCells(gridSize, size.x, size.y, offset.x, offset.y);
			Game.Instance.roomProber.Refresh();

			gameObject.AddComponent<WorldInventory>();
			var world = gameObject.AddComponent<WorldContainer>();
			world.SetRocketInteriorWorldDetails(worldId, size, offset);
			for (int y = offset.y; y < offset.y + size.y; y++)
			{
				for (int x = offset.x; x < offset.x + size.x; x++)
				{
					int cell = Grid.XYToCell(x, y);
					Grid.WorldIdx[cell] = (byte)worldId;
					Pathfinding.Instance.AddDirtyNavGridCell(cell);
				}
			}
			var modules = craft.ModuleInterface;
			interiorStamping = true; // the template's buildings come some frames later
			world.PlaceInteriorTemplate(template, delegate
			{
				interiorStamping = false;
				callback?.Invoke();
				modules.TriggerEventOnCraftAndRocket(GameHashes.RocketInteriorComplete, null);
			});
			gameObject.AddOrGet<OrbitalMechanics>().CreateOrbitalObject(Db.Get().OrbitalTypeCategories.landed.Id);
			ClusterManager.Instance.BoxingTrigger((int)GameHashes.WorldAdded, world.id);
			return world;
		}

		/// <summary>
		/// The building reconciliation on a client must not build this yet: in an interior that is still being made
		/// (its template brings the same buildings), or where a rocket stands that has left already on the host.
		/// </summary>
		internal static bool BlocksBuilding(BuildingLifecycleRecord record)
		{
			var world = ClusterManager.Instance.GetWorld(record.WorldId);
			if (world == null || (world.TryGetComponent<RocketSyncer>(out var syncer) && syncer.interiorStamping))
				return true;
			var def = Assets.GetBuildingDef(record.PrefabId);
			if (def == null)
				return false;
			bool rocketInTheWay = false;
			def.RunOnArea(record.Cell, (Orientation)record.Orientation, cell =>
			{
				if (!Grid.IsValidCell(cell))
					return;
				var there = Grid.Objects[cell, (int)def.ObjectLayer];
				rocketInTheWay |= there != null && there.GetComponent<RocketModuleCluster>() != null;
			});
			return rocketInTheWay;
		}

		/// <summary>
		/// No door waits. The interior here is the host's current one if it is where the host's is; if it is
		/// elsewhere this client is out of step (the retry warning says so).
		/// </summary>
		private string HeldInterior()
		{
			if (_interiorWorld < 0 || !TryGetComponent<WorldContainer>(out var interior))
				return null;
			if (interior.id == _interiorWorld && interior.WorldOffset.x == _interiorX && interior.WorldOffset.y == _interiorY)
			{
				interiorMadeFor = _interiorCount;
				return null;
			}
			return $"its interior is world {interior.id} at {interior.WorldOffset.x},{interior.WorldOffset.y} here, on the host world {_interiorWorld} at {_interiorX},{_interiorY}";
		}
	}
}
