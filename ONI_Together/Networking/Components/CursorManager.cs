using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.States;
using Shared.Intervals;
using Shared.Profiling;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ONI_Together.Networking.Components
{
	public class CursorManager : MonoBehaviour, IIntervalTickable
	{
		public static CursorManager Instance { get; private set; }

		private const float SendIntervalSeconds = 0.1f;
		public static float SendInterval = SendIntervalSeconds;

		private readonly PlayerAreaVisualizer localAreaVisualizer = new PlayerAreaVisualizer();
		private bool localAreaVisible;

		private GameObject lastPodTarget;
		private bool lastPodTargetIsTelepad;

		public Color color;

		public CursorState cursorState = CursorState.NONE;

		private void Awake()
		{
			using var _ = Profiler.Scope();

			if (Instance != null)
			{
				Destroy(this);
				return;
			}

			Instance = this;
			DontDestroyOnLoad(gameObject);
		}

		private void Start()
		{
			using var _ = Profiler.Scope();

			IntervalTickScheduler.Register(this);
			AssignColor();
		}

		private void OnDestroy()
		{
			IntervalTickScheduler.Unregister(this);
			if (Instance == this)
				Instance = null;
		}

		public void ResetColor()
		{
			using var _ = Profiler.Scope();

			color = Color.white;
		}

		public void AssignColor()
		{
			using var _ = Profiler.Scope();

			bool useRandom = Configuration.GetClientProperty<bool>("UseRandomPlayerColor");
			if (useRandom)
			{
				color = UnityEngine.Random.ColorHSV(0f, 1f, 0.6f, 1f, 0.8f, 1f);
				DebugConsole.Log("[CursorManager] Setting cursor color to random color " + color.ToString());
			}
			else
			{
				Color32 set_color = Configuration.Instance.CursorColor;
				color = set_color;
				DebugConsole.Log("[CursorManager] Setting cursor color from config to " + set_color.ToString() + " | " + color.ToString());
			}
		}

		private bool warnedNoPlayerController;

		private void Update()
		{
			using var _ = Profiler.Scope();

			if (!Utils.IsInGame())
				return;

			// Both paths below dereference PlayerController.Instance, which stays null on a
			// client whose world load failed. Report it once instead of throwing every frame.
			if (PlayerController.Instance == null)
			{
				if (!warnedNoPlayerController)
				{
					warnedNoPlayerController = true;
					DebugConsole.LogWarning("[CursorManager] No PlayerController - the world did not finish loading. Cursor sync is off.");
				}
				return;
			}

			warnedNoPlayerController = false;

			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.LocalUserID.IsValid())
			{
				if (localAreaVisible)
				{
					localAreaVisualizer.DestroyArea();
					localAreaVisible = false;
				}
				return;
			}

			UpdateLocalAreaVisualizer();
		}

		[Every(SendIntervalSeconds)]
		private void SendCursorPositionOnInterval()
		{
			using var _ = Profiler.Scope();

			if (!Utils.IsInGame() || PlayerController.Instance == null)
				return;
			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.LocalUserID.IsValid())
				return;

			SendCursorPosition();
		}

		private void SendCursorPosition()
		{
			using var _ = Profiler.Scope();

			Vector3 cursorWorldPos = GetCursorWorldPosition();

			// We do not want to lock cursor sending to a threshold as this updates the cursor position relative to the clients viewport

			// Calculate Viewport
			int minX = 0, minY = 0, maxX = 0, maxY = 0;
			if (Camera.main != null)
			{
				Camera cam = Camera.main;
				// Get corners
				Vector3 bl = cam.ViewportToWorldPoint(new Vector3(0, 0, 0));
				Vector3 tr = cam.ViewportToWorldPoint(new Vector3(1, 1, 0));

				minX = Grid.PosToCell(bl);
				maxX = Grid.PosToCell(tr);
				// Grid.PosToCell returns cell index, not XY.
				// We want XY coordinates to define a rectangle.

				Grid.PosToXY(bl, out int x1, out int y1);
				Grid.PosToXY(tr, out int x2, out int y2);

				minX = x1; minY = y1;
				maxX = x2; maxY = y2;
			}

			var interfaceTool = PlayerController.Instance.ActiveTool;
            
			// Building visualizer
            string buildToolPrefabId = string.Empty;
            Orientation buildingOrientation = Orientation.Neutral;
            bool allowedToPlaceBuilding = true;

            // Utility path visualizer
            bool hasUtilityPath = false;
            uint[] utilityPathData = null;
            
			if (interfaceTool is BuildTool buildTool)
			{
				if (buildTool.def != null)
				{
					buildToolPrefabId = buildTool.def.PrefabID;
					buildingOrientation = buildTool.buildingOrientation;
					allowedToPlaceBuilding = buildTool.def.IsValidPlaceLocation(buildTool.visualizer, cursorWorldPos, buildingOrientation, out var _) || buildTool.def.IsValidReplaceLocation(cursorWorldPos, buildingOrientation, buildTool.def.ReplacementLayer, buildTool.def.ObjectLayer);
				}
			}
			else if (interfaceTool is BaseUtilityBuildTool utilityBuildTool)
			{
				if (utilityBuildTool.def != null)
				{
					buildToolPrefabId = utilityBuildTool.def.PrefabID;
					allowedToPlaceBuilding = utilityBuildTool.CheckValidPathPiece(Grid.PosToCell(cursorWorldPos));

					utilityPathData = BuildingUtils.EncodeUtilityPath(utilityBuildTool.path);
					if (utilityPathData != null && utilityPathData.Length > 0)
						hasUtilityPath = true;
				}
			}

			GetAreaVisualizerState(interfaceTool, out Vector3 areaDownPos, out bool dragging,
				out DragTool.Mode dragMode, out Vector2 lengthLimit,
				out bool hasBrushPreview, out byte brushRadius);

			var packet = new PlayerCursorPacket
			{
				PlayerID = MultiplayerSession.LocalUserID,
				PlayerName = Utils.GetLocalPlayerName(),
				Position = cursorWorldPos,
				Color = color,
				CursorState = GetActiveCursorState(),
				ViewMinX = minX,
				ViewMinY = minY,
				ViewMaxX = maxX,
				ViewMaxY = maxY,
				
				BuildingPrefabId = buildToolPrefabId,
				BuildingOrientation = buildingOrientation,
				BuildingAllowed = allowedToPlaceBuilding,

				Dragging = dragging,
                AreaDownPos = areaDownPos,
				DragMode = dragMode,
				LengthLimit = lengthLimit,
				HasBrushPreview = hasBrushPreview,
				BrushRadius = brushRadius,

				HasUtilityPath = hasUtilityPath,
				UtilityPathData = utilityPathData,
				PointerOverUI = UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject()
            };

			if (MultiplayerSession.IsHost)
			{
				PacketSender.SendToAllClients(packet, PacketSendMode.Unreliable);
			}
			else
			{
				PacketSender.SendToHost(packet, PacketSendMode.Unreliable);
			}
		}

		private CursorState GetActiveCursorState()
		{
			return TryGetMenuCursorState(out CursorState menuState) ? menuState : cursorState;
		}

		private bool TryGetMenuCursorState(out CursorState state)
		{
			state = CursorState.NONE;

			ManagementMenu menu = ManagementMenu.Instance;
			if (menu != null && menu.activeScreen != null)
			{
				KScreen screen = menu.activeScreen.screen;
				if (screen is ResearchScreen)
				{
					state = CursorState.MENU_RESEARCH;
					return true;
				}
				if (screen is SkillsScreen)
				{
					state = CursorState.MENU_SKILLS;
					return true;
				}
				if (screen is StarmapScreen || screen is ClusterMapScreen)
				{
					state = CursorState.MENU_STARMAP;
					return true;
				}
			}

			if (ImmigrantScreen.instance != null && ImmigrantScreen.instance.gameObject.activeInHierarchy)
			{
				state = CursorState.MENU_PRINTING_POD;
				return true;
			}

			DetailsScreen details = DetailsScreen.Instance;
			if (details != null && details.gameObject.activeInHierarchy)
			{
				GameObject target = details.target;
				if (target != lastPodTarget)
				{
					lastPodTarget = target;
					lastPodTargetIsTelepad = target != null && target.TryGetComponent(out Telepad _);
				}

				if (lastPodTargetIsTelepad)
				{
					state = CursorState.MENU_PRINTING_POD;
					return true;
				}
			}
			else if (lastPodTarget != null)
			{
				lastPodTarget = null;
				lastPodTargetIsTelepad = false;
			}

			return false;
		}

		private void UpdateLocalAreaVisualizer()
		{
			InterfaceTool interfaceTool = PlayerController.Instance.ActiveTool;
			Vector3 cursorWorldPos = GetCursorWorldPosition();

			GetAreaVisualizerState(interfaceTool, out Vector3 areaDownPos, out bool dragging,
				out DragTool.Mode dragMode, out Vector2 lengthLimit,
				out bool hasBrushPreview, out byte brushRadius);

			localAreaVisualizer.UpdateArea(color, areaDownPos, cursorWorldPos, dragging,
				dragMode, lengthLimit, hasBrushPreview, brushRadius);
			localAreaVisible = dragging || hasBrushPreview;
		}

		private static void GetAreaVisualizerState(InterfaceTool interfaceTool,
			out Vector3 areaDownPos, out bool dragging, out DragTool.Mode dragMode,
			out Vector2 lengthLimit, out bool hasBrushPreview, out byte brushRadius)
		{
			areaDownPos = Vector3.zero;
			dragging = false;
			dragMode = DragTool.Mode.Box;
			lengthLimit = Vector2.zero;
			hasBrushPreview = false;
			brushRadius = 0;

			if (interfaceTool is BrushTool brushTool)
			{
				hasBrushPreview = true;
				dragMode = DragTool.Mode.Brush;
				brushRadius = (byte)Mathf.Clamp(brushTool.brushRadius, 1, byte.MaxValue);
				return;
			}

			if (interfaceTool is not DragTool dragTool || interfaceTool is BuildTool || interfaceTool is BaseUtilityBuildTool)
				return;

			dragging = dragTool.Dragging;
			dragMode = dragTool.GetMode();
			if (!dragging)
				return;

			areaDownPos = dragTool.downPos;

			// Regular DragTools in brush mode still need their complete drag
			// extent and size text. Radius-only previews are for BrushTool.
			if (dragMode == DragTool.Mode.Brush)
				dragMode = DragTool.Mode.Box;

			if (Input.GetKey((KeyCode)Global.GetInputManager().GetDefaultController().GetInputForAction(Action.DragStraight)))
				dragMode = DragTool.Mode.Line;

			if (dragTool is DisconnectTool)
			{
				dragMode = DragTool.Mode.Line;
				lengthLimit = new Vector2(2, 2);
			}
		}

		public void SendCursorPositionNow()
		{
			if (!Utils.IsInGame() || !MultiplayerSession.InActiveSession || !MultiplayerSession.LocalUserID.IsValid())
				return;

			SendCursorPosition();
		}

		

		private Vector3 GetCursorWorldPosition()
		{
			using var _ = Profiler.Scope();

			var camera = GameScreenManager.Instance.GetCamera(GameScreenManager.UIRenderTarget.ScreenSpaceCamera);
			if (camera == null) return Vector3.zero;

			var canvas = GameScreenManager.Instance.ssCameraCanvas?.GetComponent<Canvas>();
			var planeZ = canvas != null && canvas.renderMode == RenderMode.ScreenSpaceCamera ? canvas.planeDistance : 10f; // default fallback

			Vector3 screenPos = KInputManager.GetMousePos();
			screenPos.z = planeZ; // match the UI plane

			return camera.ScreenToWorldPoint(screenPos);
		}

	}
}
