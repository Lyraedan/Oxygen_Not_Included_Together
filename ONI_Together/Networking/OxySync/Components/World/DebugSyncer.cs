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
	// Debug mode for everybody. Clients only ask, the host does it, and only while the host has debug mode on.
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
			Action.DebugDiscoverAllElements, Action.DebugToggleFastWorkers,
		};

		public static DebugSyncer Instance { get; private set; }

		// The mouse of the player who pressed the key.
		internal static int? MouseCell { get; private set; }
		internal static Vector3 MousePosition { get; private set; }
		internal static bool IsApplying { get; private set; }

		[SyncVar(SendMode = (int)PacketSendMode.Reliable)]
		private int _allowed = Unknown;

		[SyncVar(SendMode = (int)PacketSendMode.Reliable)]
		private int _instantBuild = Unknown;

		// 0 is a normal game speed, that one has its own sync.
		[SyncVar(SendMode = (int)PacketSendMode.Reliable)]
		private float _timeScale;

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
			if (!inSession || Game.Instance == null || SpeedControlScreen.Instance == null)
			{
				_knownTimeScale = 0f;
				return;
			}

			using var _ = Profiler.Scope();
			if (isServer)
			{
				_allowed = DebugHandler.enabled ? On : Off;
				_instantBuild = DebugHandler.InstantBuildMode ? On : Off;
				if (!SpeedControlScreen.Instance.IsPaused)
					_timeScale = GetDebugTimeScale();
				return;
			}
			UpdateTimeScale();
			UpdateInstantBuild();
		}

		// True if the host lets clients do this. Tells the player if not.
		internal bool CheckAllowed()
		{
			if (_allowed == On)
				return true;
			PopFXManager.Instance?.SpawnFX(PopFXManager.Instance.sprite_Negative, STRINGS.UI.MP_HUD.DEBUG_OFF, null,
				DebugHandler.GetMousePos(), 1.5f, track_target: false, force_spawn: true);
			return false;
		}

		private bool IsHostWithDebug => isServer && inSession && DebugHandler.enabled && Game.Instance != null;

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
				if (CheckAllowed())
				{
					_timeScaleAnswer = AnswerTime;
					CallCommand(nameof(CmdSetTimeScale), scale);
					return;
				}
				_timeScaleAnswer = 0f;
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
			if (IsHostWithDebug && SpeedControlScreen.Instance != null && !SpeedControlScreen.Instance.IsPaused && !float.IsNaN(scale))
				SetTimeScale(scale <= 0f ? 0f : Mathf.Clamp(scale, MinTimeScale, MaxTimeScale));
		}

		// --- Instant build ---

		// Shared like sandbox mode, so the host also finishes the orders of clients at once.
		internal void RequestInstantBuild()
		{
			if (isServer)
				return;
			_instantBuildAnswer = AnswerTime;
			CallCommand(nameof(CmdSetInstantBuild), DebugHandler.InstantBuildMode);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdSetInstantBuild(bool on)
		{
			if (IsHostWithDebug)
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
			IsApplying = true;
			try
			{
				DebugHandler.ToggleInstantBuildMode();
			}
			finally
			{
				IsApplying = false;
			}
		}

		// --- Keys ---

		internal void RequestKey(Action key)
		{
			if (!CheckAllowed())
				return;
			var selected = SelectTool.Instance != null ? SelectTool.Instance.selected : null;
			CallCommand(nameof(CmdKey), (int)key, DebugHandler.GetMouseCell(), DebugHandler.GetMousePos(), DebugActions.GetNetId(selected));
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdKey(int key, int cell, Vector3 position, int target)
		{
			using var _ = Profiler.Scope();
			var action = (Action)key;
			if (!IsHostWithDebug || Array.IndexOf(Keys, action) < 0 || !Grid.IsValidCell(cell))
				return;

			if (action == Action.DebugExplosion)
			{
				GameUtil.CreateExplosion(position);
				return;
			}
			// The game reads the mouse and the selection, so lend it those of the client.
			var tool = SelectTool.Instance;
			var selected = tool.selected;
			MouseCell = cell;
			MousePosition = position;
			try
			{
				if (action == Action.DebugTeleport)
				{
					if (!DebugActions.TryGet<KSelectable>(target, out var selectable))
						return;
					tool.selected = selectable;
				}
				// The constructor looks for the debug file again and could turn debug mode off.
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
			}
		}

		// --- Paint tool ---

		internal void RequestTool(DebugTool.Type type, int cell)
		{
			if (CheckAllowed())
				CallCommand(nameof(CmdTool), (int)type, cell);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdTool(int type, int cell)
		{
			using var _ = Profiler.Scope();
			var tool = DebugTool.Instance;
			if (!IsHostWithDebug || tool == null || !Grid.IsValidCell(cell) || !DebugActions.IsSimpleTool((DebugTool.Type)type))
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
			if (!IsHostWithDebug || !DebugPaint.TryDecode(blob, out var cells))
				return;
			foreach (var paint in cells)
				if (Grid.IsValidBuildingCell(paint.Cell) && ElementLoader.FindElementByHash((SimHashes)paint.Element) != null)
					SimMessages.ReplaceElement(paint.Cell, (SimHashes)paint.Element, CellEventLogger.Instance.DebugTool,
						paint.Mass, paint.Temperature, paint.Disease, paint.DiseaseCount);
		}

		// --- Dev tools ---

		internal void RequestDevTool(DevToolAction action, int target, string id = "", float value = 0f)
		{
			if (CheckAllowed())
				CallCommand(nameof(CmdDevTool), (int)action, target, id ?? "", value);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdDevTool(int action, int target, string id, float value)
		{
			using var _ = Profiler.Scope();
			if (!IsHostWithDebug || float.IsNaN(value))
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
		internal void SendGeyserShift(int cell, int step) => CallClientRpc(nameof(RpcShiftGeyser), cell, step);

		[ClientRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void RpcShiftGeyser(int cell, int step)
		{
			using var _ = Profiler.Scope();
			if (!isServer && DebugActions.TryGetGeyser(cell, out var geyser))
				geyser.ShiftTimeTo((Geyser.TimeShiftStep)step);
		}

		internal void RequestGeyserModification(int cell, Geyser.GeyserModification modification, bool add)
		{
			if (CheckAllowed())
				CallCommand(nameof(CmdGeyserModification), cell, DebugActions.Encode(modification), add);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdGeyserModification(int cell, byte[] blob, bool add)
		{
			using var _ = Profiler.Scope();
			if (!IsHostWithDebug || !DebugActions.TryGetGeyser(cell, out var geyser) || !DebugActions.TryDecode(blob, out var modification))
				return;
			if (add)
				geyser.AddModification(modification);
			else
				geyser.RemoveModification(modification);
		}
	}
}
