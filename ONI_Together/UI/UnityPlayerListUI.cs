using System.Collections.Generic;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.UI.Components;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static ONI_Together.STRINGS.UI;

namespace ONI_Together.UI
{
	internal class UnityPlayerListUI : KMonoBehaviour
	{
		public static UnityPlayerListUI Instance;
		public static MultiToggle PlayersToggle;

		private const float RefreshInterval = 1f;
		private const float Width = 260f;
		private const float RowHeight = 34f;

		private static readonly Color BarColor = new Color32(126, 56, 90, 255);
		private static readonly Color BodyColor = new Color32(240, 240, 240, 245);
		private static readonly Color RowColor = new Color32(255, 255, 255, 255);
		private static readonly Color RowHoverColor = new Color32(226, 226, 232, 255);
		private static readonly Color TextColor = new Color32(40, 40, 40, 255);
		private static readonly Color SubTextColor = new Color32(110, 110, 110, 255);

		private RectTransform list;
		private readonly List<GameObject> rows = new();
		private float nextRefresh;

		public static void DestroyInstance()
		{
			if (Instance != null)
				Destroy(Instance.gameObject);
			Instance = null;
			PlayersToggle = null;
		}

		public static void InitToggle()
		{
			if (PlayersToggle == null)
				return;

			PlayersToggle.onClick = OnToggleClicked;
			PlayersToggle.ChangeState(0);
		}

		private static void OnToggleClicked()
		{
			if (!MultiplayerSession.InActiveSession)
			{
				PlayersToggle?.ChangeState(0);
				return;
			}

			if (Instance == null)
				Create();
			if (Instance != null)
				Instance.SetVisible(!Instance.gameObject.activeSelf);
		}

		private static void Create()
		{
			var canvas = GameObject.Find("ScreenSpaceOverlayCanvas");
			if (canvas == null)
				return;

			var root = Panel("MP_PlayerList", canvas.transform, BodyColor);
			var rect = root.rectTransform();
			rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
			rect.anchoredPosition = new Vector2(340f, -130f);
			rect.sizeDelta = new Vector2(Width, 0f);
			var layout = root.AddComponent<VerticalLayoutGroup>();
			layout.childControlWidth = layout.childControlHeight = true;
			layout.childForceExpandWidth = true;
			layout.childForceExpandHeight = false;
			layout.padding = new RectOffset(0, 0, 0, 6);
			layout.spacing = 4f;
			root.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

			Instance = root.AddComponent<UnityPlayerListUI>();
			Instance.Build();
			root.SetActive(false);
		}

		private void Build()
		{
			var bar = Panel("TopBar", transform, BarColor);
			bar.AddComponent<LayoutElement>().preferredHeight = 32f;
			var drag = bar.AddComponent<DraggablePanel>();
			drag.Target = transform;

			var title = Label("Title", bar.transform, MP_PLAYERLIST.TITLE, 16, Color.white, FontStyles.Bold);
			Stretch(title.rectTransform, new Vector2(10f, 0f), new Vector2(-36f, 0f));

			var close = Panel("Close", bar.transform, new Color(0f, 0f, 0f, 0.25f));
			var closeRect = close.rectTransform();
			closeRect.anchorMin = closeRect.anchorMax = closeRect.pivot = new Vector2(1f, 0.5f);
			closeRect.anchoredPosition = new Vector2(-4f, 0f);
			closeRect.sizeDelta = new Vector2(24f, 24f);
			close.AddComponent<Button>().onClick.AddListener(() => SetVisible(false));
			Stretch(Label("X", close.transform, "X", 14, Color.white, FontStyles.Bold).rectTransform, Vector2.zero, Vector2.zero).alignment = TextAlignmentOptions.Center;

			var listGo = new GameObject("List", typeof(RectTransform));
			listGo.transform.SetParent(transform, false);
			var listLayout = listGo.AddComponent<VerticalLayoutGroup>();
			listLayout.childControlWidth = listLayout.childControlHeight = true;
			listLayout.childForceExpandWidth = true;
			listLayout.childForceExpandHeight = false;
			listLayout.padding = new RectOffset(6, 6, 2, 0);
			listLayout.spacing = 3f;
			list = listGo.rectTransform();
		}

		private void SetVisible(bool visible)
		{
			gameObject.SetActive(visible);
			PlayersToggle?.ChangeState(visible ? 1 : 0);
			if (visible)
			{
				transform.SetAsLastSibling();
				Refresh();
			}
		}

		private void Update()
		{
			if (!MultiplayerSession.InActiveSession)
			{
				SetVisible(false);
				return;
			}

			if (Time.unscaledTime >= nextRefresh)
				Refresh();
		}

