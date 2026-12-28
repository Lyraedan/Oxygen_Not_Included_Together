using ONI_Together.Networking.Components;
using ONI_Together.Patches.World.Buildings;
using Shared.Helpers;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ONI_Together.Networking.Rockets
{
	public enum RocketModuleOpKind
	{
		NewRocket = 1, // LaunchPad.AddBaseModule
		AddModule = 2, // ReorderableBuilding.AddModule
		Convert = 3,   // ReorderableBuilding.ConvertModule
		SwapUp = 4,    // ReorderableBuilding.SwapWithAbove
		SwapDown = 5,  // ReorderableBuilding.SwapWithBelow
	}

	/// <summary>What a player orders on a standing module or on a module's ghost.</summary>
	public enum RocketModuleOrder
	{
		Deconstruct = 1,
		CancelDeconstruct = 2,
		CancelBuild = 3,
	}

	/// <summary>A module the host's dupes finished from its ghost.</summary>
	public class RocketModuleBuilt
	{
		public int Cell, NetId;
		public string Def, GroupId, Facade;
		public string[] Materials;
		public float Temperature;
	}

	/// <summary>One rocket side-screen operation, as the host ran it.</summary>
	public class RocketModuleOp
	{
		public RocketModuleOpKind Kind;
		/// <summary>NewRocket: the launch pad; the other kinds: the module the method was called on.</summary>
		public int TargetNetId;
		/// <summary>NewRocket, AddModule, Convert: BuildingDef.PrefabID of the new module.</summary>
		public string Def = "";
		public string[] Materials = new string[0];
		/// <summary>The host built the module at once (sandbox or debug instant build) instead of placing a ghost.</summary>
		public bool Instant;
		/// <summary>NetId of the new ghost (or module) on the host.</summary>
		public int NewNetId;
		/// <summary>NewRocket: the new rocket's NetId and name on the host (Init gives each peer a random name).</summary>
		public int CraftNetId;
		public string CraftName = "";
		/// <summary>Crew group id of a finished habitat module (the game builds it from the module's InstanceID, which differs per peer).</summary>
		public string GroupId = "";

		public override string ToString()
		{
			string s = $"{Kind} on #{TargetNetId}";
			if (!string.IsNullOrEmpty(Def))
				s += $" def={Def} [{string.Join(",", Materials ?? new string[0])}] {(Instant ? "instant" : "ghost")} new#{NewNetId}";
			if (Kind == RocketModuleOpKind.NewRocket)
				s += $" rocket#{CraftNetId} '{CraftName}'";
			return s;
		}
	}

	/// <summary>
	/// Rocket side-screen operations: new rocket, add, convert and swap modules. The game never tells a
	/// client about them (they are not build-tool orders), so a client had no ghost and no rocket.
	/// The host runs them as the game does and sends each one to the clients, which run the same game
	/// method with the host's NetIds. On a client these methods only run while it replays the host
	/// (<see cref="Replaying"/>); a client's own side-screen click becomes a request to the host.
	/// </summary>
	internal static class RocketModuleOps
	{
		/// <summary>True while this client runs an operation the host sent.</summary>
		public static bool Replaying { get; private set; }

		/// <summary>Prefix gate for the game's rocket methods: false on a client unless it replays the host.</summary>
		public static bool MayRun(string method)
		{
			if (!MultiplayerSession.IsClient || Replaying)
				return true;
			RocketLog.Info($"client: {method} skipped here, the host runs rocket module operations");
			return false;
		}

		// ------------------------------------------------------------------ host

		/// <summary>Postfix of LaunchPad.AddBaseModule.</summary>
		public static void OnHostNewRocket(LaunchPad pad, BuildingDef def, IList<Tag> elements, GameObject result)
		{
			if (!MultiplayerSession.IsHostInSession || result == null || !pad.TryGetComponent<LaunchPadSyncer>(out var padSyncer))
				return;
			var craft = result.GetComponent<RocketModuleCluster>().CraftInterface;
			var op = new RocketModuleOp
			{
				Kind = RocketModuleOpKind.NewRocket,
				TargetNetId = pad.GetNetId(),
				Def = def.PrefabID,
				Materials = Names(elements),
				Instant = IsInstant(result),
				NewNetId = NetIdentityHelper.AddNetId(result),
				CraftNetId = NetIdentityHelper.AddNetId(craft.gameObject),
				CraftName = craft.GetComponent<Clustercraft>().Name,
				GroupId = HostGroupId(result),
			};
			RocketSyncer.SpawnNow(craft);
			padSyncer.SendNewRocket(op);
		}

		/// <summary>
		/// Postfix of ReorderableBuilding.AddModule and ConvertModule; <paramref name="targetNetId"/> was read
		/// before the call.
		/// </summary>
		public static void OnHostModuleOp(RocketModuleOpKind kind, ReorderableBuilding target, int targetNetId, BuildingDef def, IList<Tag> materials, GameObject result)
		{
			var syncer = RocketSyncer.Of(target);
			if (!MultiplayerSession.IsHostInSession || targetNetId == 0 || syncer == null)
				return;
			if (result == null)
			{
				// an instant habitat-to-habitat change returns nothing: the game builds the new module once the old
				// interior is gone (InstantBuildModuleAfterInteriorDestroyed); clients start the same change. A change the
				// placement check refused returns nothing too, and leaves the old module standing
				if (kind == RocketModuleOpKind.Convert && HostBuildsInstantly()
					&& def.BuildingComplete.GetComponent<ClustercraftExteriorDoor>() != null && target.GetComponent<ClustercraftExteriorDoor>() != null
					&& target.TryGetComponent<Deconstructable>(out var old) && old.HasBeenDestroyed)
				{
					syncer.SendModuleOp(new RocketModuleOp { Kind = kind, TargetNetId = targetNetId, Def = def.PrefabID, Materials = Names(materials), Instant = true });
					// that module is built outside OnNewConstruction, so its NetId and crew group follow once it is there
					CoroutineRunner.RunOne(SendWhenBuilt(syncer, Grid.PosToCell(target), def.PrefabID));
				}
				return;
			}
			syncer.SendModuleOp(new RocketModuleOp
			{
				Kind = kind,
				TargetNetId = targetNetId,
				Def = def.PrefabID,
				Materials = Names(materials),
				Instant = IsInstant(result),
				NewNetId = NetIdentityHelper.AddNetId(result),
				GroupId = HostGroupId(result),
			});
		}

		/// <summary>Postfix of ReorderableBuilding.SwapWithAbove: sent only when the module really moved.</summary>
		public static void OnHostSwap(ReorderableBuilding module, int targetNetId, int cellBefore)
		{
			if (!MultiplayerSession.IsHostInSession || targetNetId == 0 || Grid.PosToCell(module) == cellBefore)
				return;
			RocketSyncer.Of(module)?.SendModuleOp(new RocketModuleOp { Kind = RocketModuleOpKind.SwapUp, TargetNetId = targetNetId });
		}

		/// <summary>
		/// A module finished from its ghost (RocketModuleCluster.OnNewConstruction): clients build it from theirs.
		/// </summary>
		public static void OnHostModuleBuilt(RocketModuleCluster module)
		{
			if (!MultiplayerSession.IsHostInSession || !module.TryGetComponent<Building>(out var building))
				return;
			RocketSyncer.Of(module)?.SendModuleBuilt(Grid.PosToCell(module), building.Def.PrefabID, NetIdentityHelper.AddNetId(module.gameObject), HostGroupId(module.gameObject),
				Names(module.GetComponent<Deconstructable>().constructionElements), module.GetComponent<PrimaryElement>().Temperature, module.GetComponent<BuildingFacade>().CurrentFacade ?? "");
		}

		/// <summary>A standing module goes, for any reason. One in space is part of its rocket's flight, not sent here.</summary>
		public static void OnHostModuleRemoved(KMonoBehaviour module)
		{
			if (MultiplayerSession.IsHostInSession && Grid.IsValidCell(Grid.PosToCell(module)))
				RocketSyncer.Of(module)?.SendModuleRemoved(module.GetNetId());
		}

		/// <summary>
		/// The game took an order on a module. On a client only the player's own goes to the host: not one the host
		/// sent or one a replayed rocket change made.
		/// </summary>
		public static void OnModuleOrder(KMonoBehaviour module, RocketModuleOrder order)
		{
			if (!MultiplayerSession.InActiveSession)
				return;
			if (MultiplayerSession.IsClient && (applyingOrder || Replaying || RocketFlight.Applying))
				return;
			RocketSyncer.Of(module)?.SendModuleOrder(module.GetNetId(), order);
		}

		private static bool applyingOrder;

		/// <summary>On the host: a client's order, run like the host's own click. On a client: the host's.</summary>
		public static void ApplyModuleOrder(int netId, RocketModuleOrder order)
		{
			if (!TryGetModule(netId, out var module))
				return; // gone here already
			applyingOrder = true;
			try
			{
				if (order == RocketModuleOrder.CancelBuild)
				{
					if (module.GetComponent<Constructable>() != null)
						module.Trigger((int)GameHashes.Cancel);
				}
				else if (module.TryGetComponent<Deconstructable>(out var deconstructable))
				{
					if (order == RocketModuleOrder.CancelDeconstruct)
						deconstructable.CancelDeconstruction();
					else if (MultiplayerSession.IsClient)
						deconstructable.QueueDeconstruction(false);
					else if (deconstructable.allowDeconstruction) // the rocket may have launched since the click
						deconstructable.QueueDeconstruction(true);
				}
			}
			finally
			{
				applyingOrder = false;
			}
		}

		private static bool TryGetModule(int netId, out GameObject module)
		{
			module = null;
			return netId != 0 && NetworkIdentityRegistry.Exists(netId) && NetworkIdentityRegistry.TryGetGameObject(netId, out module)
				&& module.GetComponent<RocketModuleCluster>() != null;
		}

		/// <summary>Host: waits for the module of an instant habitat change, then sends its NetId and crew group.</summary>
		private static System.Collections.IEnumerator SendWhenBuilt(RocketSyncer syncer, int cell, string prefabId)
		{
			for (int frame = 0; frame < 60 && syncer != null; frame++)
			{
				yield return null;
				var module = syncer != null ? FindModule(syncer.GetComponent<CraftModuleInterface>(), cell, prefabId) : null;
				if (module != null)
				{
					OnHostModuleBuilt(module);
					yield break;
				}
			}
			RocketLog.Warn($"host: the {prefabId} of an instant change at cell {cell} did not appear, its NetId and crew group were not sent");
		}

		/// <summary>The finished module of this rocket at <paramref name="cell"/>, or null.</summary>
		private static RocketModuleCluster FindModule(CraftModuleInterface rocket, int cell, string prefabId)
		{
			foreach (var r in rocket.ClusterModules)
			{
				var m = r?.Get();
				if (m != null && Grid.PosToCell(m) == cell && m.PrefabID().Name == prefabId && m.GetComponent<BuildingComplete>() != null)
					return m;
			}
			return null;
		}

		/// <summary>The ghost of <paramref name="def"/> in this rocket at <paramref name="cell"/>, or null.</summary>
		private static RocketModuleCluster FindGhost(CraftModuleInterface rocket, int cell, BuildingDef def)
		{
			foreach (var r in rocket.ClusterModules)
			{
				var m = r?.Get();
				if (m != null && Grid.PosToCell(m) == cell && m.GetComponent<Constructable>() != null && m.GetComponent<Building>().Def == def)
					return m;
			}
			return null;
		}

		/// <summary>A client asked for an operation from its side screen; run it like the host's own click.</summary>
		public static void RunRequestOnHost(RocketModuleOpKind kind, GameObject target, string defId, string[] materials, string facade)
		{
			int targetNetId = NetIdentityHelper.GetNetId(target);
			RocketLog.Info($"host: a client asks {kind} on #{targetNetId} def={defId}");
			var def = string.IsNullOrEmpty(defId) ? null : Assets.GetBuildingDef(defId);
			var mats = Tags(materials);
			if (def != null && (kind == RocketModuleOpKind.NewRocket || kind == RocketModuleOpKind.AddModule || kind == RocketModuleOpKind.Convert)
				&& !AllowedOnHost(kind, target, def, out string why))
			{
				RocketLog.Info($"host: {kind} {def.PrefabID} on #{targetNetId} is not allowed here ({why}), request dropped");
				return;
			}
			GameObject made = null;
			try
			{
				switch (kind)
				{
					case RocketModuleOpKind.NewRocket:
					{
						var pad = target.GetComponent<LaunchPad>();
						if (pad == null || def == null)
							break;
						if (pad.LandedRocket != null)
						{
							RocketLog.Warn($"host: pad #{targetNetId} already holds a rocket, new rocket request dropped");
							break;
						}
						made = pad.AddBaseModule(def, mats); // the postfix sends the operation to every client, the requester too
						break;
					}
					case RocketModuleOpKind.AddModule:
						if (def != null) made = target.GetComponent<ReorderableBuilding>()?.AddModule(def, mats);
						break;
					case RocketModuleOpKind.Convert:
						if (def != null) made = target.GetComponent<ReorderableBuilding>()?.ConvertModule(def, mats);
						break;
					case RocketModuleOpKind.SwapUp:
					{
						var rb = target.GetComponent<ReorderableBuilding>();
						if (rb != null && rb.CanSwapUp(true)) rb.SwapWithAbove(false);
						else RocketLog.Info($"host: SwapUp on #{targetNetId} is not allowed here, request dropped");
						break;
					}
					case RocketModuleOpKind.SwapDown:
					{
						// SwapWithBelow is the module below's SwapWithAbove (and would select a module on the host's screen)
						var rb = target.GetComponent<ReorderableBuilding>();
						if (rb != null && rb.CanSwapDown(true)) Below(rb)?.SwapWithAbove(false);
						else RocketLog.Info($"host: SwapDown on #{targetNetId} is not allowed here, request dropped");
						break;
					}
				}
				// the facade the client picked, as the side screen applies it after the order (a ghost passes it on
				// to the finished module, which OnHostModuleBuilt then sends)
				if (made != null && !string.IsNullOrEmpty(facade) && facade != "DEFAULT_FACADE")
				{
					var resource = Db.GetBuildingFacades().TryGet(facade);
					if (resource != null && made.TryGetComponent<BuildingFacade>(out var buildingFacade))
						buildingFacade.ApplyBuildingFacade(resource);
				}
			}
			catch (Exception e)
			{
				RocketLog.Warn($"host: {kind} request on #{targetNetId} failed: {e}");
			}
		}

		/// <summary>
		/// The checks the module screen makes before its build button works (SelectModuleSideScreen.TestBuildable,
		/// and ReorderableBuilding.CanChangeModule for a change), made again on the host: the client's screen showed
		/// its own state, and the host's may have changed since (another player's module, a launch).
		/// </summary>
		private static bool AllowedOnHost(RocketModuleOpKind kind, GameObject target, BuildingDef def, out string why)
		{
			why = null;
			var added = def.BuildingComplete != null ? def.BuildingComplete.GetComponent<ReorderableBuilding>() : null;
			if (added == null)
			{
				why = "not a rocket module";
				return false;
			}
			var context = SelectModuleCondition.SelectionContext.AddModuleAbove;
			if (kind != RocketModuleOpKind.NewRocket)
			{
				var module = target.GetComponent<ReorderableBuilding>();
				if (module == null)
				{
					why = "the target is not a rocket module";
					return false;
				}
				if (!module.CanChangeModule())
				{
					why = "its rocket is not on the ground";
					return false;
				}
				if (kind == RocketModuleOpKind.Convert)
				{
					context = SelectModuleCondition.SelectionContext.ReplaceModule;
					if (target.TryGetComponent<Building>(out var building) && building.Def == def)
					{
						why = "it is that module already";
						return false;
					}
				}
				else
				{
					var own = Assets.GetPrefab(target.PrefabID());
					var ownConditions = own != null && own.TryGetComponent<ReorderableBuilding>(out var ownModule) ? ownModule.buildConditions : null;
					if ((ownConditions != null && ownConditions.Exists(c => c is TopOnly)) || added.buildConditions.Exists(c => c is EngineOnBottom))
						context = SelectModuleCondition.SelectionContext.AddModuleBelow;
					if (context == SelectModuleCondition.SelectionContext.AddModuleBelow)
					{
						if (!module.CanMoveVertically(def.HeightInCells))
						{
							why = "no room to move the modules up";
							return false;
						}
					}
					else if (target.TryGetComponent<BuildingAttachPoint>(out var attach) && attach.points.Length > 0)
					{
						var above = attach.points[0].attachedBuilding;
						if (above != null && above.HasTag(GameTags.RocketModule) && !above.GetComponent<ReorderableBuilding>().CanMoveVertically(def.HeightInCells))
						{
							why = "no room to move the modules above up";
							return false;
						}
					}
				}
			}
			bool relaxed = DebugHandler.InstantBuildMode || Game.Instance.SandboxModeActive;
			foreach (var condition in added.buildConditions)
			{
				if (condition.IgnoreInSanboxMode() && relaxed)
					continue;
				if (!condition.EvaluateCondition(target, def, context))
				{
					why = condition.GetType().Name;
					return false;
				}
			}
			return true;
		}

		private static ReorderableBuilding Below(ReorderableBuilding module)
		{
			var attachedTo = module != null && module.TryGetComponent<AttachableBuilding>(out var ab) ? ab.GetAttachedTo() : null;
			return attachedTo != null ? attachedTo.GetComponent<ReorderableBuilding>() : null;
		}

		private static bool HostBuildsInstantly()
		{
			var sandbox = SandboxToolParameterMenu.instance != null ? SandboxToolParameterMenu.instance.settings : null;
			return DebugHandler.InstantBuildMode || (Game.Instance.SandboxModeActive && sandbox != null && sandbox.InstantBuild);
		}

		// ------------------------------------------------------------------ client

		public static void ApplyOnClient(RocketModuleOp op, GameObject target)
		{
			RocketLog.Info($"client applies {op}");
			var def = string.IsNullOrEmpty(op.Def) ? null : Assets.GetBuildingDef(op.Def);
			if (def == null && (op.Kind == RocketModuleOpKind.NewRocket || op.Kind == RocketModuleOpKind.AddModule || op.Kind == RocketModuleOpKind.Convert))
			{
				RocketLog.Warn($"client: unknown building def '{op.Def}', {op.Kind} skipped");
				return;
			}

			GameObject result = null;
			bool instantBefore = DebugHandler.InstantBuildMode;
			var sandbox = SandboxToolParameterMenu.instance != null ? SandboxToolParameterMenu.instance.settings : null;
			bool sandboxInstantBefore = sandbox != null && sandbox.InstantBuild;
			bool sandboxModeBefore = Game.Instance.sandboxModeActive;
			Replaying = true;
			try
			{
				// build the way the host did: at once, or as a ghost the dupes build (each peer has its own instant-build
				// flags; LaunchPad.AddBaseModule builds at once whenever sandbox mode is on, so that flag goes too)
				DebugHandler.InstantBuildMode = op.Instant;
				if (!op.Instant)
				{
					if (sandbox != null)
						sandbox.InstantBuild = false;
					Game.Instance.sandboxModeActive = false; // the field: the property refreshes the build menus
				}

				var mats = Tags(op.Materials);
				switch (op.Kind)
				{
					case RocketModuleOpKind.NewRocket:
						if (target.TryGetComponent<LaunchPad>(out var pad))
						{
							RocketSyncer.LeavePad(pad);
							result = pad.AddBaseModule(def, mats);
						}
						break;
					case RocketModuleOpKind.AddModule:
						result = target.GetComponent<ReorderableBuilding>()?.AddModule(def, mats);
						break;
					case RocketModuleOpKind.Convert:
						result = target.GetComponent<ReorderableBuilding>()?.ConvertModule(def, mats);
						break;
					case RocketModuleOpKind.SwapUp:
						target.GetComponent<ReorderableBuilding>()?.SwapWithAbove(false);
						break;
				}
			}
			catch (Exception e)
			{
				RocketLog.Warn($"client: {op} threw: {e}");
			}
			finally
			{
				DebugHandler.InstantBuildMode = instantBefore;
				if (sandbox != null)
					sandbox.InstantBuild = sandboxInstantBefore;
				Game.Instance.sandboxModeActive = sandboxModeBefore;
				Replaying = false;
			}

			if (op.Kind == RocketModuleOpKind.SwapUp)
			{
				RocketLog.Detail($"client: {op.Kind} done, module now {RocketLog.Describe(target)}");
				return;
			}
			if (result == null)
			{
				if (op.Kind == RocketModuleOpKind.Convert && op.NewNetId == 0)
					RocketLog.Info($"client: {op.Kind} on #{op.TargetNetId}: the new module follows once the old interior is gone, as on the host");
				else
					RocketLog.Warn($"client: {op} made nothing here (the host made {op.NewNetId})");
				return;
			}

			if (op.NewNetId != 0)
				result.AddOrGet<NetworkIdentity>().OverrideNetId(op.NewNetId);
			ApplyGroupId(result, op.GroupId);

			if (op.Kind == RocketModuleOpKind.NewRocket)
			{
				var craft = result.GetComponent<RocketModuleCluster>()?.CraftInterface;
				if (craft == null)
				{
					RocketLog.Warn($"client: new rocket module {RocketLog.Describe(result)} has no rocket");
				}
				else
				{
					if (op.CraftNetId != 0)
						craft.gameObject.AddOrGet<NetworkIdentity>().OverrideNetId(op.CraftNetId);
					RocketSyncer.SpawnNow(craft);
					if (!string.IsNullOrEmpty(op.CraftName) && craft.TryGetComponent<UserNameable>(out var nameable))
						UserNameablePatch.ApplyPacketName(nameable, op.CraftName);
				}
			}
			RocketLog.Detail($"client: {op.Kind} made {RocketLog.Describe(result)}");
		}

		/// <summary>The host's finished module: built here from its ghost, with the host's NetId and crew group.</summary>
		public static void ApplyModuleBuilt(Clustercraft craft, RocketModuleBuilt built)
		{
			if (!TryApplyModuleBuilt(craft, built))
				CoroutineRunner.RunOne(ApplyModuleBuiltWhenThere(craft, built));
		}

		// this client's own instant habitat change builds the module a few frames later
		private static System.Collections.IEnumerator ApplyModuleBuiltWhenThere(Clustercraft craft, RocketModuleBuilt built)
		{
			float giveUpAt = Time.unscaledTime + 5f;
			while (Time.unscaledTime < giveUpAt && craft != null)
			{
				yield return null;
				if (craft != null && TryApplyModuleBuilt(craft, built))
					yield break;
			}
			// no ghost here: the host's came from a change of material (Reconstructable), which sends none
			if (craft == null || !TryApplyModuleBuilt(craft, built, needsGhost: false))
				RocketLog.Warn($"client: finished module {built.Def} #{built.NetId} at cell {built.Cell} could not be built here");
		}

		private static bool TryApplyModuleBuilt(Clustercraft craft, RocketModuleBuilt built, bool needsGhost = true)
		{
			var m = FindModule(craft.ModuleInterface, built.Cell, built.Def) ?? BuildModule(craft.ModuleInterface, built, needsGhost);
			if (m == null)
				return false;
			var identity = m.gameObject.AddOrGet<NetworkIdentity>();
			if (identity.NetId != built.NetId)
			{
				RocketLog.Detail($"client: module {RocketLog.Describe(m.gameObject)} takes the host's NetId {built.NetId}");
				identity.OverrideNetId(built.NetId);
			}
			ApplyGroupId(m.gameObject, built.GroupId);
			return true;
		}

		private static RocketModuleCluster BuildModule(CraftModuleInterface rocket, RocketModuleBuilt built, bool needsGhost)
		{
			var def = Assets.GetBuildingDef(built.Def);
			if (def == null)
				return null;
			var ghost = FindGhost(rocket, built.Cell, def);
			if (ghost != null)
			{
				ghost.gameObject.DeleteObject();
				Grid.Objects[built.Cell, (int)def.ObjectLayer] = null;
			}
			else if (needsGhost || Grid.Objects[built.Cell, (int)def.ObjectLayer] != null)
			{
				return null;
			}
			var module = def.Build(built.Cell, Orientation.Neutral, null, Tags(built.Materials), built.Temperature,
				string.IsNullOrEmpty(built.Facade) ? "DEFAULT_FACADE" : built.Facade, playsound: false, GameClock.Instance.GetTime()).GetComponent<RocketModuleCluster>();
			// it joins the ghost's rocket before it spawns, as in Constructable.FinishConstruction
			rocket.AddModule(module);
			return module;
		}

		/// <summary>The module is gone on the host. Its drops come from there: marked as destroyed, the game's own
		/// module cleanup (ReorderableBuilding.RemoveModule) drops nothing here.</summary>
		public static void ApplyModuleRemoved(int netId)
		{
			if (!TryGetModule(netId, out var module))
				return;
			if (module.TryGetComponent<Deconstructable>(out var deconstructable))
			{
				if (deconstructable.HasBeenDestroyed)
					return;
				deconstructable.destroyed = true;
			}
			module.DeleteObject();
		}

		/// <summary>The rocket side screen on a client: the same build order, sent to the host.</summary>
		public static void RequestFromSideScreen(SelectModuleSideScreen screen)
		{
			var def = screen.selectedModuleDef;
			if (def == null)
				return;
			var mats = Names(screen.materialSelectionPanel != null ? screen.materialSelectionPanel.GetSelectedElementAsList : null);
			string facade = screen.facadeSelectionPanel != null ? screen.facadeSelectionPanel.SelectedFacade ?? "" : "";
			if (screen.module != null)
			{
				var kind = screen.addingNewModule ? RocketModuleOpKind.AddModule : RocketModuleOpKind.Convert;
				RocketLog.Info($"client asks the host: {kind} on {RocketLog.Describe(screen.module.gameObject)} def={def.PrefabID} [{string.Join(",", mats)}] facade={facade}");
				RocketSyncer.Of(screen.module)?.RequestModuleOp(kind, screen.module.GetNetId(), def.PrefabID, mats, facade);
			}
			else if (screen.launchPad != null && screen.launchPad.TryGetComponent<LaunchPadSyncer>(out var padSyncer))
			{
				RocketLog.Info($"client asks the host: new rocket on {RocketLog.Describe(screen.launchPad.gameObject)} def={def.PrefabID} [{string.Join(",", mats)}] facade={facade}");
				padSyncer.RequestNewRocket(def.PrefabID, mats, facade);
			}
		}

		public static void RequestSwap(ReorderableBuilding module, bool up)
		{
			var kind = up ? RocketModuleOpKind.SwapUp : RocketModuleOpKind.SwapDown;
			RocketLog.Info($"client asks the host: {kind} on {RocketLog.Describe(module.gameObject)}");
			RocketSyncer.Of(module)?.RequestModuleOp(kind, module.GetNetId(), "", new string[0], "");
		}

		// ------------------------------------------------------------------ helpers

		private static bool IsInstant(GameObject result) => result.GetComponent<Constructable>() == null;

		/// <summary>
		/// The crew group id a habitat module has on the host. The game builds it from the module's InstanceID,
		/// which differs per peer for a module made during play, so clients take the host's.
		/// </summary>
		private static string HostGroupId(GameObject module)
		{
			if (module == null || !module.TryGetComponent<AssignmentGroupController>(out var agc) || !agc.generateGroupOnStart)
				return "";
			if (string.IsNullOrEmpty(agc.AssignmentGroupID))
				agc.GetMembers(); // a module that has not spawned yet: the game makes its id and group on first use
			return agc.AssignmentGroupID;
		}

		/// <summary>The module takes the host's crew group id before it spawns (the game creates the group in OnSpawn).</summary>
		private static void ApplyGroupId(GameObject module, string groupId)
		{
			if (string.IsNullOrEmpty(groupId) || module == null || !module.TryGetComponent<AssignmentGroupController>(out var agc))
				return;
			if (agc.AssignmentGroupID == groupId)
				return;
			if (agc.isSpawned)
			{
				// the module spawned before the host's id came: its own group is new and empty, so it is renamed
				var am = Game.Instance.assignmentManager;
				string own = agc.AssignmentGroupID;
				if (!string.IsNullOrEmpty(own) && am.assignment_groups.TryGetValue(own, out var ownGroup) && ownGroup != null && ownGroup.GetMembers().Count > 0)
				{
					RocketLog.Warn($"client: {RocketLog.Describe(module)} already has crew group '{own}' with members, the host's is '{groupId}'");
					return;
				}
				if (!string.IsNullOrEmpty(own))
					am.RemoveAssignmentGroup(own);
				agc._assignmentGroupID = groupId;
				var group = am.TryCreateAssignmentGroup(groupId, new IAssignableIdentity[0], module.GetProperName());
				// what the game did with the old group in OnSpawn and when the interior was paired
				if (module.TryGetComponent<Ownable>(out var ownable))
					ownable.Assign(group);
				if (module.TryGetComponent<ClustercraftExteriorDoor>(out var door) && door.GetInteriorDoor() != null)
					door.GetInteriorDoor().GetComponent<AssignmentGroupController>().SetGroupID(groupId);
				RocketLog.Info($"client: {RocketLog.Describe(module)} crew group '{own}' renamed to the host's '{groupId}'");
				return;
			}
			agc._assignmentGroupID = groupId;
			RocketLog.Detail($"client: {RocketLog.Describe(module)} takes the host's crew group '{groupId}'");
		}

		private static string[] Names(IList<Tag> tags) => tags == null ? new string[0] : tags.Select(t => t.Name).ToArray();

		private static List<Tag> Tags(string[] names) => names == null ? new List<Tag>() : names.Select(n => new Tag(n)).ToList();
	}
}
