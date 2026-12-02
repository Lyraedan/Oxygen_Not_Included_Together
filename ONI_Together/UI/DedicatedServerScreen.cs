using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.Transport.Lan;
using ONI_Together.Networking.Transport.Relay;
using Shared.Networking.Dedicated;
using Shared.Profiling;
using TMPro;
using UI.lib.UIcmp;
using UnityEngine;
using UnityEngine.UI;
using static ONI_Together.UI.DedicatedServerUI;

using T = ONI_Together.STRINGS.UI.MP_OVERLAY.CLIENT.RELAY.SERVERS;
using A = ONI_Together.STRINGS.UI.MP_OVERLAY.CLIENT.RELAY.ADMIN;

namespace ONI_Together.UI
{
	internal class DedicatedServerScreen : FScreen
	{
		private enum View { Server, Add, Edit, Upload, Password }

		internal enum Tab { Overview, Saves, Players, Mods, Settings }

		private const int DefaultPort = 7777;
		private const float QuerySeconds = 10f;
		private const float StateSeconds = 2f;
		private const float MessageSeconds = 6f;
		private const float Width = 1180f;
		private const float Height = 760f;
		private const float SideWidth = 330f;
		private const int MaxShownSaves = 100;
		private const float RefreshSeconds = 1f;
		private const float TitleHeight = 36f;

		private static readonly int[] TickRates = { 20, 30, 60, 90, 120, 128 };
		private static readonly HashSet<string> Folded = new();

		private static DedicatedServerScreen _instance;

		private readonly Dictionary<DedicatedServerEntry, RelayManageConnection> _queries = new();
		private readonly Dictionary<DedicatedServerEntry, ManageInfoFrame> _infos = new();
		private readonly Dictionary<DedicatedServerEntry, int> _pings = new();
		private readonly Dictionary<DedicatedServerEntry, int> _otherVersion = new();
		private readonly HashSet<DedicatedServerEntry> _offline = new();
		private readonly HashSet<DedicatedServerEntry> _tried = new();
		private readonly List<FInputField2> _inputs = new();

		private Transform _side, _main, _root, _line;
		private ScrollRect _scroll;
		private GameObject _question, _message;
		private LocText _messageText;
		private System.Action _confirm;
		private DedicatedServerEntry _selected;
		private View _view;
		private Tab _tab;
		private bool _inGame, _cloud, _sideDirty, _mainDirty, _lineDirty;
		private string _shown = string.Empty, _error = string.Empty, _search = string.Empty, _place = string.Empty;
		private string _pendingPassword;
		private float _nextQuery, _nextState, _messageUntil, _refreshed = -RefreshSeconds;

		internal static RelayManageConnection Managed { get; private set; }

		private static List<DedicatedServerEntry> Servers => Configuration.Instance.Client.DedicatedServers;

		private static bool LoggedIn => RelayAdminClient.LoggedIn;

		private bool IsTyping => _inputs.Any(input => !input.IsNullOrDestroyed() && input.inputField.isFocused);

		internal static void Open() => Open(true);

		internal static void OpenList() => Open(false);

		private static void Open(bool inGame)
		{
			using var _ = Profiler.Scope();

			if (!_instance.IsNullOrDestroyed() && _instance._inGame != inGame)
			{
				Destroy(_instance.gameObject);
				_instance = null;
			}
			if (_instance.IsNullOrDestroyed())
			{
				GameObject root = Node(ModAssets.ParentScreen.transform, "DedicatedServerScreen");
				Fill(root);
				_instance = root.AddOrGet<DedicatedServerScreen>();
				_instance.Create(inGame);
			}
			_instance.ResetView();
			_instance.Show(true);
			_instance.ConsumeMouseScroll = true;
			_instance.transform.SetAsLastSibling();
		}

		private void ResetView()
		{
			foreach (DedicatedServerEntry server in Servers.Where(s => s.Address.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
			{
				server.Address = server.Address.Substring("https://".Length).Split('/')[0];
				server.Proxy = true;
			}
			foreach (DedicatedServerEntry twin in Servers.Where((a, i) => Servers.Take(i).Any(b => b.Address == a.Address && b.Port == a.Port)).ToList())
				Servers.Remove(twin);
			_view = !_inGame && Servers.Count == 0 ? View.Add : View.Server;
			if (_selected == null || !Servers.Contains(_selected))
				_selected = Servers.FirstOrDefault();
			_nextQuery = 0f;
			_error = string.Empty;
			_sideDirty = _mainDirty = true;
			if (_inGame)
				RelayAdminClient.Request("refresh");
		}

		private void Create(bool inGame)
		{
			_inGame = inGame;
			gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.5f);

			Rect space = transform.parent.GetComponent<RectTransform>().rect;
			float width = Mathf.Min(inGame ? Width - SideWidth : Width, space.width * 0.95f);
			float height = Mathf.Min(Height, space.height * 0.93f);
			GameObject window = Box(transform, "Window", Window);
			_root = window.transform;
			window.GetComponent<RectTransform>().sizeDelta = new Vector2(width, height);
			window.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.8f);

			GameObject bar = Box(_root, "TitleBar", Pink);
			var barRect = Fill(bar);
			barRect.anchorMin = new Vector2(0f, 1f);
			barRect.offsetMin = new Vector2(0f, -TitleHeight);
			Fill(Text(bar.transform, inGame ? A.TITLE : T.TITLE, 20f, Bright, TextAlignmentOptions.Center).gameObject, 60f, 0f, 60f);
			FButton close = Button(bar.transform, string.Empty, Kind.Primary, 0f, () => Show(false));
			Cross(close.transform);
			var closeRect = Fill(close.gameObject);
			closeRect.anchorMin = new Vector2(1f, 0f);
			closeRect.offsetMin = new Vector2(-48f, 0f);

			GameObject main = Node(_root, "Main");
			Fill(main, inGame ? 2f : SideWidth, 2f, 2f, TitleHeight);
			_main = main.transform;

			if (!inGame)
			{
				GameObject side = Box(_root, "Side", Side);
				var sideRect = Fill(side, 0f, 0f, 0f, TitleHeight - 2f);
				sideRect.anchorMax = new Vector2(0f, 1f);
				sideRect.offsetMax = new Vector2(SideWidth, 2f - TitleHeight);
				var (scroll, content) = Scroll(side.transform, 0f, 0);
				Fill(scroll.gameObject, 2f, 62f, 2f, 2f);
				_side = content;
				GameObject buttons = Horizontal(Node(side.transform, "Buttons"), 8f);
				var buttonsRect = Fill(buttons, 12f, 12f, 12f);
				buttonsRect.anchorMax = new Vector2(1f, 0f);
				buttonsRect.offsetMax = new Vector2(-12f, 52f);
				Button(buttons.transform, T.REFRESH, Kind.Normal, 110f, Refresh, 40f, 18f);
				Size(Button(buttons.transform, T.ADD_TITLE, Kind.Normal, 100f, () => Go(View.Add), 40f, 18f).gameObject, -1f, -1f, 1f);
			}

			_message = Box(_root, "Message", Pink);
			var messageRect = Fill(_message);
			messageRect.anchorMin = new Vector2(0.5f, 0f);
			messageRect.anchorMax = new Vector2(0.5f, 0f);
			messageRect.pivot = new Vector2(0.5f, 0f);
			messageRect.anchoredPosition = new Vector2(inGame ? 0f : SideWidth / 2f, 16f);
			messageRect.sizeDelta = new Vector2(Mathf.Min(680f, width - 40f), 48f);
			_messageText = Text(_message.transform, string.Empty, 16f, Bright, TextAlignmentOptions.Center);
			Fill(_messageText.gameObject, 16f, 2f, 16f, 2f);
			_message.SetActive(false);

			RelayAdminClient.OnLogin += OnLogin;
			RelayAdminClient.OnState += OnState;
		}