		private void Refresh()
		{
			nextRefresh = Time.unscaledTime + RefreshInterval;

			foreach (var row in rows)
				Destroy(row);
			rows.Clear();

			AddRow(Utils.GetLocalPlayerName() + MP_PLAYERLIST.YOU, string.Empty, CursorManager.Instance != null ? CursorManager.Instance.color : Color.white, null);

			var ids = new HashSet<ulong>(MultiplayerSession.ConnectedPlayers.Keys);
			ids.UnionWith(MultiplayerSession.PlayerCursors.Keys);
			ids.Remove(NetworkConfig.GetLocalID());

			foreach (ulong id in ids)
			{
				MultiplayerSession.PlayerCursors.TryGetValue(id, out var cursor);
				bool canJump = cursor != null && Grid.IsValidCell(Grid.PosToCell(cursor.transform.position));
				string name = cursor != null && !string.IsNullOrWhiteSpace(cursor.playerName) ? cursor.playerName : Utils.GetPlayerDisplayName(id);
				string where = canJump ? WorldName(cursor.transform.position) + "  ·  " + MP_PLAYERLIST.JUMP : MP_PLAYERLIST.NO_POSITION.ToString();
				Color color = cursor != null ? cursor.PlayerColor : Color.white;
				Vector3 target = canJump ? cursor.transform.position : default;
				AddRow(name, where, color, canJump ? () => JumpTo(target) : null);
			}
		}

		private void AddRow(string name, string where, Color color, System.Action onClick)
		{
			var row = Panel("Player", list, RowColor);
			row.AddComponent<LayoutElement>().preferredHeight = RowHeight;
			rows.Add(row);

			var stripe = Panel("Color", row.transform, color);
			var stripeRect = stripe.rectTransform();
			stripeRect.anchorMin = new Vector2(0f, 0f);
			stripeRect.anchorMax = new Vector2(0f, 1f);
			stripeRect.pivot = new Vector2(0f, 0.5f);
			stripeRect.sizeDelta = new Vector2(5f, 0f);

			var nameText = Label("Name", row.transform, name, 14, TextColor, FontStyles.Bold);
			Stretch(nameText.rectTransform, new Vector2(12f, string.IsNullOrEmpty(where) ? 0f : 14f), new Vector2(-6f, 0f));

			if (!string.IsNullOrEmpty(where))
			{
				var whereText = Label("Where", row.transform, where, 11, SubTextColor, FontStyles.Normal);
				Stretch(whereText.rectTransform, new Vector2(12f, 0f), new Vector2(-6f, -16f));
			}

			if (onClick == null)
				return;

			var button = row.AddComponent<Button>();
			var colors = button.colors;
			colors.highlightedColor = RowHoverColor;
			button.colors = colors;
			button.targetGraphic = row.GetComponent<Image>();
			button.onClick.AddListener(() => onClick());
		}

		private static GameObject Panel(string name, Transform parent, Color color)
		{
			var go = new GameObject(name, typeof(RectTransform));
			go.transform.SetParent(parent, false);
			go.AddComponent<Image>().color = color;
			return go;
		}

		private static TextMeshProUGUI Label(string name, Transform parent, string text, float size, Color color, FontStyles style)
		{
			var go = new GameObject(name, typeof(RectTransform));
			go.transform.SetParent(parent, false);
			var label = go.AddComponent<TextMeshProUGUI>();
			label.font = Localization.FontAsset;
			label.fontSize = size;
			label.fontStyle = style;
			label.color = color;
			label.text = text;
			label.alignment = TextAlignmentOptions.MidlineLeft;
			label.textWrappingMode = TextWrappingModes.NoWrap;
			label.overflowMode = TextOverflowModes.Ellipsis;
			label.raycastTarget = false;
			return label;
		}

		private static TextMeshProUGUI Stretch(RectTransform rect, Vector2 minOffset, Vector2 maxOffset)
		{
			rect.anchorMin = Vector2.zero;
			rect.anchorMax = Vector2.one;
			rect.offsetMin = minOffset;
			rect.offsetMax = maxOffset;
			return rect.GetComponent<TextMeshProUGUI>();
		}

		private static string WorldName(Vector3 position)
		{
			int cell = Grid.PosToCell(position);
			var world = ClusterManager.Instance?.GetWorld(Grid.WorldIdx[cell]);
			return world != null ? world.GetProperName() : string.Empty;
		}

		private static void JumpTo(Vector3 position)
		{
			CameraController.Instance?.SetTargetPos(position, 8f, true);
		}
	}
}
