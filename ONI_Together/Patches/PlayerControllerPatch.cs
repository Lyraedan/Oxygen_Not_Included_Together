using HarmonyLib;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.States;
using Shared.Profiling;

namespace ONI_Together.Patches
{
	[HarmonyPatch]
	public static class PlayerControllerPatch
	{
		[HarmonyPostfix]
		[HarmonyPatch(typeof(PlayerController), "ActivateTool")]
		public static void ActivateTool_Postfix(InterfaceTool tool)
		{
			using var _ = Profiler.Scope();

			if (tool == null)
			{
				CursorManager.Instance.cursorState = CursorState.NONE;
				return;
			}

			switch (tool.GetType().Name)
			{
				case "SelectTool":
					CursorManager.Instance.cursorState = CursorState.SELECT;
					break;
				case "WireBuildTool":
				case "UtilityBuildTool":
				case "BuildTool":
					CursorManager.Instance.cursorState = CursorState.BUILD;
					break;
				case "DigTool":
					CursorManager.Instance.cursorState = CursorState.DIG;
					break;
				case "CancelTool":
					CursorManager.Instance.cursorState = CursorState.CANCEL;
					break;
				case "DeconstructTool":
					CursorManager.Instance.cursorState = CursorState.DECONSTRUCT;
					break;
				case "PrioritizeTool":
					CursorManager.Instance.cursorState = GetPriorityCursorState(ToolMenu.Instance.PriorityScreen.GetLastSelectedPriority());
					break;
				case "ClearTool":
					CursorManager.Instance.cursorState = CursorState.SWEEP;
					break;
				case "MopTool":
					CursorManager.Instance.cursorState = CursorState.MOP;
					break;
				case "HarvestTool":
					CursorManager.Instance.cursorState = CursorState.HARVEST;
					break;
				case "DisinfectTool":
					CursorManager.Instance.cursorState = CursorState.DISINFECT;
					break;
				case "AttackTool":
					CursorManager.Instance.cursorState = CursorState.ATTACK;
					break;
				case "CaptureTool":
					CursorManager.Instance.cursorState = CursorState.CAPTURE;
					break;
				case "WrangleTool":
					CursorManager.Instance.cursorState = CursorState.WRANGLE;
					break;
				case "EmptyPipeTool":
					CursorManager.Instance.cursorState = CursorState.EMPTY_PIPE;
					break;
				case "ClearFloorTool":
					CursorManager.Instance.cursorState = CursorState.CLEAR_FLOOR;
					break;
				case "MoveToLocationTool":
					CursorManager.Instance.cursorState = CursorState.MOVE_TO;
					break;
				case "DisconnectTool":
					CursorManager.Instance.cursorState = CursorState.DISCONNECT;
					break;
				// Sandbox tools
				case "SandboxBrushTool":
					CursorManager.Instance.cursorState = CursorState.SANDBOX_BRUSH;
					break;
				case "SandboxSprinkleTool":
					CursorManager.Instance.cursorState = CursorState.SANDBOX_SPRINKLE;
					break;
				case "SandboxFloodTool":
					CursorManager.Instance.cursorState = CursorState.SANDBOX_FLOOD;
					break;
				case "SandboxSampleTool":
					CursorManager.Instance.cursorState = CursorState.SANDBOX_SAMPLE;
					break;
				case "SandboxHeatTool":
					CursorManager.Instance.cursorState = CursorState.SANDBOX_HEAT;
					break;
				case "SandboxStressTool":
					CursorManager.Instance.cursorState = CursorState.SANDBOX_STRESS;
					break;
				case "SandboxSpawnerTool":
					CursorManager.Instance.cursorState = CursorState.SANDBOX_SPAWN;
					break;
				case "SandboxDestroyerTool":
					CursorManager.Instance.cursorState = CursorState.SANDBOX_DESTROY;
					break;
				case "SandboxFOWTool":
					CursorManager.Instance.cursorState = CursorState.SANDBOX_REVEAL;
					break;
				case "SandboxClearFloorTool":
					CursorManager.Instance.cursorState = CursorState.SANDBOX_CLEAR_FLOOR;
					break;
				case "SandboxCritterTool":
					CursorManager.Instance.cursorState = CursorState.SANDBOX_CRITTER;
					break;
				case "SandboxStoryTraitTool":
					CursorManager.Instance.cursorState = CursorState.SANDBOX_STORY_TRAIT;
					break;
				default:
					CursorManager.Instance.cursorState = CursorState.NONE;
					break;
			}
		}

		[HarmonyPostfix]
		[HarmonyPatch(typeof(PlayerController), "DeactivateTool")]
		public static void DeactivateTool_Postfix()
		{
			using var _ = Profiler.Scope();

			CursorManager.Instance.cursorState = CursorState.NONE;
		}

		[HarmonyPostfix]
		[HarmonyPatch(typeof(PriorityScreen), nameof(PriorityScreen.SetScreenPriority))]
		public static void SetScreenPriority_Postfix(PrioritySetting priority)
		{
			using var _ = Profiler.Scope();

			if (CursorManager.Instance == null || PlayerController.Instance == null)
				return;

			if (PlayerController.Instance.ActiveTool is PrioritizeTool)
				CursorManager.Instance.cursorState = GetPriorityCursorState(priority);
		}

		private static CursorState GetPriorityCursorState(PrioritySetting priority)
		{
			return priority.priority_value >= 5 || priority.priority_class >= PriorityScreen.PriorityClass.topPriority
				? CursorState.PRIORITIZE
				: CursorState.DEPRIORITIZE;
		}
	}
}