		public override void OnShow(bool show)
		{
			base.OnShow(show);
			if (show)
				return;
			CloseQuestion();
			StopQueries();
			StopManaging();
		}

		public override void OnCleanUp()
		{
			RelayAdminClient.OnLogin -= OnLogin;
			RelayAdminClient.OnState -= OnState;
			StopQueries();
			StopManaging();
			base.OnCleanUp();
		}

		public override void OnKeyDown(KButtonEvent e)
		{
			if (e.TryConsume(Action.Escape))
			{
				if (_question != null)
					CloseQuestion();
				else if (_view != View.Server && (_inGame || Servers.Count > 0))
					Go(View.Server);
				else
					Show(false);
			}
			base.OnKeyDown(e);
		}

		private void Update()
		{
			if (!isActiveAndEnabled || _root == null)
				return;

			Managed?.Poll();
			if (_message.activeSelf && Time.unscaledTime >= _messageUntil)
				_message.SetActive(false);
			if (!_inGame)
				UpdateQueries();

			if (LoggedIn && Time.unscaledTime >= _nextState && !IsTyping)
			{
				_nextState = Time.unscaledTime + StateSeconds;
				RelayAdminClient.Request("refresh");
				if (_inGame)
					BuildLine();
			}
			else if (!LoggedIn && _shown.Length > 0)
			{
				_shown = string.Empty;
				_mainDirty = true;
			}

			try
			{
				if (_sideDirty && _side != null)
					BuildSide();
				if (_lineDirty)
					BuildLine();
				_lineDirty = false;
				if (_mainDirty && !IsTyping)
					BuildMain();
			}
			catch (Exception ex)
			{
				_sideDirty = _mainDirty = false;
				DebugConsole.LogError($"[DedicatedServerScreen] {ex}");
			}
		}

		private void UpdateQueries()
		{
			foreach (var (server, query) in _queries.Select(q => (q.Key, q.Value)).ToList())
			{
				query.Poll();
				if (!query.PingKnown && !query.Failed)
					continue;

				_queries.Remove(server);
				query.Close();
				bool changed;
				int ping = query.Ping < 0 ? RelayManageConnection.SlowPing : query.Ping;
				if (query.Info != null)
				{
					_tried.Remove(server);
					changed = _offline.Contains(server) || !_infos.TryGetValue(server, out ManageInfoFrame old) || !old.ToBytes().SequenceEqual(query.Info.ToBytes());
					if (server.Proxy != query.Proxy)
					{
						server.Proxy = query.Proxy;
						Configuration.Instance.Save();
					}
					_infos[server] = query.Info;
					_pings[server] = ping;
					changed |= _otherVersion.Remove(server);
					_offline.Remove(server);
				}
				else if (query.OtherVersion >= 0)
				{
					_tried.Remove(server);
					changed = !_otherVersion.TryGetValue(server, out int version) || version != query.OtherVersion;
					_otherVersion[server] = query.OtherVersion;
					server.Proxy = query.Proxy;
					_infos.Remove(server);
					_offline.Remove(server);
				}
				else if (query.Busy)
				{
					continue;
				}
				else if (MayHaveProxy(server) && _tried.Add(server))
				{
					Query(server, !query.Proxy);
					continue;
				}
				else
				{
					_tried.Remove(server);
					changed = !_offline.Contains(server);
					_infos.Remove(server);
					_otherVersion.Remove(server);
					_offline.Add(server);
				}
				_sideDirty = true;
				_lineDirty |= server == _selected;
				if (changed && server == _selected && !LoggedIn && _view == View.Server)
					_mainDirty = true;
			}

			if (Time.unscaledTime < _nextQuery)
				return;
			_nextQuery = Time.unscaledTime + QuerySeconds;
			foreach (DedicatedServerEntry server in Servers.Where(s => !_queries.ContainsKey(s)).ToList())
				Query(server, server.Proxy);
		}

		private void Query(DedicatedServerEntry server, bool proxy)
		{
			var query = new RelayManageConnection { Proxy = proxy };
			_queries[server] = query;
			query.Connect(Target(server, proxy), server.Port);
		}

		// A server behind an HTTP reverse proxy answers on HTTPS only, so both ways are tried in turn.
		private static string Target(DedicatedServerEntry server) => Target(server, server.Proxy);

		private static string Target(DedicatedServerEntry server, bool proxy) => proxy ? "https://" + server.Address : server.Address;

		private static bool MayHaveProxy(DedicatedServerEntry server) =>
			server.Address.Contains('.') && !RelayTunnel.IsUrl(server.Address) && !System.Net.IPAddress.TryParse(server.Address, out _);

		// Forgets what is known, so that the bars show which servers have not answered yet
		private void Refresh()
		{
			if (Time.unscaledTime - _refreshed < RefreshSeconds)
				return;
			_refreshed = Time.unscaledTime;
			StopQueries();
			_infos.Clear();
			_pings.Clear();
			_otherVersion.Clear();
			_offline.Clear();
			_nextQuery = 0f;
			_sideDirty = _lineDirty = true;
			if (_view == View.Server && !LoggedIn)
				_mainDirty = true;
		}

		private void StopQueries()
		{
			foreach (RelayManageConnection query in _queries.Values)
				query.Close();
			_queries.Clear();
			_tried.Clear();
		}

		private void Go(View view)
		{
			_view = view;
			_error = string.Empty;
			_search = string.Empty;
			_mainDirty = _sideDirty = true;
			StopTyping();
		}

		private void Go(Tab tab)
		{
			_tab = tab;
			Go(View.Server);
		}

		private void StopTyping()
		{
			foreach (FInputField2 input in _inputs.Where(input => !input.IsNullOrDestroyed()))
				input.inputField.DeactivateInputField();
		}

		private void Say(string text, bool bad = false)
		{
			_messageText.SetText(text);
			_message.GetComponent<Image>().color = bad ? Red : Pink;
			_message.transform.SetAsLastSibling();
			_message.SetActive(true);
			_messageUntil = Time.unscaledTime + MessageSeconds;
		}

		private void Question(string title, string text, string yes, bool danger, System.Action confirmed)
		{
			CloseQuestion();
			_confirm = confirmed;
			_question = Box(_root, "Question", new Color(0f, 0f, 0f, 0.7f), false);
			Fill(_question);
			GameObject box = Box(_question.transform, "Box", Window);
			box.GetComponent<RectTransform>().sizeDelta = new Vector2(560f, 0f);
			box.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
			Vertical(box, 16f, 24, 24);
			Text(box.transform, title, 20f, Bright, TextAlignmentOptions.TopLeft, true);
			Text(box.transform, text, 16f, Dim, TextAlignmentOptions.TopLeft, true);
			GameObject buttons = Horizontal(Node(box.transform, "Buttons"), 8f, 0, 0, TextAnchor.MiddleRight);
			Button(buttons.transform, A.CANCEL, Kind.Quiet, 150f, CloseQuestion, 40f);
			Button(buttons.transform, yes, danger ? Kind.Danger : Kind.Primary, 210f, ConfirmQuestion, 40f);
		}

