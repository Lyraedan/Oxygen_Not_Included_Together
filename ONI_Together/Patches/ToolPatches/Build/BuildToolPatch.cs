using ONI_Together.Networking.OxySync.Building;
using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using System;
using System.Collections.Generic;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.ToolPatches.Build
{
	[HarmonyPatch(typeof(BuildTool), nameof(BuildTool.TryBuild))]
	public static class BuildToolPatch
	{
		public struct Snapshot
		{
			public GameObject OnLayer;
			public GameObject OnReplacementLayer;
		}

		private static bool _inTryBuild;
		private static int _instantiated;

		public static void NoteInstantiated()
		{
			if (_inTryBuild)
				_instantiated++;
		}

		private static void Prefix(BuildTool __instance, int cell, out Snapshot __state)
		{
			using var _ = Profiler.Scope();

			__state = default;
			_inTryBuild = true;
			_instantiated = 0;
			try
			{
				var def = __instance != null ? __instance.def : null;
				if (def != null && Grid.IsValidCell(cell))
					__state = Capture(def, cell);
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[BuildToolPatch.Prefix] {ex}");
			}
		}

		private static void Finalizer()
		{
			_inTryBuild = false;
		}

		private static void Postfix(BuildTool __instance, int cell, Snapshot __state)
		{
			using var _ = Profiler.Scope();

			_inTryBuild = false;
			try
			{
				if (!MultiplayerSession.InActiveSession || BuildingLifecycleSyncer.IsApplyingLifecycle)
					return;
				if (!MultiplayerSession.IsClient || __instance == null)
					return;

				var def = __instance.def;
				var selectedElements = __instance.selectedElements;
				if (def == null || selectedElements == null || !Grid.IsValidCell(cell))
					return;

				var after = Capture(def, cell);
				bool gridChanged =
					(after.OnLayer != null && after.OnLayer != __state.OnLayer) ||
					(after.OnReplacementLayer != null && after.OnReplacementLayer != __state.OnReplacementLayer);

				if (_instantiated == 0 && !gridChanged)
					return;

				bool instantBuild = DebugHandler.InstantBuildMode
					|| (Game.Instance.SandboxModeActive && SandboxToolParameterMenu.instance.settings.InstantBuild);
				PrioritySetting priority = PlanScreen.Instance != null
					? PlanScreen.Instance.GetBuildingPriority()
					: new PrioritySetting(PriorityScreen.PriorityClass.basic, 5);

				var materialTags = new List<string>();
				foreach (var tag in selectedElements)
				{
					if (tag.IsValid)
						materialTags.Add(tag.ToString());
				}

				BuildingLifecycleSyncer.RequestPlaceBuilding(
					def.PrefabID,
					cell,
					__instance.GetBuildingOrientation,
					materialTags,
					string.IsNullOrEmpty(__instance.facadeID) ? "DEFAULT_FACADE" : __instance.facadeID,
					priority,
					instantBuild);
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[BuildToolPatch.Postfix] {ex}");
			}
		}

		private static Snapshot Capture(BuildingDef def, int cell)
		{
			var snapshot = new Snapshot { OnLayer = Grid.Objects[cell, (int)def.ObjectLayer] };
			if (def.ReplacementLayer != ObjectLayer.NumLayers)
				snapshot.OnReplacementLayer = Grid.Objects[cell, (int)def.ReplacementLayer];
			return snapshot;
		}
	}
}
