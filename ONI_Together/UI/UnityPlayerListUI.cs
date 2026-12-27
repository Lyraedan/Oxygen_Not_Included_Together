using System.Collections.Generic;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.UI.Components;
using UnityEngine;
using UnityEngine.UI;
using UI.lib.UIcmp;
using static ONI_Together.STRINGS.UI;

namespace ONI_Together.UI
{
	internal class UnityPlayerListUI : KMonoBehaviour
	{
		public static UnityPlayerListUI Instance;
		public static MultiToggle PlayersToggle;

		private const float RefreshInterval = 1f;
		private const float Width = 260f;


		private RectTransform list;
		private GameObject rowPrefab;
		private readonly List<GameObject> rows = new();
		private float nextRefresh;
		private string shownRows;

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
			if (canvas == null || ModAssets.MP_Chatbox == null)
				return;

			var root = new GameObject("MP_PlayerList", typeof(RectTransform));
			root.transform.SetParent(canvas.transform, false);
			var background = root.AddComponent<Image>();
			if (ModAssets.MP_Chatbox.TryGetComponent(out Image chatBackground))
			{
				background.sprite = chatBackground.sprite;
				background.type = chatBackground.type;
				background.color = chatBackground.color;
			}
			var border = root.AddComponent<Outline>();
			border.effectColor = Color.black;
			border.effectDistance = new Vector2(2f, -2f);
			border.useGraphicAlpha = false;

			var rect = root.rectTransform();
			rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
			rect.anchoredPosition = new Vector2(340f, -130f);
			rect.sizeDelta = new Vector2(Width, 0f);
			var layout = root.AddComponent<VerticalLayoutGroup>();
			layout.childControlWidth = layout.childControlHeight = true;
			layout.childForceExpandWidth = true;
			layout.childForceExpandHeight = false;
			layout.padding = new RectOffset(0, 0, 0, 8);
			layout.spacing = 6f;
			root.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

			Instance = root.AddComponent<UnityPlayerListUI>();
			Instance.Build();
			root.SetActive(false);
		}

		private void Build()
		{
			var chat = ModAssets.MP_Chatbox.transform;
			var topBarPrefab = chat.Find("TopBar");
			var bar = Util.KInstantiateUI(topBarPrefab.gameObject, gameObject, true);
			bar.AddOrGet<LayoutElement>().preferredHeight = topBarPrefab.rectTransform().rect.height;
			bar.transform.Find("FilterButton")?.gameObject.SetActive(false);
			var closeButton = bar.transform.Find("CloseButton");
			foreach (var label in bar.GetComponentsInChildren<LocText>(true))
			{
				if (closeButton != null && label.transform.IsChildOf(closeButton))
					continue;
				label.key = string.Empty;
				label.text = MP_PLAYERLIST.TITLE;
			}
			if (closeButton != null)
				closeButton.gameObject.AddOrGet<FButton>().OnClick += () => SetVisible(false);
			bar.AddOrGet<DraggablePanel>().Target = transform;

			rowPrefab = chat.Find("ScrollArea/Content/MessagePrefab").gameObject;

			var listGo = new GameObject("List", typeof(RectTransform));
			listGo.transform.SetParent(transform, false);
			var listLayout = listGo.AddComponent<VerticalLayoutGroup>();
			listLayout.childControlWidth = listLayout.childControlHeight = true;
			listLayout.childForceExpandWidth = true;
			listLayout.childForceExpandHeight = false;
			listLayout.padding = new RectOffset(8, 8, 0, 0);
			listLayout.spacing = 6f;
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

			var ids = new HashSet<ulong>(MultiplayerSession.ConnectedPlayers.Keys);
			ids.UnionWith(MultiplayerSession.PlayerCursors.Keys);
			ids.Remove(NetworkConfig.GetLocalID());

			string localName = Utils.GetLocalPlayerName();
			Color localColor = CursorManager.Instance != null ? CursorManager.Instance.color : Color.white;
			var entries = new List<(ulong Id, string Name, string Where, Color Color, bool CanJump)>();
			foreach (ulong id in ids)
			{
				MultiplayerSession.PlayerCursors.TryGetValue(id, out var cursor);
				bool canJump = cursor != null && Grid.IsValidCell(Grid.PosToCell(cursor.transform.position));
				string name = cursor != null && !string.IsNullOrWhiteSpace(cursor.playerName) ? cursor.playerName : Utils.GetPlayerDisplayName(id);
				string where = canJump ? WorldName(cursor.transform.position) : string.Empty;
				entries.Add((id, name, where, cursor != null ? cursor.PlayerColor : Color.white, canJump));
			}

			// Rebuilding a row between mouse down and up would swallow the click
			string newRows = localName + localColor + string.Join("|", entries);
			if (newRows == shownRows)
				return;
			shownRows = newRows;

			foreach (var row in rows)
				Destroy(row);
			rows.Clear();

			AddRow(localName, string.Empty, MP_PLAYERLIST.YOU, localColor, null);
			foreach (var entry in entries)
			{
				ulong id = entry.Id;
				AddRow(entry.Name, entry.Where, entry.CanJump ? MP_PLAYERLIST.JUMP.ToString() : MP_PLAYERLIST.NO_POSITION.ToString(), entry.Color, entry.CanJump ? () => JumpTo(id) : null);
			}
		}

		private void AddRow(string name, string where, string action, Color color, System.Action onClick)
		{
			var row = Util.KInstantiateUI(rowPrefab, list.gameObject, false);
			var message = row.AddOrGet<ChatMessageContainer>();
			row.SetActive(true);
			message.SetValues(name, where, action, color);
			rows.Add(row);

			if (onClick != null)
				row.AddOrGet<FButton>().OnClick += onClick;
		}

		private static string WorldName(Vector3 position)
		{
			int cell = Grid.PosToCell(position);
			var world = ClusterManager.Instance?.GetWorld(Grid.WorldIdx[cell]);
			return world != null ? world.GetProperName() : string.Empty;
		}

		private static void JumpTo(ulong id)
		{
			if (MultiplayerSession.PlayerCursors.TryGetValue(id, out var cursor) && cursor != null)
				CameraController.Instance?.SetTargetPos(cursor.transform.position, 8f, true);
		}
	}
}