		private void ConfirmQuestion()
		{
			System.Action confirmed = _confirm;
			CloseQuestion();
			confirmed?.Invoke();
		}

		private void CloseQuestion()
		{
			_confirm = null;
			if (_question != null)
				Destroy(_question);
			_question = null;
		}

		private void Ask(string title, string text, string yes, bool danger, string command, string value = "") =>
			Question(title, text, yes, danger, () => RelayAdminClient.Request(command, value: value));

		private Transform Fold(Transform parent, string title, string count = null) => Section(parent, title, count, !Folded.Contains(title), open =>
		{
			if (open)
				Folded.Remove(title);
			else
				Folded.Add(title);
		});

		private void BuildSide()
		{
			_sideDirty = false;
			Clear(_side);
			Transform list = Fold(_side, T.MY_SERVERS, Servers.Count.ToString());
			foreach (DedicatedServerEntry server in Servers.ToList())
			{
				bool active = server == _selected && _view != View.Add;
				GameObject card = Size(RowBox(list, "Server", Card), -1f, 76f);
				Paint(card, active ? CardOn : Card, active ? CardOn : CardAlt).OnClick += () => Select(server);
				Horizontal(card, 12f, 14, 8);
				_infos.TryGetValue(server, out ManageInfoFrame info);
				var (reach, ping) = StatusOf(server);
				Bars(card.transform, reach, ping);
				GameObject texts = Vertical(Size(Node(card.transform, "Texts"), 40f, -1f, 1f), 2f);
				Text(texts.transform, NameOf(server), 18f, Bright);
				if (NameOf(server) != AddressOf(server))
					Text(texts.transform, AddressOf(server), 14f, Dim);
				Text(texts.transform, info != null ? string.Format(T.CARD, info.Players, info.MaxPlayers, info.Colony.Length > 0 ? info.Colony : (string)T.NO_COLONY) : _offline.Contains(server) ? T.OFFLINE : reach == Reach.OtherVersion ? string.Empty : (string)T.ASKING, 14f, Dim);
				Text(card.transform, PingText(reach, ping), 16f, PingColor(reach, ping), TextAlignmentOptions.MidlineRight);
			}
			if (Servers.Count == 0)
				Row(list, T.NONE);
		}

		private (Reach reach, int ping) StatusOf(DedicatedServerEntry server) =>
			_offline.Contains(server) ? (Reach.Offline, -1)
			: _otherVersion.ContainsKey(server) ? (Reach.OtherVersion, -1)
			: _infos.ContainsKey(server) ? (Reach.Online, _pings.TryGetValue(server, out int ping) ? ping : -1)
			: (Reach.Asking, -1);

		private static string PingText(Reach reach, int ping) => reach == Reach.Offline ? T.PING_OFFLINE : reach == Reach.OtherVersion ? T.OTHER_VERSION : ping >= RelayManageConnection.SlowPing ? string.Format(T.MS_OVER, RelayManageConnection.SlowPing) : ping >= 0 ? string.Format(T.MS, ping) : string.Empty;

		private void BuildLine()
		{
			if (_line == null)
				return;
			Clear(_line);
			var (reach, ping) = _inGame ? (Reach.Online, NetworkConfig.TransportClient?.GetPing() ?? -1) : LoggedIn && Managed != null ? (Reach.Online, Managed.Ping) : StatusOf(_selected);
			Bars(_line, reach, ping);
			if (PingText(reach, ping).Length > 0)
				Text(_line, PingText(reach, ping), 16f, PingColor(reach, ping));
			if (!_inGame)
				Text(_line, $"{AddressOf(_selected)}   {(reach == Reach.Online ? (string)T.ONLINE : reach == Reach.Asking ? (string)T.ASKING : string.Empty)}", 16f, Dim);
		}

		private static string AddressOf(DedicatedServerEntry server) => server.Proxy ? server.Address : $"{server.Address}:{server.Port}";

		private string NameOf(DedicatedServerEntry server)
		{
			if (_infos.TryGetValue(server, out ManageInfoFrame info) && info.ServerName.Length > 0)
				return info.ServerName;
			return server.Name.Length > 0 ? server.Name : AddressOf(server);
		}

		private void Select(DedicatedServerEntry server)
		{
			if (server != _selected)
				StopManaging();
			_selected = server;
			_tab = Tab.Overview;
			Go(View.Server);
		}

		private void BuildMain()
		{
			_mainDirty = false;
			string place = $"{_view}{_tab}{_cloud}{LoggedIn}{(_selected == null ? "" : AddressOf(_selected))}";
			float position = _scroll != null && place == _place ? _scroll.content.anchoredPosition.y : 0f;
			_place = place;
			_scroll = null;
			_inputs.Clear();
			Clear(_main);

			if (_view == View.Add)
				BuildAdd();
			else if (_view == View.Edit && _selected != null)
				BuildAdd(_selected);
			else if (_view == View.Password && _selected != null)
				BuildPassword(_selected);
			else if (_view == View.Upload && LoggedIn)
				BuildUpload();
			else if (_inGame || _selected != null)
				BuildServer();
			else
				BuildAdd();

			if (_scroll != null && position > 0f)
			{
				Canvas.ForceUpdateCanvases();
				_scroll.content.anchoredPosition = new Vector2(0f, position);
			}
		}

		private Transform Page(float bottom = 0f)
		{
			GameObject page = Vertical(Box(_main, "Page", DedicatedServerUI.Page, false), 0f);
			Fill(page, 0f, bottom);
			return page.transform;
		}

		// Rows reach the edges of the window, everything else keeps a distance
		private static GameObject Padded(Transform page, float spacing = 12f) => Vertical(Node(page, "Padded"), spacing, 20, 16);

		private Transform ScrollPage(Transform page)
		{
			var (scroll, content) = Scroll(page, 0f, 0);
			var element = scroll.gameObject.AddComponent<LayoutElement>();
			element.flexibleHeight = 1f;
			element.minHeight = 50f;
			element.preferredHeight = 50f;
			page.GetComponent<VerticalLayoutGroup>().childForceExpandHeight = false;
			_scroll = scroll;
			return content;
		}

		private FInputField2 NewInput(Transform parent, string value, string hint, int limit, TMP_InputField.ContentType type, float width = -1f)
		{
			FInputField2 input = Input(parent, value, hint, limit, type, width);
			_inputs.Add(input);
			return input;
		}

