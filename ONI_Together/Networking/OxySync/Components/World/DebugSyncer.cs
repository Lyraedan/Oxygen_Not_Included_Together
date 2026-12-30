using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using KSerialization;
using ONI_Together.DebugTools;
using Shared.Intervals;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// Debug mode for everybody, like the sandbox tools. Clients ask, the host does it, everyone gets the result.
	// The buttons of the Debug Buttons mod call the same game methods, so they need nothing extra.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class DebugSyncer : NetworkBehaviour, IIntervalTickable
	{
		private const float CheckInterval = 0.25f;
		// Time for the host to answer, or its old value would undo the click.
		private const float AnswerTime = 2f;
		private const float MaxTimeScale = 30f;
		private const float MinTimeScale = 0.05f;
		private const float NormalUltraSpeed = 3f;
		private const int Unknown = 0;
		private const int Off = 1;
		private const int On = 2;

		// Keys that change the colony. The speed keys are not in here, see UpdateTimeScale.
		internal static readonly Action[] Keys =
		{
			Action.DebugSpawnMinion, Action.DebugSpawnMinionAtmoSuit, Action.DebugSpawnStressTest, Action.DebugCheerEmote,
			Action.DebugDig, Action.DebugExplosion, Action.DebugTeleport, Action.DebugGotoTarget,
			Action.DebugDiscoverAllElements, Action.DebugToggleFastWorkers, Action.DebugInvincible,
			Action.DebugGameStep, Action.DebugSimStep, Action.DebugRefreshNavCell, Action.DebugTogglePersonalPriorityComparison,
			Action.DebugVisualTest, Action.DebugGameplayTest, Action.DebugElementTest,
		};

		public static DebugSyncer Instance { get; private set; }

		// The mouse of the player who pressed the key.
		internal static int? MouseCell { get; private set; }
		internal static Vector3 MousePosition { get; private set; }
		internal static bool IsApplying { get; private set; }
		// Debug Buttons can turn everything off when a world closes. That is nobody else's business.
		internal static bool IsLeaving { get; set; }

		[SyncVar(SendMode = (int)PacketSendMode.Reliable)]
		private int _debugMode = Unknown;

		[SyncVar(SendMode = (int)PacketSendMode.Reliable)]
		private int _instantBuild = Unknown;

		// 0 is a normal game speed, that one has its own sync.
		[SyncVar(SendMode = (int)PacketSendMode.Reliable)]
		private float _timeScale;

		private int _knownDebugMode = Unknown;
		private float _debugModeAnswer;
		// What this player had before somebody else changed it, for the time after the session.
		private bool? _ownDebugMode;
		private float _knownTimeScale;
		private float _timeScaleAnswer;
		private float _instantBuildAnswer;
		private DebugHandler _handler;

		public override void OnSpawn()
		{
			NetId = nameof(DebugSyncer).GetHashCode();
			base.OnSpawn();
			InterestGroup = -1;
			Instance = this;
		}

		public override void OnCleanUp()
		{
			if (Instance == this)
				Instance = null;
			base.OnCleanUp();
		}

		[Every(CheckInterval)]
		private void CheckOnInterval()
		{
			if (!inSession)
				RestoreDebugMode();
			// The grid is empty while a world closes, that is before the game object is gone.
			if (!inSession || Game.Instance == null || SpeedControlScreen.Instance == null || Grid.CellCount == 0)
			{
				_knownDebugMode = Unknown;
				_knownTimeScale = 0f;
				return;
			}

			using var _ = Profiler.Scope();
			if (isServer)
			{
				_debugMode = DebugHandler.enabled ? On : Off;
				_instantBuild = DebugHandler.InstantBuildMode ? On : Off;
				if (!SpeedControlScreen.Instance.IsPaused)
					_timeScale = GetDebugTimeScale();
				return;
			}
			UpdateDebugMode();
			UpdateTimeScale();
			UpdateInstantBuild();
		}

		private bool IsHostInGame => isServer && inSession && Game.Instance != null;

		// Runs a change from another player without sending it again.
		private static void Apply(System.Action change)
		{
			IsApplying = true;
			try
			{
				change();
			}
			finally
			{
				IsApplying = false;
			}
		}

		// Vanilla only redraws the sandbox button here, Debug Buttons hooks into it and redraws its own.
		private static void RefreshButtons()
		{
			if (TopLeftControlScreen.Instance != null)
				TopLeftControlScreen.Instance.UpdateSandboxToggleState();
		}

		// --- Debug mode ---

		// Whoever turns it on turns it on for everyone, or the others would not have the keys and buttons.
		private void UpdateDebugMode()
		{
			_debugModeAnswer -= CheckInterval;
			if (_debugMode == Unknown)
				return;
			int mode = DebugHandler.enabled ? On : Off;
			// Just joined: bring it along if it is on, otherwise take what the host has.
			bool changedHere = _knownDebugMode == Unknown ? mode == On : mode != _knownDebugMode;
			_knownDebugMode = mode;
			if (changedHere && mode != _debugMode)
			{
				_ownDebugMode = null;
				_debugModeAnswer = AnswerTime;
				CallCommand(nameof(CmdSetDebugMode), mode == On);
			}
			else if (_debugModeAnswer <= 0f && mode != _debugMode)
			{
				SetDebugMode(_debugMode == On);
				_knownDebugMode = _debugMode;
			}
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdSetDebugMode(bool on)
		{
			if (IsHostInGame)
				SetDebugMode(on);
		}

		private void SetDebugMode(bool on)
		{
			if (DebugHandler.enabled == on)
				return;
			_ownDebugMode ??= DebugHandler.enabled;
			DebugHandler.SetDebugEnabled(on);
			RefreshButtons();
		}

		private void RestoreDebugMode()
		{
			if (_ownDebugMode is not bool own)
				return;
			_ownDebugMode = null;
			DebugHandler.SetDebugEnabled(own);
			if (!own && DebugHandler.InstantBuildMode)
			{
				DebugHandler.InstantBuildMode = false;
				InterfaceTool.ToggleConfig(Action.DebugInstantBuildMode);
			}
			RefreshButtons();
		}

		// --- Speed ---

		private static float GetDebugTimeScale()
		{
			var screen = SpeedControlScreen.Instance;
			float scale = Time.timeScale;
			bool normal = scale <= 0f || Mathf.Approximately(scale, screen.normalSpeed)
				|| Mathf.Approximately(scale, screen.fastSpeed) || Mathf.Approximately(scale, NormalUltraSpeed);
			return normal ? 0f : scale;
		}

		private static void SetTimeScale(float scale)
		{
			if (scale > 0f)
			{
				Time.timeScale = scale;
				RefreshButtons();
				return;
			}
			SpeedControlScreen.Instance.ultraSpeed = NormalUltraSpeed;
			SpeedControlScreen.Instance.OnSpeedChange();
		}

		// There are four keys and a mod button that all just overwrite Time.timeScale. Whoever came up with
		// that shit deserves a slow clap at 0.06x speed. So look at the value instead of the keys.
		private void UpdateTimeScale()
		{
			_timeScaleAnswer -= CheckInterval;
			if (SpeedControlScreen.Instance.IsPaused)
				return;
			float scale = GetDebugTimeScale();
			if (!Mathf.Approximately(scale, _knownTimeScale))
			{
				_knownTimeScale = scale;
				if (Mathf.Approximately(scale, _timeScale))
					return;
				_timeScaleAnswer = AnswerTime;
				CallCommand(nameof(CmdSetTimeScale), scale);
			}
			if (_timeScaleAnswer <= 0f && !Mathf.Approximately(scale, _timeScale))
			{
				SetTimeScale(_timeScale);
				_knownTimeScale = _timeScale;
			}
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdSetTimeScale(float scale)
		{
			if (IsHostInGame && SpeedControlScreen.Instance != null && !SpeedControlScreen.Instance.IsPaused && !float.IsNaN(scale))
				SetTimeScale(scale <= 0f ? 0f : Mathf.Clamp(scale, MinTimeScale, MaxTimeScale));
		}

		// --- Instant build ---

		// Shared like sandbox mode, so the host also finishes the orders of clients at once.
		internal void RequestInstantBuild()
		{
			if (isServer || IsLeaving)
				return;
			_instantBuildAnswer = AnswerTime;
			CallCommand(nameof(CmdSetInstantBuild), DebugHandler.InstantBuildMode);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdSetInstantBuild(bool on)
		{
			if (IsHostInGame)
				SetInstantBuild(on);
		}

		private void UpdateInstantBuild()
		{
			_instantBuildAnswer -= CheckInterval;
			if (_instantBuild != Unknown && _instantBuildAnswer <= 0f)
				SetInstantBuild(_instantBuild == On);
		}

		private static void SetInstantBuild(bool on)
		{
			if (DebugHandler.InstantBuildMode == on)
				return;
			Apply(DebugHandler.ToggleInstantBuildMode);
			RefreshButtons();
		}

		// --- Keys ---

		internal void RequestKey(Action key)
		{
			var selected = SelectTool.Instance != null ? SelectTool.Instance.selected : null;
			CallCommand(nameof(CmdKey), (int)key, DebugHandler.GetMouseCell(), DebugHandler.GetMousePos(), DebugActions.GetNetId(selected));
		}

		internal void RequestMinion(int cell) =>
			CallCommand(nameof(CmdKey), (int)Action.DebugSpawnMinion, cell, Grid.CellToPos(cell), 0);

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdKey(int key, int cell, Vector3 position, int target)
		{
			using var _ = Profiler.Scope();
			var action = (Action)key;
			if (!IsHostInGame || Array.IndexOf(Keys, action) < 0 || !Grid.IsValidCell(cell))
				return;

			if (action == Action.DebugExplosion)
			{
				GameUtil.CreateExplosion(position);
				return;
			}
			// The game reads the mouse and the selection, so lend it those of the client.
			var tool = SelectTool.Instance;
			var selected = tool.selected;
			bool enabled = DebugHandler.enabled;
			MouseCell = cell;
			MousePosition = position;
			DebugHandler.SetDebugEnabled(true);
			try
			{
				if (action == Action.DebugTeleport)
				{
					if (!DebugActions.TryGet<KSelectable>(target, out var selectable))
						return;
					tool.selected = selectable;
				}
				// The constructor would look for the debug file again and overwrite the setting.
				_handler ??= (DebugHandler)FormatterServices.GetUninitializedObject(typeof(DebugHandler));
				_handler.OnKeyDown(new KButtonEvent(null, InputEventType.KeyDown, action));
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[DebugSyncer] {action} failed: {ex}");
			}
			finally
			{
				tool.selected = selected;
				MouseCell = null;
				DebugHandler.SetDebugEnabled(enabled);
			}
		}

		// --- Paint tool ---

		internal void RequestTool(DebugTool.Type type, int cell)
		{
			CallCommand(nameof(CmdTool), (int)type, cell);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdTool(int type, int cell)
		{
			using var _ = Profiler.Scope();
			var tool = DebugTool.Instance;
			if (!IsHostInGame || tool == null || !Grid.IsValidCell(cell) || !DebugActions.IsSimpleTool((DebugTool.Type)type))
				return;
			var last = tool.type;
			tool.type = (DebugTool.Type)type;
			try
			{
				tool.OnDragTool(cell, 0);
			}
			finally
			{
				tool.type = last;
			}
		}

		internal void RequestPaint(List<DebugPaint> cells)
		{
			for (int i = 0; i < cells.Count; i += DebugPaint.MaxPerCommand)
				CallCommand(nameof(CmdPaint), DebugPaint.Encode(cells, i, Math.Min(DebugPaint.MaxPerCommand, cells.Count - i)));
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdPaint(byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (!IsHostInGame || !DebugPaint.TryDecode(blob, out var cells))
				return;
			foreach (var paint in cells)
				if (Grid.IsValidBuildingCell(paint.Cell) && ElementLoader.FindElementByHash((SimHashes)paint.Element) != null)
					SimMessages.ReplaceElement(paint.Cell, (SimHashes)paint.Element, CellEventLogger.Instance.DebugTool,
						paint.Mass, paint.Temperature, paint.Disease, paint.DiseaseCount);
		}

		internal void RequestStore(DebugPaint paint) =>
			CallCommand(nameof(CmdStore), DebugPaint.Encode(new List<DebugPaint> { paint }, 0, 1));

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdStore(byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (!IsHostInGame || !DebugPaint.TryDecode(blob, out var cells))
				return;
			var paint = cells[0];
			if (!Grid.IsValidBuildingCell(paint.Cell) || ElementLoader.FindElementByHash((SimHashes)paint.Element) == null)
				return;
			var building = Grid.Objects[paint.Cell, (int)ObjectLayer.Building];
			if (building != null && building.TryGetComponent<Storage>(out var storage))
				storage.AddElement((SimHashes)paint.Element, paint.Mass, paint.Temperature, paint.Disease, paint.DiseaseCount);
		}

		// The template is a file on the computer of the player, so the whole thing has to be sent.
		internal void RequestStamp(TemplateContainer template, Vector2 position) =>
			CallCommand(nameof(CmdStamp), DebugActions.Encode(template), position);

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdStamp(byte[] blob, Vector2 position)
		{
			using var _ = Profiler.Scope();
			var tool = StampTool.Instance;
			if (!IsHostInGame || tool == null || !tool.ready || !DebugActions.TryDecode(blob, out TemplateContainer template))
				return;
			var (last, select, deactivate) = (tool.stampTemplate, tool.selectAffected, tool.deactivateOnStamp);
			(tool.stampTemplate, tool.selectAffected, tool.deactivateOnStamp) = (template, false, false);
			try
			{
				tool.Stamp(position);
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[DebugSyncer] Stamping {template.name} failed: {ex}");
				tool.ready = true;
			}
			finally
			{
				(tool.stampTemplate, tool.selectAffected, tool.deactivateOnStamp) = (last, select, deactivate);
			}
		}

		internal void RequestDestroy(List<int> targets)
		{
			for (int i = 0; i < targets.Count; i += DebugPaint.MaxPerCommand)
				CallCommand(nameof(CmdDestroy), targets.GetRange(i, Math.Min(DebugPaint.MaxPerCommand, targets.Count - i)));
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdDestroy(List<int> targets)
		{
			using var _ = Profiler.Scope();
			if (!IsHostInGame)
				return;
			foreach (int target in targets)
				if (DebugActions.TryGet<BuildingComplete>(target, out var building))
					Util.KDestroyGameObject(building);
		}

		// --- Dev tools ---

		internal void RequestDevTool(DevToolAction action, int target, string id = "", float value = 0f)
		{
			CallCommand(nameof(CmdDevTool), (int)action, target, id ?? "", value);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdDevTool(int action, int target, string id, float value)
		{
			using var _ = Profiler.Scope();
			if (!IsHostInGame || float.IsNaN(value))
				return;
			try
			{
				DebugActions.Run((DevToolAction)action, target, id, value);
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[DebugSyncer] {(DevToolAction)action} failed: {ex}");
			}
		}

		// Everybody works out the state of a geyser from the game time, so they all have to jump.
		internal void SendGeyserTime(int cell, float timeShift) => CallClientRpc(nameof(RpcGeyserTime), cell, timeShift);

		[ClientRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void RpcGeyserTime(int cell, float timeShift)
		{
			using var _ = Profiler.Scope();
			if (!isServer && DebugActions.TryGetGeyser(cell, out var geyser))
				Apply(() => geyser.AlterTime(timeShift));
		}

		// The sliders of the geyser window. Both directions, the host has the window, too.
		internal void SendGeyserRolls(int cell, float[] rolls)
		{
			if (isServer)
				CallClientRpc(nameof(RpcGeyserRolls), cell, rolls);
			else
				CallCommand(nameof(CmdGeyserRolls), cell, rolls);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdGeyserRolls(int cell, float[] rolls)
		{
			if (!IsHostInGame || !DebugActions.TryGetGeyser(cell, out var geyser) || !DebugActions.SetRolls(geyser, rolls))
				return;
			CallClientRpc(nameof(RpcGeyserRolls), cell, rolls);
		}

		[ClientRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void RpcGeyserRolls(int cell, float[] rolls)
		{
			if (!isServer && DebugActions.TryGetGeyser(cell, out var geyser))
				DebugActions.SetRolls(geyser, rolls);
		}

		// The three sliders of the dev light.
		internal void SendDevLight(int target, int slider, float value)
		{
			if (isServer)
				CallClientRpc(nameof(RpcDevLight), target, slider, value);
			else
				CallCommand(nameof(CmdDevLight), target, slider, value);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdDevLight(int target, int slider, float value)
		{
			if (!IsHostInGame || float.IsNaN(value))
				return;
			Apply(() => DebugActions.SetDevLight(target, slider, value));
			CallClientRpc(nameof(RpcDevLight), target, slider, value);
		}

		[ClientRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void RpcDevLight(int target, int slider, float value)
		{
			if (!isServer)
				Apply(() => DebugActions.SetDevLight(target, slider, value));
		}

		internal void RequestGeyserModification(int cell, Geyser.GeyserModification modification, bool add)
		{
			CallCommand(nameof(CmdGeyserModification), cell, DebugActions.Encode(modification), add);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdGeyserModification(int cell, byte[] blob, bool add)
		{
			using var _ = Profiler.Scope();
			if (!IsHostInGame || !DebugActions.TryGetGeyser(cell, out var geyser) || !DebugActions.TryDecode(blob, out Geyser.GeyserModification modification))
				return;
			if (add)
				geyser.AddModification(modification);
			else
				geyser.RemoveModification(modification);
		}
	}
}
