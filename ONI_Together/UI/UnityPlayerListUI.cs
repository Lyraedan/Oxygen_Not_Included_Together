using System.Collections.Generic;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.UI.Components;
using UI.lib.UI.FUI;
using UI.lib.UIcmp;
using UnityEngine;
using static ONI_Together.STRINGS.UI;

namespace ONI_Together.UI
{
	internal class UnityPlayerListUI : KScreen
	{
		public static UnityPlayerListUI Instance;
		public static MultiToggle PlayersToggle;

		private const float RefreshInterval = 1f;

		private GameObject itemContainer;
		private ChatMessageContainer rowPrefab;
		private readonly List<GameObject> rows = new();
		private float nextRefresh;
		private bool init;

		public static void DestroyInstance()
		{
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

			InitScreen();
			if (Instance != null)
				Instance.Show(!Instance.gameObject.activeSelf);
		}

		private static void InitScreen()
		{
			if (Instance != null)
				return;

			var parentCanvas = GameObject.Find("ScreenSpaceOverlayCanvas");
			if (parentCanvas == null)
				return;

			Instance = Util.KInstantiateUI<UnityPlayerListUI>(ModAssets.MP_Chatbox, parentCanvas, true);
			if (Instance == null)
				return;

			Instance.transform.SetSiblingIndex(4);
			Instance.Init();
			Instance.Show(false);
		}

		public override void OnPrefabInit()
		{
			base.OnPrefabInit();
			Init();
		}

		private void Init()
		{
			if (init)
				return;
			init = true;

			transform.Find("TextInput")?.gameObject.SetActive(false);
			transform.Find("TopBar/FilterButton")?.gameObject.SetActive(false);
			foreach (var label in transform.Find("TopBar").GetComponentsInChildren<LocText>(true))
			{
				if (label.transform.IsChildOf(transform.Find("TopBar/CloseButton")))
					continue;
				label.key = string.Empty;
				label.text = MP_PLAYERLIST.TITLE;
			}

			var close = transform.Find("TopBar/CloseButton").gameObject.AddOrGet<FButton>();
			close.OnClick += () => Show(false);

			var drag = transform.Find("TopBar").gameObject.AddOrGet<DraggablePanel>();
			drag.Target = transform;
			var resize = transform.Find("ResizeKnob").gameObject.AddOrGet<ResizeDragKnob>();
			resize.Target = transform;

			itemContainer = transform.Find("ScrollArea/Content").gameObject;
			rowPrefab = transform.Find("ScrollArea/Content/MessagePrefab").gameObject.AddOrGet<ChatMessageContainer>();
			rowPrefab.gameObject.SetActive(false);

			var rect = transform.rectTransform();
			rect.sizeDelta = new Vector2(Mathf.Min(rect.sizeDelta.x, 320f), Mathf.Min(rect.sizeDelta.y, 260f));
		}

		public override void Show(bool show = true)
		{
			base.Show(show);
			PlayersToggle?.ChangeState(show ? 1 : 0);
			if (show)
				Refresh();
		}

		private void Update()
		{
			if (!gameObject.activeSelf)
				return;

			if (!MultiplayerSession.InActiveSession)
			{
				Show(false);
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

			AddRow(Utils.GetLocalPlayerName() + MP_PLAYERLIST.YOU, string.Empty, string.Empty, Color.white, null);

			var ids = new HashSet<ulong>(MultiplayerSession.ConnectedPlayers.Keys);
			ids.UnionWith(MultiplayerSession.PlayerCursors.Keys);
			ids.Remove(NetworkConfig.GetLocalID());

			foreach (ulong id in ids)
			{
				MultiplayerSession.PlayerCursors.TryGetValue(id, out var cursor);
				bool canJump = cursor != null && Grid.IsValidCell(Grid.PosToCell(cursor.transform.position));
				string name = cursor != null && !string.IsNullOrWhiteSpace(cursor.playerName) ? cursor.playerName : Utils.GetPlayerDisplayName(id);
				string where = canJump ? WorldName(cursor.transform.position) : MP_PLAYERLIST.NO_POSITION.ToString();
				Color color = cursor != null ? cursor.PlayerColor : Color.white;
				Vector3 target = canJump ? cursor.transform.position : default;
				AddRow(name, where, canJump ? MP_PLAYERLIST.JUMP.ToString() : string.Empty, color, canJump ? () => JumpTo(target) : null);
			}
		}

		private void AddRow(string name, string where, string action, Color color, System.Action onClick)
		{
			var row = Util.KInstantiateUI<ChatMessageContainer>(rowPrefab.gameObject, itemContainer, true);
			row.SetValues(name, where, action, color);
			if (onClick != null)
				row.gameObject.AddOrGet<FButton>().OnClick += onClick;
			rows.Add(row.gameObject);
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

		public override void OnKeyDown(KButtonEvent e)
		{
			if (e.TryConsume(Action.Escape))
			{
				Show(false);
				return;
			}
			base.OnKeyDown(e);
		}
	}
}