		private void BuildAdd(DedicatedServerEntry edited = null)
		{
			Transform page = Padded(Page()).transform;
			Text(page, edited != null ? T.EDIT_TITLE : T.ADD_TITLE, 28f, Bright);
			Text(page, T.ADD_HELP, 16f, Dim, TextAlignmentOptions.TopLeft, true);

			GameObject form = Vertical(Box(page, "Form", Card), 8f, 20, 16);
			Text(form.transform, T.ADDRESS, 16f, Dim);
			FInputField2 address = NewInput(form.transform, edited?.Address ?? string.Empty, T.ADDRESS_HINT, 253, TMP_InputField.ContentType.Standard);
			Text(form.transform, T.PORT, 16f, Dim);
			FInputField2 port = NewInput(form.transform, (edited?.Port ?? DefaultPort).ToString(), DefaultPort.ToString(), 5, TMP_InputField.ContentType.IntegerNumber);
			Text(form.transform, T.NAME, 16f, Dim);
			FInputField2 name = NewInput(form.transform, edited?.Name ?? string.Empty, T.NAME_HINT, 64, TMP_InputField.ContentType.Standard);
			LocText error = Text(form.transform, string.Empty, 16f, Warning);
			GameObject buttons = Horizontal(Node(form.transform, "Buttons"), 8f, 0, 0, TextAnchor.MiddleRight);
			if (Servers.Count > 0)
				Button(buttons.transform, A.CANCEL, Kind.Quiet, 150f, () => Go(View.Server), 40f);
			Button(buttons.transform, edited != null ? T.SAVE : T.ADD, Kind.Primary, 210f, () =>
			{
				string host = address.Text.Trim();
				int scheme = host.IndexOf("://", StringComparison.Ordinal);
				host = host.Substring(scheme < 0 ? 0 : scheme + 3).Split('/')[0];
				string portText = port.Text.Trim();
				int colon = host.LastIndexOf(':');
				if (colon > 0 && host.IndexOf(':') == colon)
				{
					portText = host.Substring(colon + 1);
					host = host.Substring(0, colon);
				}
				if (host.Length == 0 || host.Any(char.IsWhiteSpace) || !int.TryParse(portText, out int number) || number < 1 || number > 65535)
					error.SetText(T.INVALID_ADDRESS);
				else
				{
					if (edited != null)
						Forget(edited);
					Add(host, number, RelayProtocol.Plain(name.Text), edited);
				}
			}, 40f);
		}

		internal static void Add(string address, int port, string name = "", DedicatedServerEntry edited = null)
		{
			DedicatedServerEntry server = Servers.FirstOrDefault(s => s.Address == address && s.Port == port);
			if (server == null)
			{
				server = new DedicatedServerEntry { Address = address, Port = port };
				Servers.Add(server);
			}
			if (edited != null && server != edited)
				Servers.Remove(edited);
			server.Name = name;
			Configuration.Instance.Save();
			if (_instance.IsNullOrDestroyed())
				return;
			_instance._nextQuery = 0f;
			_instance.Select(server);
		}

		private void Forget(DedicatedServerEntry server)
		{
			StopManaging();
			_infos.Remove(server);
			_pings.Remove(server);
			_otherVersion.Remove(server);
			_offline.Remove(server);
			_tried.Remove(server);
			if (_queries.TryGetValue(server, out RelayManageConnection query))
				query.Close();
			_queries.Remove(server);
		}

		private void Remove(DedicatedServerEntry server)
		{
			Forget(server);
			Servers.Remove(server);
			Configuration.Instance.Save();
			ResetView();
		}

		private void BuildPassword(DedicatedServerEntry server)
		{
			Transform page = Padded(Page()).transform;
			Text(page, T.JOIN_PASSWORD_TITLE, 28f, Bright);
			Text(page, T.JOIN_PASSWORD_HELP, 16f, Dim, TextAlignmentOptions.TopLeft, true);
			GameObject row = Horizontal(Box(page, "Form", Card), 8f, 20, 16);
			FInputField2 password = NewInput(row.transform, string.Empty, T.JOIN_PASSWORD, 128, TMP_InputField.ContentType.Password);
			void Submit()
			{
				if (password.Text.Length == 0)
					return;
				RelayJoin.Set(Target(server), server.Port, password.Text);
				Join(server);
			}
			password.OnSubmit.AddListener(_ => Submit());
			Button(row.transform, A.CANCEL, Kind.Quiet, 120f, () => Go(View.Server));
			Button(row.transform, T.JOIN, Kind.Primary, 150f, Submit);
		}

		private void Join(DedicatedServerEntry server)
		{
			if (_infos.TryGetValue(server, out ManageInfoFrame info) && info.NeedsJoinPassword && !RelayJoin.Knows(Target(server), server.Port))
			{
				Go(View.Password);
				return;
			}
			Show(false);
			Connect(Target(server), server.Port);
		}

		internal static void Connect(string target, int port)
		{
			Configuration.Instance.Host.LanSettings.Transport = LanTransportType.LiteNetLib;
			Configuration.Instance.Client.LanSettings.Ip = target;
			Configuration.Instance.Client.LanSettings.Port = port;
			Configuration.Instance.Save();
			NetworkConfig.UpdateLanTransport();
			GameClient.ConnectToHost(ip: target, port: port);
		}

		internal static bool AskPassword(string target, int port)
		{
			DedicatedServerEntry server = Servers.FirstOrDefault(s => Target(s) == target && s.Port == port);
			if (server == null)
				return false;
			OpenList();
			_instance.Select(server);
			_instance.Go(View.Password);
			return true;
		}

		private void BuildServer()
		{
			Transform page = Page();
			JObject state = LoggedIn ? RelayAdminClient.State : null;
			ManageInfoFrame info = null;
			if (!_inGame)
				_infos.TryGetValue(_selected, out info);

			GameObject head = Horizontal(Box(page, "Head", Window, false), 8f, 16, 12);
			GameObject titles = Vertical(Size(Node(head.transform, "Titles"), 40f, -1f, 1f), 4f);
			string name = (string)state?["settings"]?["ServerName"];
			Text(titles.transform, name != null ? RelayProtocol.Plain(name) : _inGame ? A.TITLE : NameOf(_selected), 28f, Bright);
			_line = Horizontal(Node(titles.transform, "Line"), 10f).transform;
			BuildLine();
			if (!_inGame)
			{
				bool off = (_offline.Contains(_selected) || _otherVersion.ContainsKey(_selected)) && state == null;
				FButton join = Button(head.transform, T.JOIN, Kind.Primary, 150f, () => Join(_selected), 40f);
				join.SetInteractable(!off);
				Button(head.transform, T.EDIT, Kind.Quiet, 90f, () => Go(View.Edit), 40f);
				Button(head.transform, T.REMOVE, Kind.Quiet, 120f, () => Question(T.REMOVE_TITLE, string.Format(T.CONFIRM_REMOVE, NameOf(_selected)), T.REMOVE, true, () => Remove(_selected)), 40f);
			}

			if (state != null)
			{
				BuildTabs(page);
				BuildTab(page, state);
				return;
			}

			if (info != null)
			{
				Transform colony = Fold(page, T.TILE_COLONY);
				Pair(colony, T.COLONY_NAME, info.Colony.Length > 0 ? info.Colony : T.NO_COLONY);
				Pair(colony, T.TILE_CYCLE, info.Cycle > 0 ? info.Cycle.ToString() : "-");
				Pair(colony, A.PLAYERS, $"{info.Players} / {info.MaxPlayers}");
			}
			if (!_inGame && info == null)
			{
				GameObject note = Vertical(RowBox(page, "Note", Card), 8f, 16, 16);
				bool off = _offline.Contains(_selected);
				bool other = _otherVersion.TryGetValue(_selected, out int version);
				Text(note.transform, other ? T.OTHER_VERSION_TITLE : off ? T.OFFLINE_TITLE : T.ASKING, 20f, Bright);
				if (other)
					Text(note.transform, version > RelayProtocol.Version ? T.MOD_OLDER : T.SERVER_OLDER, 16f, Dim, TextAlignmentOptions.TopLeft, true);
				else if (off)
					Text(note.transform, T.OFFLINE_HELP, 16f, Dim, TextAlignmentOptions.TopLeft, true);
				return;
			}
			BuildLogin(page, info == null || info.HasPassword);
		}

