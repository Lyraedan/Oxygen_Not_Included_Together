using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking.States;
using System.Collections.Generic;
using ONI_Together.Networking.OxySync;
using Shared.Profiling;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ONI_Together.Networking
{
	public class PlayerCursor : KMonoBehaviour
	{
		[MyCmpAdd]
		private readonly Canvas canvas = null;

		private Camera camera = null;

		private const string PrintingPodCursorIcon = "printing_pod_cursor";
		private const string PrintingPodCursorResource = "ONI_Together.Assets.printing_pod_cursor.png";

		private Texture2D cursorTexture = null;
		private Image cursorImage = null;
		private TextMeshProUGUI cursorText = null;
		private Sprite printingPodCursorSprite = null;
		private Texture2D printingPodCursorTexture = null;

		private ulong assignedPlayer;
		public string playerName = string.Empty;

		private CursorState cursorState = CursorState.NONE;

		private Vector3 anchoredWorldPosition;
		private bool hasAnchoredPosition;

		public Vector3 AnchoredWorldPosition => anchoredWorldPosition;
		public bool HasAnchoredPosition => hasAnchoredPosition;

		public void SetAnchoredWorldPosition(Vector3 worldPos)
		{
			using var _ = Profiler.Scope();

			anchoredWorldPosition = worldPos;
			hasAnchoredPosition = true;
			transform.position = worldPos;
		}

		private void LateUpdate()
		{
			using var _ = Profiler.Scope();

			if (!hasAnchoredPosition)
				return;

			transform.position = anchoredWorldPosition;
		}

		System.Action OnCursorStateChanged;

		public Color PlayerColor => playerColor;
		private Color playerColor = Color.white;
		private Shader playerCursorShader = null;
		private Material playerCursorMaterial = null;
		private Material originalMaterial = null;

		public PlayerBuildingVisualizer buildingVisualiser = new PlayerBuildingVisualizer();
		public PlayerAreaVisualizer areaVisualizer = new PlayerAreaVisualizer();
		public PlayerUtilityVisualizer utilityVisualizer = new PlayerUtilityVisualizer();
		public PlayerTileVisualizer tileVisualizer = new PlayerTileVisualizer();

		public int InterestGroup = -1;
		public int ViewMinX, ViewMinY, ViewMaxX, ViewMaxY;
		public HashSet<int> SubscribedChunks = new HashSet<int>();
		
        private readonly Dictionary<CursorState, float> cursorActionThresholds = new Dictionary<CursorState, float>()
				{
						{ CursorState.NONE, 0.36f },
						{ CursorState.SELECT, 0.36f },
						{ CursorState.BUILD, 0.36f },
						{ CursorState.DIG, 0.36f },
						{ CursorState.CANCEL, 0.36f },
						{ CursorState.DECONSTRUCT, 0.36f },
						{ CursorState.PRIORITIZE, 0.36f },
						{ CursorState.DEPRIORITIZE, 0.36f },
						{ CursorState.SWEEP, 0.36f },
						{ CursorState.MOP, 0.36f },
						{ CursorState.HARVEST, 0.36f },
						{ CursorState.DISINFECT, 0.36f },
						{ CursorState.ATTACK, 0.36f },
						{ CursorState.CAPTURE, 0.36f },
						{ CursorState.WRANGLE, 0.36f },
						{ CursorState.EMPTY_PIPE, 0.36f },
						{ CursorState.DISCONNECT, 0.36f },
						{ CursorState.CLEAR_FLOOR, 0.36f },
						{ CursorState.MOVE_TO, 0.36f },
						// Sandbox tools
						{ CursorState.SANDBOX_BRUSH, 0.36f },
						{ CursorState.SANDBOX_SPRINKLE, 0.36f },
						{ CursorState.SANDBOX_FLOOD, 0.36f },
						{ CursorState.SANDBOX_SAMPLE, 0.36f },
						{ CursorState.SANDBOX_HEAT, 0.36f },
						{ CursorState.SANDBOX_STRESS, 0.36f },
						{ CursorState.SANDBOX_SPAWN, 0.36f },
						{ CursorState.SANDBOX_DESTROY, 0.36f },
						{ CursorState.SANDBOX_REVEAL, 0.36f },
						{ CursorState.SANDBOX_CLEAR_FLOOR, 0.36f },
						{ CursorState.SANDBOX_CRITTER, 0.36f },
						{ CursorState.SANDBOX_STORY_TRAIT, 0.36f },
						// Menus
						{ CursorState.MENU_RESEARCH, 0.36f },
						{ CursorState.MENU_SKILLS, 0.36f },
						{ CursorState.MENU_STARMAP, 0.36f },
						{ CursorState.MENU_PRINTING_POD, 0.36f }
				};


		public override void OnSpawn()
		{
			using var _ = Profiler.Scope();

			base.OnSpawn();
		}

		public void AssignPlayer(ulong steamId)
		{
			using var _ = Profiler.Scope();

			this.assignedPlayer = steamId;
		}

		public void Init()
		{
			using var _ = Profiler.Scope();

			camera = GameScreenManager.Instance.GetCamera(GameScreenManager.UIRenderTarget.ScreenSpaceCamera);

			cursorTexture = Assets.GetTexture("cursor_arrow");
			var cursor = new GameObject(name);

			// only a single cursor image now
			cursorImage = CreateCursorImage(cursor, cursorTexture);
			originalMaterial = cursorImage.material;

			// text stays the same
			cursorText = CreateCursorText(cursor, new Vector3(cursorTexture.width, -cursorTexture.height, 0));

			cursorImage.transform.SetSiblingIndex(0);      // base
			cursorText.transform.SetSiblingIndex(1);       // above

			cursor.transform.SetParent(transform, false);
			gameObject.SetLayerRecursively(LayerMask.NameToLayer("UI"));

			string defaultName = Utils.GetPlayerDisplayName(assignedPlayer);
			SetPlayerName(defaultName);
			
			OnCursorStateChanged += () => UpdateActionImage();

			canvas.overrideSorting = true;
			canvas.sortingOrder = 100;
			SetColor(Color.white);
			SetVisibility(false);

			playerCursorShader = ResourceLoader.LoadFromBundle<Shader>("playercursorbundle", "assets/playercursoraction/playercursoraction.shader");

			if (playerCursorShader != null)
			{
				playerCursorMaterial = new Material(playerCursorShader);
				playerCursorMaterial.SetColor("_ReplacementColor", Color.white);
				playerCursorMaterial.SetFloat("_Threshold", 0.36f);
			}
		}

		private void UpdateActionImage()
		{
			using var _ = Profiler.Scope();

			string icon = GetCursorActionIcon(cursorState);

			if (string.IsNullOrEmpty(icon))
			{
				RestoreCursor();
			}
			else
			{
				float sizeMultiplier = cursorState == CursorState.MENU_PRINTING_POD || cursorState == CursorState.MENU_SKILLS
					? 0.30f
					: 0.15f;
				UpdateCursor(ResolveCursorSprite(icon), icon, sizeMultiplier, sizeMultiplier);
			}

			UpdateCursorText();

			// Handle visualiser
			if(!cursorState.Equals(CursorState.BUILD))
			{
				RemoveBuildingVisualizer();
			}
		}

		public void RemoveBuildingVisualizer()
		{
            buildingVisualiser.UpdateVisualizer(string.Empty, Vector3.zero, Orientation.Neutral, Color.white, false); // Flag visualizer for removal
			utilityVisualizer.ClearPath(); // Also clear utility path preview
        }

		public void RemoveAreaVisualizer()
		{
			areaVisualizer.DestroyArea();
		}

		public void RemoveTileVisualizer()
		{
			tileVisualizer.Destroy();
		}

        private Image CreateCursorImage(GameObject parent, Texture2D cursorTexture)
		{
			using var _ = Profiler.Scope();

			var imageGameObject = new GameObject(name) { transform = { parent = parent.transform } };
			var rectTransform = imageGameObject.AddComponent<RectTransform>();
			rectTransform.sizeDelta = new Vector2(cursorTexture.width, cursorTexture.height);
			rectTransform.pivot = new Vector2(0, 1); // Align to top left corner.

			var imageComponent = imageGameObject.AddComponent<Image>();
			imageComponent.sprite = Sprite.Create(
					cursorTexture,
					new Rect(0, 0, cursorTexture.width, cursorTexture.height),
					Vector2.zero
			);
			imageComponent.raycastTarget = false;
			return imageComponent;
		}

		private TextMeshProUGUI CreateCursorText(GameObject parent, Vector3 offset)
		{
			using var _ = Profiler.Scope();

			var textGameObject = new GameObject($"{name}_Name") { transform = { parent = parent.transform } };

			var rectTransform = textGameObject.AddComponent<RectTransform>();
			rectTransform.sizeDelta = new Vector2(50, 50);
			rectTransform.pivot = new Vector2(0, 1); // Align to top left corner.
			rectTransform.position = offset;

			var textComponent = textGameObject.AddComponent<TextMeshProUGUI>();
			textComponent.fontSize = 14;
			textComponent.font = Localization.FontAsset;
			textComponent.color = Color.white;
			textComponent.raycastTarget = false;
			textComponent.textWrappingMode = TextWrappingModes.NoWrap;
			textComponent.overflowMode = TextOverflowModes.Overflow;

			return textComponent;
		}

		public Color CursorColor => playerColor;

		public void SetColor(Color col)
		{
			using var _ = Profiler.Scope();

			playerColor = col;
			if (cursorImage != null)
				cursorImage.color = playerColor;

			if (cursorText != null)
				cursorText.color = playerColor;

			if (playerCursorMaterial != null)
			{
				playerCursorMaterial.SetColor("_ReplacementColor", playerColor);
			}
		}

		// Using the color make it fully transparent instead of deactivating the object
		public void SetVisibility(bool visible)
		{
			using var _ = Profiler.Scope();

			if (cursorImage != null)
			{
				var color = cursorImage.color;
				color.a = visible ? 1f : 0f;
				cursorImage.color = color;
			}

			if (cursorText != null)
			{
				var color = cursorText.color;
				color.a = visible ? 1f : 0f;
				cursorText.color = color;
			}
		}

		public void SetState(CursorState state)
		{
			using var _ = Profiler.Scope();

			if (this.cursorState != state)
			{
				this.cursorState = state;
				OnCursorStateChanged.Invoke();
			}
		}

		public static string GetCursorActionIcon(CursorState state)
		{
			using var _ = Profiler.Scope();

			switch (state)
			{
				case CursorState.NONE: return string.Empty;
				case CursorState.SELECT: return string.Empty;
				case CursorState.BUILD: return "icon_errand_build";
				case CursorState.DIG: return "icon_action_dig";
				case CursorState.CANCEL: return "icon_action_cancel";
				case CursorState.DECONSTRUCT: return "icon_action_deconstruct";
				case CursorState.PRIORITIZE: return "icon_action_prioritize";
				case CursorState.DEPRIORITIZE: return "icon_action_deprioritize";
				case CursorState.SWEEP: return "icon_action_store";
				case CursorState.MOP: return "icon_action_mop";
				case CursorState.HARVEST: return "icon_action_harvest";
				case CursorState.DISINFECT: return "icon_action_disinfect";
				case CursorState.ATTACK: return "icon_action_attack";
				case CursorState.CAPTURE: return "icon_action_capture";
				case CursorState.WRANGLE: return "icon_action_capture";
				case CursorState.EMPTY_PIPE: return "icon_action_empty_pipes";
				case CursorState.CLEAR_FLOOR: return "icon_action_store";
				case CursorState.MOVE_TO: return "icon_action_moveto";
				case CursorState.DISCONNECT: return "icon_action_disconnect";
				// Sandbox tools
				case CursorState.SANDBOX_BRUSH: return "brush";
				case CursorState.SANDBOX_SPRINKLE: return "sprinkle";
				case CursorState.SANDBOX_FLOOD: return "flood";
				case CursorState.SANDBOX_SAMPLE: return "sample";
				case CursorState.SANDBOX_HEAT: return "temperature";
				case CursorState.SANDBOX_STRESS: return "crew_state_happy";
				case CursorState.SANDBOX_SPAWN: return "spawn";
				case CursorState.SANDBOX_DESTROY: return "destroy";
				case CursorState.SANDBOX_REVEAL: return "reveal";
				case CursorState.SANDBOX_CLEAR_FLOOR: return "clear_floor";
				case CursorState.SANDBOX_CRITTER: return "critter";
				case CursorState.SANDBOX_STORY_TRAIT: return "sandbox_storytrait";
				// Menus
				case CursorState.MENU_RESEARCH: return "icon_errand_research";
				case CursorState.MENU_SKILLS: return "icon_display_screen_skills";
				case CursorState.MENU_STARMAP: return "icon_errand_rocketry";
				case CursorState.MENU_PRINTING_POD: return PrintingPodCursorIcon;
				default: return $"[{state.ToString()}]";
			}
		}

		private Sprite ResolveCursorSprite(string icon)
		{
			using var _ = Profiler.Scope();

			if (icon == PrintingPodCursorIcon)
			{
				if (printingPodCursorSprite == null)
					printingPodCursorSprite = ResourceLoader.LoadEmbeddedSprite(PrintingPodCursorResource, out printingPodCursorTexture);
				return printingPodCursorSprite;
			}

			return Assets.GetSprite(icon);
		}

		private static string GetCursorMenuText(CursorState state)
		{
			switch (state)
			{
				case CursorState.MENU_RESEARCH:
					return string.Format(STRINGS.UI.MP_CURSOR.LOOKING_AT, STRINGS.UI.MP_CURSOR.MENUS.RESEARCH);
				case CursorState.MENU_SKILLS:
					return string.Format(STRINGS.UI.MP_CURSOR.LOOKING_AT, STRINGS.UI.MP_CURSOR.MENUS.SKILLS);
				case CursorState.MENU_STARMAP:
					return string.Format(STRINGS.UI.MP_CURSOR.LOOKING_AT, STRINGS.UI.MP_CURSOR.MENUS.STARMAP);
				case CursorState.MENU_PRINTING_POD:
					return (string)STRINGS.UI.MP_CURSOR.SELECTING_BLUEPRINT;
				default:
					return string.Empty;
			}
		}

		private void UpdateCursorText()
		{
			if (cursorText == null)
				return;

			string menuText = GetCursorMenuText(cursorState);
			cursorText.text = string.IsNullOrEmpty(menuText) ? playerName : $"{playerName}\n{menuText}";
		}

		public void RestoreCursor()
		{
			using var _ = Profiler.Scope();

			if (cursorImage != null && cursorTexture != null)
			{
				cursorImage.sprite = Sprite.Create(
						cursorTexture,
						new Rect(0, 0, cursorTexture.width, cursorTexture.height),
						Vector2.zero
				);
				cursorImage.material = originalMaterial;
				cursorImage.rectTransform.sizeDelta = new Vector2(cursorTexture.width, cursorTexture.height);
				cursorImage.color = playerColor;
			}
		}

		private void UpdateCursor(Sprite sprite, string icon, float size_multiplier_x, float size_multiplier_y)
		{
			using var _ = Profiler.Scope();

			if (sprite != null && playerCursorMaterial != null)
			{
				cursorImage.sprite = sprite;
				playerCursorMaterial.SetTexture("_MainTex", sprite.texture);

				if (!cursorActionThresholds.TryGetValue(cursorState, out float threshold))
					threshold = 0.36f;

				playerCursorMaterial.SetFloat("_Threshold", threshold);

				cursorImage.material = playerCursorMaterial;
				cursorImage.rectTransform.sizeDelta = new Vector2(sprite.rect.width * size_multiplier_x, sprite.rect.height * size_multiplier_y);
				cursorImage.color = Color.white;
			}
			else
			{
				RestoreCursor();
				DebugConsole.LogWarning($"UpdateActionImage: Sprite '{icon}' not found or material missing.");
			}
		}

		public void SetPlayerName(string newName)
		{
			playerName = newName;
			UpdateCursorText();
		}

	}
}