		private static void Pair(Transform list, string label, string value)
		{
			GameObject row = Horizontal(Size(RowBox(list, "Pair", Shade(list)), -1f, 34f), 8f, 12, 0);
			Size(Text(row.transform, label, 16f, Dim).gameObject, 40f, -1f, 1f);
			Text(row.transform, value, 16f, Bright, TextAlignmentOptions.MidlineRight);
		}

		private static Color Shade(Transform list) => list.childCount % 2 == 0 ? Card : CardAlt;

		private void BuildLogin(Transform page, bool hasPassword)
		{
			GameObject card = Vertical(RowBox(page, "Login", Card), 8f, 16, 16);
			Text(card.transform, T.LOGIN_TITLE, 20f, Bright);
			Text(card.transform, hasPassword ? T.LOGIN_HELP : T.NO_PASSWORD_HELP, 16f, Dim, TextAlignmentOptions.TopLeft, true);
			if (!hasPassword)
				return;
			GameObject row = Horizontal(Node(card.transform, "Row"), 8f);
			FInputField2 password = NewInput(row.transform, string.Empty, A.PASSWORD_HINT, 128, TMP_InputField.ContentType.Password);
			FButton login = Button(row.transform, A.LOGIN, Kind.Normal, 170f, null);
			LocText status = Text(card.transform, _error, 16f, Warning);
			void Submit()
			{
				string text = password.Text;
				if (text.Length == 0)
					return;
				password.Text = string.Empty;
				status.color = Dim;
				status.SetText(A.CHECKING);
				login.SetInteractable(false);
				StartLogin(text);
			}
			login.OnClick += Submit;
			password.OnSubmit.AddListener(_ => Submit());
		}

		private void StartLogin(string password)
		{
			_error = string.Empty;
			if (_inGame)
			{
				if (!RelayAdminClient.Login(password))
					OnLost();
				return;
			}
			_pendingPassword = password;
			StartManaging(Target(_selected), _selected.Port, () =>
			{
				string pending = _pendingPassword;
				_pendingPassword = null;
				if (pending != null)
					RelayAdminClient.Login(pending);
			});
		}

		private void OnLogin(AdminLoginResult result)
		{
			if (this.IsNullOrDestroyed() || !gameObject.activeSelf)
				return;

			_error = result switch
			{
				AdminLoginResult.Ok => string.Empty,
				AdminLoginResult.Locked => A.LOCKED,
				AdminLoginResult.Disabled => A.DISABLED,
				_ => A.WRONG_PASSWORD,
			};
			_shown = string.Empty;
			_mainDirty = result != AdminLoginResult.Ok;
		}

		private void OnLost()
		{
			_error = T.NOT_REACHABLE;
			_view = View.Server;
			_mainDirty = _sideDirty = true;
		}

		private void OnState(JObject state)
		{
			if (this.IsNullOrDestroyed() || !gameObject.activeSelf)
				return;

			switch ((string)state["result"] ?? "ok")
			{
				case "ok":
				case "upload":
				case "download":
					break;
				case "uploaded":
					Say(T.UPLOADED);
					break;
				case "nohost":
					Say(A.NO_HOST, true);
					break;
				case "failed":
					Say(A.FAILED, true);
					break;
				case "full":
					Say(T.FULL, true);
					break;
				case "busy":
					Say(T.BUSY, true);
					break;
				default:
					Say(A.INVALID, true);
					break;
			}

			var stable = (JObject)state.DeepClone();
			stable.Remove("result");
			stable.Remove("transfer");
			foreach (JToken player in stable["players"] ?? new JArray())
				((JObject)player).Remove("ping");
			string signature = stable.ToString(Newtonsoft.Json.Formatting.None);
			if (signature == _shown)
				return;
			_shown = signature;
			if (_view != View.Upload)
				_mainDirty = true;
		}

		private void BuildTabs(Transform page)
		{
			GameObject row = Horizontal(Node(page, "Tabs"), -2f);
			row.GetComponent<HorizontalLayoutGroup>().childForceExpandWidth = true;
			foreach (var (tab, label) in new (Tab, string)[] { (Tab.Overview, T.TAB_OVERVIEW), (Tab.Saves, T.TAB_SAVES), (Tab.Players, A.PLAYERS), (Tab.Mods, T.TAB_MODS), (Tab.Settings, A.SETTINGS) })
				Button(row.transform, label, tab == _tab ? Kind.Selected : Kind.Quiet, 80f, () => Go(tab), 40f, 18f);
		}

		private void BuildTab(Transform page, JObject state)
		{
			switch (_tab)
			{
				case Tab.Overview:
					BuildOverview(page, state);
					break;
				case Tab.Saves:
					BuildSaves(page, state);
					break;
				case Tab.Players:
					BuildPlayers(page, state);
					break;
				case Tab.Mods:
					BuildMods(page, state);
					break;
				default:
					BuildSettings(page, (JObject)state["settings"]);
					break;
			}
		}

		private GameObject Row(Transform parent, string title, string detail = null)
		{
			GameObject row = Horizontal(RowBox(parent, "Row", Shade(parent)), 8f, 12, 6);
			row.AddComponent<LayoutElement>().minHeight = 48f;
			GameObject texts = Vertical(Size(Node(row.transform, "Texts"), 40f, -1f, 1f), 2f);
			Text(texts.transform, title, 16f, Bright);
			if (!string.IsNullOrEmpty(detail))
				Text(texts.transform, detail, 14f, Dim, TextAlignmentOptions.TopLeft, true);
			return row;
		}

		private void BuildOverview(Transform page, JObject state)
		{
			string colonyName = RelayProtocol.Plain((string)state["colony"]);
			var settings = (JObject)state["settings"];
			JToken host = state["players"].FirstOrDefault(p => (bool)p["host"]);
			Transform list = ScrollPage(page);

			Transform colony = Fold(list, T.TILE_COLONY);
			Pair(colony, T.COLONY_NAME, colonyName.Length > 0 ? colonyName : T.NO_COLONY);
			Pair(colony, T.TILE_CYCLE, (int)state["cycle"] > 0 ? (string)state["cycle"] : "-");
			Pair(colony, T.TILE_DUPLICANTS, (string)state["duplicants"]);
			if (colonyName.Length > 0 && (int)state["duplicants"] == 0)
				Note(colony, T.LOST, Warning);

			Transform session = Fold(list, T.SESSION);
			Pair(session, A.PLAYERS, $"{state["players"].Count()} / {settings["MaxLobbySize"]}");
			Pair(session, T.TILE_HOST, host != null ? PlayerName(host) : T.NOBODY);
			Pair(session, T.TILE_MODS, (bool)state["modsKnown"] ? state["mods"].Count().ToString() : "-");
			if (host == null)
				Note(session, T.NO_HOST_HELP, Dim);

			Transform server = Fold(list, T.SERVER);
			Button(Row(server, T.STOP_TITLE, T.STOP_HELP).transform, T.STOP, Kind.Row, 190f, () => Ask(T.STOP_TITLE, A.CONFIRM_STOP, T.STOP, true, "stop"));
			if (!_inGame)
				Button(Row(server, T.LOGOUT_TITLE, T.LOGOUT_HELP).transform, T.LOGOUT, Kind.Normal, 190f, () =>
				{
					StopManaging();
					_mainDirty = true;
				});
		}

		private static void Note(Transform list, string text, Color color) =>
			Text(Horizontal(RowBox(list, "Note", Shade(list)), 8f, 12, 8).transform, text, 16f, color, TextAlignmentOptions.TopLeft, true);

		private static string Time12(string utc) =>
			System.DateTime.TryParse(utc, CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out System.DateTime time) ? time.ToString("yyyy-MM-dd HH:mm") : utc;

		private void BuildSaves(Transform page, JObject state)
		{
			bool managing = Managed != null;
			if (Managed?.Transfer is { } transfer)
				Note(page, string.Format(T.TRANSFER, transfer), Green);

			Transform list = ScrollPage(page);
			Transform current = Fold(list, T.CURRENT);
			string colony = RelayProtocol.Plain((string)state["colony"]);
			GameObject now = colony.Length > 0 ? Row(current, colony, string.Format(T.CURRENT_INFO, (int)state["cycle"], (int)state["duplicants"])) : Row(current, T.NO_COLONY, T.NO_COLONY_HELP);
			Button(now.transform, A.SAVE_NOW, Kind.Primary, 120f, () => RelayAdminClient.Request("save")).SetInteractable(state["players"].Any(p => (bool)p["host"]));
			if (colony.Length > 0)
			{
				Button(now.transform, T.KEEP, Kind.Normal, 140f, () =>
				{
					RelayAdminClient.Request("keep");
					Say(T.KEPT);
				});
				if (managing)
					Button(now.transform, T.DOWNLOAD, Kind.Normal, 120f, () => Managed?.Download("current"));
			}

			var library = state["library"] as JArray ?? new JArray();
			Transform stored = Fold(list, T.LIBRARY, library.Count.ToString());
			if (library.Count == 0)
				Row(stored, T.LIBRARY_EMPTY);
			foreach (JToken save in library)
			{
				string id = (string)save["name"];
				string title = RelayProtocol.Plain(Path.GetFileNameWithoutExtension(id));
				GameObject row = Row(stored, title, string.Format(T.SAVE_INFO, (int)save["cycle"], (long)save["size"] / 1048576f, Time12((string)save["time"])));
				Button(row.transform, T.LOAD, Kind.Normal, 100f, () => Ask(string.Format(T.LOAD_TITLE, title), T.CONFIRM_LOAD, T.LOAD_YES, false, "load", id));
				AddStoredButtons(row.transform, id, title);
			}
			if (managing)
				Button(Row(stored, T.UPLOAD_SAVE, T.UPLOAD_HELP).transform, T.UPLOAD, Kind.Normal, 120f, () => Go(View.Upload));

			var backups = state["backups"] as JArray ?? new JArray();
			Transform kept = Fold(list, T.BACKUPS, backups.Count.ToString());
			if (backups.Count == 0)
				Row(kept, T.BACKUPS_EMPTY);
			foreach (JToken backup in backups)
			{
				string id = (string)backup["name"];
				string when = Time12((string)backup["time"]);
				GameObject row = Row(kept, when, string.Format(T.BACKUP_INFO, (int)backup["cycle"], id.StartsWith("backups/") ? T.BACKUP_AUTO : id.StartsWith("scheduled/") ? T.BACKUP_PLAN : T.BACKUP_CHANGE));
				Button(row.transform, A.RESTORE, Kind.Normal, 100f, () => Ask(T.RESTORE_TITLE, string.Format(A.CONFIRM_RESTORE, when), A.RESTORE, false, "restore", id));
				AddStoredButtons(row.transform, id, when);
			}
		}

		private void AddStoredButtons(Transform row, string id, string title)
		{
			if (Managed != null)
				Button(row, T.DOWNLOAD, Kind.Normal, 120f, () => Managed?.Download(id));
			Button(row, T.DELETE, Kind.Row, 90f, () => Ask(string.Format(T.DELETE_TITLE, title), T.CONFIRM_DELETE, T.DELETE, true, "delete", id));
		}

		private void BuildUpload()
		{
			Transform page = Page();
			Transform top = Padded(page).transform;
			GameObject head = Horizontal(Node(top, "Head"), 8f);
			Size(Text(head.transform, T.UPLOAD_TITLE, 28f, Bright).gameObject, 60f, 46f, 1f);
			Button(head.transform, T.BACK, Kind.Quiet, 130f, () => Go(Tab.Saves), 40f);

			bool cloudAvailable = SaveLoader.GetCloudSavesAvailable();
			GameObject places = Horizontal(Node(top, "Places"), 8f);
			Button(places.transform, T.LOCAL_SAVES, _cloud ? Kind.Quiet : Kind.Selected, 190f, () => SetPlace(false), 40f);
			FButton cloud = Button(places.transform, T.CLOUD_SAVES, _cloud ? Kind.Selected : Kind.Quiet, 190f, () => SetPlace(true), 40f);
			cloud.SetInteractable(cloudAvailable);
			FInputField2 search = NewInput(places.transform, _search, T.SEARCH, 64, TMP_InputField.ContentType.Standard);

			Transform list = ScrollPage(page);
			var files = SaveLoader.GetAllFiles(true, _cloud ? SaveLoader.SaveType.cloud : SaveLoader.SaveType.local);
			void Fill()
			{
				Clear(list);
				var shown = files.Where(f => f.path.IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
				if (shown.Count == 0)
					Row(list, T.NO_SAVES);
				foreach (SaveLoader.SaveFileEntry file in shown.Take(MaxShownSaves))
				{
					string name = Path.GetFileNameWithoutExtension(file.path);
					string folder = Path.GetFileName(Path.GetDirectoryName(file.path));
					bool auto = folder == "auto_save";
					if (auto)
						folder = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(file.path)));
					var size = new FileInfo(file.path);
					string detail = string.Format(T.FILE_INFO, RelayProtocol.Plain(folder), file.timeStamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), size.Exists ? size.Length / 1048576f : 0f) + (auto ? "   " + T.AUTOSAVE : "");
					Button(Row(list, RelayProtocol.Plain(name), detail).transform, T.UPLOAD, Kind.Normal, 130f, () =>
					{
						Go(Tab.Saves);
						Managed?.Upload(name, file.path);
					});
				}
				if (shown.Count > MaxShownSaves)
					Row(list, string.Format(T.MORE_SAVES, shown.Count - MaxShownSaves));
			}
			Fill();
			search.AddListener(text =>
			{
				_search = text.Trim();
				Fill();
			});
		}

		private void SetPlace(bool cloud)
		{
			_cloud = cloud;
			_mainDirty = true;
			StopTyping();
		}

		private static string PlayerName(JToken player)
		{
			string name = RelayProtocol.Plain((string)player["name"]);
			return name.Length > 0 ? name : string.Format(T.UNNAMED, (string)player["id"]);
		}

		private static string DiscordUser(string id, string name)
		{
			name = RelayProtocol.Plain(name);
			return name.Length > 0 ? string.Format(T.DISCORD_USER, name, id) : id;
		}

		private void BuildPlayers(Transform page, JObject state)
		{
			Transform list = ScrollPage(page);
			Transform connected = Fold(list, T.CONNECTED, $"{state["players"].Count()} / {state["settings"]["MaxLobbySize"]}");
			if (!state["players"].Any())
				Row(connected, T.NO_PLAYERS, T.NO_HOST_HELP);
			foreach (JToken player in state["players"])
			{
				string id = (string)player["id"];
				string name = PlayerName(player);
				bool host = (bool)player["host"];
				string discord = (string)player["discord"];
				string user = discord == "0" ? T.NO_DISCORD : DiscordUser(discord, (string)player["discordName"]);
				GameObject row = Row(connected, name, (host ? (string)T.IS_HOST : string.Format(T.PING, (int)player["ping"]) + ((long)player["upload"] > 0 ? string.Format(T.UPLOAD_RATE, (long)player["upload"] / 1048576f) : string.Empty)) + "\n" + user);
				if (discord != "0" && (bool)state["settings"]["WhitelistEnabled"] && state["whitelist"].All(p => (string)p["id"] != discord))
					Button(row.transform, T.ALLOW, Kind.Normal, 90f, () => RelayAdminClient.Request("allow", discord));
				if (host)
					continue;
				Button(row.transform, A.MAKE_HOST, Kind.Normal, 130f, () => Ask(T.HOST_TITLE, string.Format(A.CONFIRM_HOST, name), A.MAKE_HOST, false, "host", id));
				Button(row.transform, A.KICK, Kind.Row, 80f, () => Ask(T.KICK_TITLE, string.Format(A.CONFIRM_KICK, name), A.KICK, true, "kick", id));
				if (discord != "0")
					Button(row.transform, T.BAN, Kind.Row, 80f, () => Ask(T.BAN_TITLE, string.Format(T.CONFIRM_BAN, name), T.BAN, true, "ban", discord));
			}

			Transform allowed = Fold(list, T.WHITELIST, state["whitelist"].Count().ToString());
			AddSwitch(allowed, (JObject)state["settings"], "WhitelistEnabled", T.WHITELIST, T.WHITELIST_HELP);
			AddListed(allowed, state["whitelist"], "allow", "disallow", T.ALLOW, T.REMOVE);
			Transform banned = Fold(list, T.BANNED, state["banlist"].Count().ToString());
			Note(banned, T.BANNED_HELP, Dim);
			AddListed(banned, state["banlist"], "ban", "unban", T.BAN, T.UNBAN);
		}

		private void AddListed(Transform list, JToken listed, string add, string remove, string addLabel, string removeLabel)
		{
			GameObject form = Horizontal(RowBox(list, "Add", Shade(list)), 8f, 12, 6);
			FInputField2 input = NewInput(form.transform, string.Empty, T.DISCORD_ID, 20, TMP_InputField.ContentType.IntegerNumber);
			Button(form.transform, addLabel, Kind.Normal, 110f, () =>
			{
				_shown = string.Empty;
				RelayAdminClient.Request(add, input.Text.Trim());
			});
			foreach (JToken entry in listed)
			{
				string id = (string)entry["id"];
				Button(Row(list, DiscordUser(id, (string)entry["name"])).transform, removeLabel, Kind.Row, 110f, () => RelayAdminClient.Request(remove, id));
			}
		}

		private void BuildMods(Transform page, JObject state)
		{
			var settings = (JObject)state["settings"];
			string mode = (string)settings["ModCheck"];
			Transform list = ScrollPage(page);
			Transform content = list;
			Transform check = Fold(list, A.MOD_CHECK);
			GameObject modes = Horizontal(RowBox(check, "Modes", Shade(check)), 8f, 12, 6);
			modes.GetComponent<HorizontalLayoutGroup>().childForceExpandWidth = true;
			string description = string.Empty;
			foreach (var (id, label, text) in new (string, string, string)[]
			{
				(nameof(ModCheckMode.Off), A.MOD_CHECK_OFF, A.MOD_CHECK_OFF_DESC),
				(nameof(ModCheckMode.Warn), A.MOD_CHECK_WARN, A.MOD_CHECK_WARN_DESC),
				(nameof(ModCheckMode.Strict), A.MOD_CHECK_STRICT, A.MOD_CHECK_STRICT_DESC),
			})
			{
				if (id == mode)
					description = text;
				Button(modes.transform, label, id == mode ? Kind.Selected : Kind.Quiet, 100f, () => RelayAdminClient.Request("set", "ModCheck", id), 40f);
			}
			Note(check, description, Dim);

			list = Fold(list, A.MODS_TITLE, (bool)state["modsKnown"] ? state["mods"].Count().ToString() : null);
			if (!(bool)state["modsKnown"])
				Row(list, T.MODS_UNKNOWN, T.MODS_UNKNOWN_HELP);
			else if (!state["mods"].Any())
				Row(list, T.MODS_NONE);
			foreach (JToken mod in state["mods"])
			{
				string id = (string)mod["id"];
				GameObject row = Row(list, RelayProtocol.Plain((string)mod["title"]), RelayProtocol.Plain((string)mod["version"]));
				Switch(row.transform, !(bool)mod["ignored"], on => RelayAdminClient.Request("set", on ? "RequireMod" : "IgnoreMod", id));
			}
			if (state["mods"].Any())
				Button(Row(list, T.CLEAR_MODS_TITLE, T.CLEAR_MODS_HELP).transform, A.CLEAR_MODS, Kind.Row, 190f, () => Ask(T.CLEAR_MODS_TITLE, A.CONFIRM_CLEAR, A.CLEAR_MODS, true, "clearmods"));

			var uploaded = state["serverMods"] as JArray ?? new JArray();
			Transform offered = Fold(content, A.SERVER_MODS, uploaded.Count.ToString());
			Note(offered, A.SERVER_MODS_HELP, Dim);
			if (uploaded.Count == 0)
				Row(offered, A.SERVER_MODS_NONE);
			foreach (JToken mod in uploaded)
			{
				string id = (string)mod["id"];
				string title = RelayProtocol.Plain((string)mod["title"]);
				string info = string.Format(A.MOD_INFO, RelayProtocol.Plain((string)mod["version"]), (long)mod["size"] / 1048576f);
				GameObject row = Row(offered, title, (bool?)mod["outdated"] == true ? info + "\n" + A.MOD_OUTDATED : info);
				KMod.Mod installed = Managed == null ? null : Global.Instance.modManager.mods.FirstOrDefault(m => m.IsActive() && m.staticID == id);
				if (installed != null && (bool?)mod["outdated"] == true)
					Button(row.transform, T.UPLOAD, Kind.Primary, 120f, () => Managed?.UploadMod(installed));
				Switch(row.transform, (bool)mod["enabled"], on => RelayAdminClient.Request("modenable", id, on.ToString()));
				Button(row.transform, T.DELETE, Kind.Row, 90f, () => Ask(string.Format(T.DELETE_TITLE, title), A.CONFIRM_MOD_DELETE, T.DELETE, true, "moddelete", id));
			}

			if (Managed == null)
				return;
			if (Managed.Transfer is { } transfer)
				Note(offered, string.Format(T.TRANSFER, transfer), Green);
			Transform mine = Fold(content, A.UPLOAD_MOD);
			Note(mine, A.UPLOAD_MOD_HELP, Dim);
			foreach (KMod.Mod mod in Global.Instance.modManager.mods.Where(m => m.IsActive() && !RelayModSync.IsOwn(m) && !m.HasOnlyTranslationContent()))
				Button(Row(mine, mod.label.title, mod.packagedModInfo?.version).transform, T.UPLOAD, Kind.Normal, 120f, () => Managed?.UploadMod(mod));
		}

		private void BuildSettings(Transform page, JObject settings)
		{
			Transform list = ScrollPage(page);
			Transform server = Fold(list, T.SERVER);
			AddSetting(server, settings, "ServerName", A.SERVER_NAME, null, 64, false, 320f);
			AddSetting(server, settings, "MaxLobbySize", A.MAX_PLAYERS, "1 - 16", 2, true, 90f);
			AddSetting(server, settings, "TimeoutSeconds", A.TIMEOUT, "5 - 120", 3, true, 90f);
			AddSetting(server, settings, "SaveBackupCount", A.BACKUPS_KEPT, "0 - 100", 3, true, 90f);
			AddSwitch(server, settings, "DiscoveryEnabled", A.DISCOVERY, T.DISCOVERY_HELP);

			bool hasPassword = (bool)settings["JoinPassword"];
			GameObject passwordRow = Row(server, T.JOIN_PASSWORD, hasPassword ? T.JOIN_PASSWORD_ON : T.JOIN_PASSWORD_OFF);
			FInputField2 password = NewInput(passwordRow.transform, string.Empty, T.JOIN_PASSWORD, 128, TMP_InputField.ContentType.Password, 220f);
			Button(passwordRow.transform, T.SET, Kind.Normal, 80f, () => RelayJoin.SetOnServer(password.Text));
			if (hasPassword)
				Button(passwordRow.transform, T.TURN_OFF, Kind.Row, 110f, () => RelayAdminClient.Request("set", "JoinPassword"));

			Transform plan = Fold(list, T.PLAN);
			AddSetting(plan, settings, "BackupIntervalMinutes", T.BACKUP_EVERY, T.BACKUP_EVERY_HELP, 5, true, 90f);
			AddSetting(plan, settings, "BackupKeepDays", T.BACKUP_DAYS, "1 - 365", 3, true, 90f);
			AddSetting(plan, settings, "RestartTimes", T.RESTART_AT, T.RESTART_AT_HELP, 160, false, 260f);

			Transform lobby = Fold(list, T.LOBBY);
			AddSetting(lobby, settings, "HardSyncInterval", T.HARD_SYNC, T.HARD_SYNC_HELP, 4, true, 90f);
			Stepper(Row(lobby, T.TICK_RATE).transform, TickRates, (int)settings["GameTickRate"], T.TPS, rate => RelayAdminClient.Request("set", "GameTickRate", rate.ToString()));
			AddSwitch(lobby, settings, "PauseOnDisconnect", T.PAUSE_ON_DISCONNECT, T.PAUSE_ON_DISCONNECT_HELP);
			AddSwitch(lobby, settings, "PreferFastestHost", A.FASTEST_HOST, T.FASTEST_HOST_HELP);
		}

		private void AddSetting(Transform list, JObject settings, string key, string label, string detail, int limit, bool number, float width)
		{
			GameObject row = Row(list, label, detail);
			FInputField2 input = NewInput(row.transform, (string)settings[key], string.Empty, limit, number ? TMP_InputField.ContentType.IntegerNumber : TMP_InputField.ContentType.Standard, width);
			string before = input.Text;
			input.inputField.onEndEdit.AddListener(text =>
			{
				if (text == before)
					return;
				before = text;
				_shown = string.Empty;
				RelayAdminClient.Request("set", key, text);
			});
		}

		private void AddSwitch(Transform list, JObject settings, string key, string label, string detail) =>
			Switch(Row(list, label, detail).transform, (bool)settings[key], on => RelayAdminClient.Request("set", key, on ? "true" : "false"));

		internal static void StartManaging(string address, int port, System.Action ready)
		{
			StopManaging();
			RelayAdminClient.Reset();
			var connection = new RelayManageConnection();
			Managed = connection;
			RelayAdminClient.Link = connection.Send;
			RelayAdminClient.OnState += connection.OnState;
			connection.Changed += () =>
			{
				if (connection.Info != null && ready != null)
				{
					System.Action open = ready;
					ready = null;
					open();
				}
				if (!_instance.IsNullOrDestroyed() && LoggedIn && _instance._tab == Tab.Saves && _instance._view == View.Server)
					_instance._mainDirty = true;
			};
			connection.Lost += () =>
			{
				if (Managed != connection)
					return;
				StopManaging();
				if (!_instance.IsNullOrDestroyed())
					_instance.OnLost();
			};
			connection.Downloaded += OnDownloaded;
			connection.Connect(address, port);
		}

		internal static void StopManaging()
		{
			RelayManageConnection connection = Managed;
			Managed = null;
			if (connection == null)
				return;
			RelayAdminClient.OnState -= connection.OnState;
			connection.Close();
			RelayAdminClient.Link = null;
			RelayAdminClient.Reset();
		}

		private static void OnDownloaded(string name, byte[] data)
		{
			try
			{
				string folder = Path.Combine(SaveLoader.GetSavePrefixAndCreateFolder(), name);
				Directory.CreateDirectory(folder);
				string path = Path.Combine(folder, name + ".sav");
				for (int i = 2; File.Exists(path); i++)
					path = Path.Combine(folder, $"{name} ({i}).sav");
				File.WriteAllBytes(path, data);
				if (!_instance.IsNullOrDestroyed())
					_instance.Say(string.Format(T.DOWNLOADED, Path.GetFileNameWithoutExtension(path)));
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
				DebugConsole.LogError($"[DedicatedServerScreen] {ex.Message}");
				if (!_instance.IsNullOrDestroyed())
					_instance.Say(T.DOWNLOAD_FAILED, true);
			}
		}

		internal static string Test(string[] a)
		{
			switch (a.Length > 1 ? a[1] : string.Empty)
			{
				case "open": OpenList(); break;
				case "ingame": Open(); break;
				case "add": Add(a[2], int.Parse(a[3])); break;
				case "manage": StartManaging(a[2], int.Parse(a[3]), null); break;
				case "upload": Managed?.Upload(a[2], string.Join(" ", a.Skip(3))); break;
				case "download": Managed?.Download(string.Join(" ", a.Skip(2))); break;
				case "view": _instance?.Go((View)Enum.Parse(typeof(View), a[2])); break;
				case "tab": _instance?.Go((Tab)Enum.Parse(typeof(Tab), a[2])); break;
				case "login": _instance?.StartLogin(a[2]); break;
				case "ask": _instance?.Question(string.Format(T.LOAD_TITLE, "The Gentle Lab"), T.CONFIRM_LOAD, T.LOAD_YES, false, () => { }); break;
				case "menu": UnityMultiplayerScreen.OpenFromMainMenu(); break;
				case "confirm": _instance?.ConfirmQuestion(); break;
				case "focus": _instance?._inputs.Last(input => !input.IsNullOrDestroyed()).ExternalStartEditing(); break;
				case "password": RelayJoin.Set(Target(_instance._selected), _instance._selected.Port, a[2]); break;
				case "close": _instance?.Show(false); break;
				case "joinselected": _instance?.Join(_instance._selected); break;
			}
			return $"managing={Managed != null} loggedIn={LoggedIn} transfer={Managed?.Transfer} {Managed?.Info?.Colony} {_instance?._error}";
		}
	}
}
