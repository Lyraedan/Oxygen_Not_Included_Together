using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using ONI_Together.Networking.Transport.Relay;
using Shared.Networking.Dedicated;
using TMPro;
using UI.lib.UIcmp;
using UnityEngine;
using UnityEngine.UI;
using static ONI_Together.UI.DedicatedServerUI;

using T = ONI_Together.STRINGS.UI.MP_OVERLAY.CLIENT.RELAY.SERVERS;
using A = ONI_Together.STRINGS.UI.MP_OVERLAY.CLIENT.RELAY.ADMIN;
using W = ONI_Together.STRINGS.UI.MP_OVERLAY.CLIENT.RELAY.MODS_WINDOW;

namespace ONI_Together.UI
{
	// The mods window: the owner sets a rule per mod and uploads mods, players see what they need before they join
	internal partial class DedicatedServerScreen
	{
		// Hundreds of installed mods would make the list slow, a search finds the rest
		private const int MaxShownMods = 150;

		private enum Filter { All, Enabled, Workshop, Local, NotOnServer, Required, Missing }

		private readonly HashSet<string> _picked = new();
		private readonly Queue<KMod.Mod> _uploads = new();
		private readonly List<FInputField2> _modInputs = new();

		private GameObject _modsWindow;
		private Transform _modsBody;
		private ScrollRect _serverScroll, _localScroll;
		private LocText _uploadNote;
		private RectTransform _uploadBar;
		private int _uploadTotal;
		private bool _modsDirty, _modListFailed;
		private string _modSearch = string.Empty, _uploading;
		private Filter _localFilter = Filter.All, _playerFilter = Filter.All;
		private RelayManageConnection _modList;
		private ColonyModsFrame _colonyMods;

		private bool ModsOpen => _modsWindow != null;

		private void OpenMods()
		{
			CloseMods();
			_modsWindow = Box(_root, "Mods", new Color(0f, 0f, 0f, 0.7f), false);
			Fill(_modsWindow);
			GameObject window = Box(_modsWindow.transform, "Window", Window);
			Rect space = _root.GetComponent<RectTransform>().rect;
			window.GetComponent<RectTransform>().sizeDelta = new Vector2(space.width - 40f, space.height - 40f);
			window.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.8f);

			GameObject bar = Box(window.transform, "TitleBar", Pink);
			var barRect = Fill(bar);
			barRect.anchorMin = new Vector2(0f, 1f);
			barRect.offsetMin = new Vector2(0f, -TitleHeight);
			string name = (string)RelayAdminClient.State?["settings"]?["ServerName"];
			string title = name != null ? RelayProtocol.Plain(name) : _inGame ? (string)A.TITLE : NameOf(_selected);
			Fill(Text(bar.transform, string.Format(W.TITLE, title), 20f, Bright, TextAlignmentOptions.Center).gameObject, 60f, 0f, 60f);
			FButton close = Button(bar.transform, string.Empty, Kind.Primary, 0f, CloseMods);
			Cross(close.transform);
			var closeRect = Fill(close.gameObject);
			closeRect.anchorMin = new Vector2(1f, 0f);
			closeRect.offsetMin = new Vector2(-48f, 0f);

			GameObject body = Node(window.transform, "Body");
			Fill(body, 2f, 2f, 2f, TitleHeight);
			_modsBody = body.transform;
			if (!LoggedIn && !_inGame && _selected != null)
				AskModList();
			_modsDirty = true;
		}

		private void CloseMods()
		{
			_modList?.Close();
			_modList = null;
			_colonyMods = null;
			_modListFailed = false;
			_modInputs.Clear();
			_uploadNote = null;
			_serverScroll = _localScroll = null;
			if (_modsWindow != null)
				Destroy(_modsWindow);
			_modsWindow = null;
		}

		// Called every frame: uploads one picked mod after the other, the server takes one at a time
		private void UpdateMods()
		{
			_modList?.Poll();
			if (Managed == null)
				_uploads.Clear();
			else if (_uploads.Count > 0 && Managed.Transfer == null)
			{
				KMod.Mod next = _uploads.Dequeue();
				_uploading = next.label.title;
				Managed.UploadMod(next);
			}
			if (_uploadNote != null)
			{
				bool busy = Managed?.Transfer != null;
				_uploadNote.SetText(busy ? string.Format(W.UPLOADING, _uploading, _uploads.Count) + "   " + Managed.Transfer : string.Empty);
				// All picked mods together: the finished ones plus the share of the one on its way
				float done = busy ? (_uploadTotal - _uploads.Count - 1 + Managed.UploadProgress) / Mathf.Max(1, _uploadTotal) : 0f;
				_uploadBar.parent.gameObject.SetActive(busy);
				_uploadBar.anchorMax = new Vector2(Mathf.Clamp01(done), 1f);
			}
			if (_modsDirty && ModsOpen && !IsTyping)
				BuildModsWindow();
		}

		private void AskModList()
		{
			_modList?.Close();
			_colonyMods = null;
			_modListFailed = false;
			var connection = new RelayManageConnection { Proxy = _selected.Proxy };
			bool asked = false;
			connection.Changed += () =>
			{
				if (connection.Info == null || asked)
					return;
				asked = true;
				connection.RequestModList();
			};
			connection.ModListReceived += frame =>
			{
				if (_modList != connection)
					return;
				_colonyMods = frame;
				_modListFailed = frame == null && !connection.NeedsPassword;
				connection.Close();
				_modsDirty = true;
			};
			connection.Lost += () =>
			{
				if (_modList != connection)
					return;
				_modListFailed = _colonyMods == null;
				_modsDirty = true;
			};
			_modList = connection;
			connection.Connect(Target(_selected), _selected.Port);
		}

		private void BuildModsWindow()
		{
			_modsDirty = false;
			float server = _serverScroll != null ? _serverScroll.content.anchoredPosition.y : 0f;
			float local = _localScroll != null ? _localScroll.content.anchoredPosition.y : 0f;
			_modInputs.Clear();
			_uploadNote = null;
			_serverScroll = _localScroll = null;
			Clear(_modsBody);

			JObject state = LoggedIn ? RelayAdminClient.State : null;
			if (state != null)
				BuildModsAdmin(state);
			else
				BuildModsPlayer();

			Canvas.ForceUpdateCanvases();
			if (_serverScroll != null)
				_serverScroll.content.anchoredPosition = new Vector2(0f, server);
			if (_localScroll != null)
				_localScroll.content.anchoredPosition = new Vector2(0f, local);
		}

		private static Transform Column(Transform parent, string name, float flexible)
		{
			GameObject column = Vertical(Box(parent, name, DedicatedServerUI.Page, false), 0f);
			column.GetComponent<VerticalLayoutGroup>().childForceExpandHeight = false;
			Size(column, 200f, -1f, flexible);
			return column.transform;
		}

		private static (ScrollRect, Transform) ColumnScroll(Transform column)
		{
			var (scroll, content) = Scroll(column, 0f, 0);
			var element = scroll.gameObject.AddComponent<LayoutElement>();
			element.flexibleHeight = 1f;
			element.minHeight = element.preferredHeight = 50f;
			return (scroll, content);
		}

		private static FButton Small(Transform parent, string text, Kind kind, System.Action click, float width = 96f) => Button(parent, text, kind, width, click, 32f, 14f);

		private static KMod.Mod InstalledMod(Func<KMod.Mod, bool> match) =>
			Global.Instance.modManager.mods.Where(m => m.status == KMod.Mod.Status.Installed && match(m)).OrderByDescending(m => m.IsActive()).FirstOrDefault();

		private void BuildModsAdmin(JObject state)
		{
			GameObject columns = Horizontal(Node(_modsBody, "Columns"), 2f);
			Fill(columns);
			var group = columns.GetComponent<HorizontalLayoutGroup>();
			group.childForceExpandHeight = true;
			group.childForceExpandWidth = false;
			BuildServerMods(Column(columns.transform, "Server", 1.5f), state);
			// Uploading needs the manage connection of the main menu, in game the column only says so
			BuildLocalMods(Column(columns.transform, "Local", Managed != null ? 1f : 0.4f), state);
		}

		private void BuildServerMods(Transform column, JObject state)
		{
			string mode = (string)state["settings"]["ModCheck"];
			GameObject modes = Horizontal(RowBox(column, "Modes", Card), 8f, 12, 8);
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
				Button(modes.transform, label, id == mode ? Kind.Selected : Kind.Quiet, 80f, () => RelayAdminClient.Request("set", "ModCheck", id), 36f);
			}
			Note(column, description, Dim);

			var (scroll, list) = ColumnScroll(column);
			_serverScroll = scroll;
			var checkedMods = state["mods"] as JArray ?? new JArray();
			var uploaded = state["serverMods"] as JArray ?? new JArray();
			var ids = checkedMods.Select(m => (string)m["id"]).Concat(uploaded.Select(m => (string)m["id"])).Distinct().ToList();
			Transform rows = Fold(list, W.ON_SERVER, ids.Count.ToString());
			Note(rows, W.ON_SERVER_HELP, Dim);
			if (ids.Count == 0)
				Row(rows, (bool)state["modsKnown"] ? T.MODS_NONE : T.MODS_UNKNOWN, (bool)state["modsKnown"] ? null : T.MODS_UNKNOWN_HELP);

			foreach (string id in ids)
			{
				JToken check = checkedMods.FirstOrDefault(m => (string)m["id"] == id);
				JToken upload = uploaded.FirstOrDefault(m => (string)m["id"] == id);
				JToken any = check ?? upload;
				string title = RelayProtocol.Plain((string)any["title"]);
				ulong.TryParse((string)any["steam"], out ulong steam);
				bool outdated = (bool?)upload?["outdated"] == true;
				KMod.Mod local = Managed == null ? null : InstalledMod(m => m.staticID == id);

				var detail = new List<string> { RelayProtocol.Plain((string)any["version"]), steam != 0 ? (string)W.WORKSHOP : W.LOCAL };
				detail.Add(upload == null ? (string)W.NOT_UPLOADED : (bool)upload["enabled"] ? string.Format(W.ON_SERVER_SIZE, (long)upload["size"] / 1048576f) : (string)W.NOT_OFFERED);
				string text = string.Join("   ", detail.Where(d => d.Length > 0));
				if (outdated)
					text += "\n" + W.OUTDATED;
				else if (upload == null && steam == 0)
					text += "\n" + W.SAVE_NEEDS;

				// Name and details on top, the controls on their own line below, so long names keep their room
				GameObject card = Vertical(RowBox(rows, "Mod", Shade(rows)), 4f, 12, 6);
				GameObject texts = Vertical(Node(card.transform, "Texts"), 2f);
				Text(texts.transform, title, 16f, Bright);
				Text(texts.transform, text, 14f, Dim, TextAlignmentOptions.TopLeft, true);
				Transform controls = Horizontal(Node(card.transform, "Controls"), 6f).transform;
				if (check != null)
				{
					string rule = (string)check["rule"];
					foreach (var (value, label) in new (string, string)[] { ("required", W.REQUIRED), ("optional", W.OPTIONAL), ("ignored", W.IGNORE) })
						Small(controls, label, rule == value ? Kind.Selected : Kind.Quiet, () => RelayAdminClient.Request("set", "ModRule", $"{value}:{id}"), 90f);
				}
				Size(Node(controls, "Gap"), 0f, 1f, 1f);
				if (local != null && (upload == null || outdated))
					Small(controls, upload == null ? (string)T.UPLOAD : W.UPDATE, Kind.Primary, () => Queue(local));
				if (upload == null)
					continue;
				Text(controls, W.OFFER, 14f, Dim);
				Switch(controls, (bool)upload["enabled"], on => RelayAdminClient.Request("modenable", id, on.ToString()));
				Small(controls, T.DELETE, Kind.Row, () => Ask(string.Format(T.DELETE_TITLE, title), A.CONFIRM_MOD_DELETE, T.DELETE, true, "moddelete", id), 80f);
			}

			if (checkedMods.Any())
				Button(Row(rows, T.CLEAR_MODS_TITLE, T.CLEAR_MODS_HELP).transform, A.CLEAR_MODS, Kind.Row, 170f, () => Ask(T.CLEAR_MODS_TITLE, A.CONFIRM_CLEAR, A.CLEAR_MODS, true, "clearmods"));
		}

		private void Queue(KMod.Mod mod)
		{
			if (_uploads.Contains(mod))
				return;
			if (_uploads.Count == 0 && Managed?.Transfer == null)
				_uploadTotal = 0;
			_uploadTotal++;
			_uploads.Enqueue(mod);
		}

		private void BuildLocalMods(Transform column, JObject state)
		{
			GameObject head = Horizontal(Size(RowBox(column, "Head", SectionColor), -1f, 32f), 8f, 12, 0);
			Size(Text(head.transform, W.YOUR_MODS, 18f, Bright).gameObject, 40f, -1f, 1f);
			if (Managed == null)
			{
				Note(column, W.UPLOAD_IN_MENU, Dim);
				return;
			}

			List<KMod.Mod> installed = Global.Instance.modManager.mods
				.Where(m => m.status == KMod.Mod.Status.Installed && !RelayModSync.IsOwn(m) && !m.HasOnlyTranslationContent())
				.OrderBy(m => m.label.title, StringComparer.OrdinalIgnoreCase)
				.ToList();
			Text(head.transform, installed.Count.ToString(), 16f, Dim, TextAlignmentOptions.MidlineRight);
			Note(column, W.YOUR_MODS_HELP, Dim);

			var uploaded = (state["serverMods"] as JArray ?? new JArray()).ToDictionary(m => (string)m["id"], m => RelayProtocol.Plain((string)m["version"]));
			GameObject tools = Vertical(RowBox(column, "Tools", Card), 8f, 12, 8);
			FInputField2 search = Input(tools.transform, _modSearch, T.SEARCH, 64, TMP_InputField.ContentType.Standard);
			_modInputs.Add(search);
			// The buttons share the row instead of a fixed width each, which was wider than the column and pushed the search out of it
			GameObject filters = Horizontal(Node(tools.transform, "Filters"), 4f);
			filters.GetComponent<HorizontalLayoutGroup>().childForceExpandWidth = true;
			foreach (var (filter, label) in new (Filter, string)[] { (Filter.All, W.ALL), (Filter.Enabled, W.ENABLED), (Filter.Workshop, W.WORKSHOP), (Filter.Local, W.LOCAL), (Filter.NotOnServer, W.NOT_ON_SERVER) })
				Size(Small(filters.transform, label, filter == _localFilter ? Kind.Selected : Kind.Quiet, () =>
				{
					_localFilter = filter;
					_modsDirty = true;
				}, 56f).gameObject, -1f, -1f, 1f);

			var (scroll, list) = ColumnScroll(column);
			_localScroll = scroll;
			GameObject foot = Horizontal(RowBox(column, "Foot", Card), 8f, 12, 8);
			LocText picked = Text(foot.transform, string.Empty, 16f, Dim);
			Size(picked.gameObject, 40f, -1f, 1f);
			FButton upload = Button(foot.transform, T.UPLOAD, Kind.Primary, 150f, () =>
			{
				foreach (KMod.Mod mod in installed.Where(m => _picked.Contains(m.staticID)))
					Queue(mod);
				_picked.Clear();
				_modsDirty = true;
			}, 36f);
			GameObject track = Size(Box(column, "Progress", Field), -1f, 24f);
			GameObject fill = Box(track.transform, "Done", Pink);
			_uploadBar = Fill(fill);
			_uploadBar.anchorMax = new Vector2(0f, 1f);
			_uploadNote = Text(track.transform, string.Empty, 14f, Bright, TextAlignmentOptions.Center);
			Fill(_uploadNote.gameObject, 8f, 0f, 8f, 0f);
			track.SetActive(false);

			void Footer()
			{
				picked.SetText(string.Format(W.SELECTED, _picked.Count));
				upload.transform.GetComponentInChildren<LocText>().SetText(_picked.Count > 0 ? string.Format(W.UPLOAD_SELECTED, _picked.Count) : (string)T.UPLOAD);
				upload.SetInteractable(_picked.Count > 0);
			}

			void Rows()
			{
				Clear(list);
				var shown = installed.Where(m => (m.label.title ?? string.Empty).IndexOf(_modSearch, StringComparison.OrdinalIgnoreCase) >= 0 && _localFilter switch
				{
					Filter.Enabled => m.IsEnabledForActiveDlc(),
					Filter.Workshop => RelayModSync.SteamIdOf(m) != 0,
					Filter.Local => RelayModSync.SteamIdOf(m) == 0,
					Filter.NotOnServer => !uploaded.ContainsKey(m.staticID),
					_ => true,
				}).ToList();
				if (shown.Count == 0)
					Row(list, W.NO_MATCH);
				foreach (KMod.Mod mod in shown.Take(MaxShownMods))
				{
					string version = mod.packagedModInfo?.version ?? string.Empty;
					var detail = new List<string> { version, RelayModSync.SteamIdOf(mod) != 0 ? (string)W.WORKSHOP : W.LOCAL };
					if (!mod.IsEnabledForActiveDlc())
						detail.Add(W.DISABLED);
					if (uploaded.TryGetValue(mod.staticID, out string onServer))
						detail.Add(onServer == version ? (string)W.ON_SERVER_TAG : "<color=#F0C766>" + W.UPDATE + "</color>");
					GameObject row = Row(list, mod.label.title, string.Join("   ", detail.Where(d => d.Length > 0)));
					string id = mod.staticID;
					Switch(row.transform, _picked.Contains(id), on =>
					{
						if (on)
							_picked.Add(id);
						else
							_picked.Remove(id);
						Footer();
					});
				}
				if (shown.Count > MaxShownMods)
					Row(list, string.Format(W.MORE, shown.Count - MaxShownMods));
			}

			_picked.RemoveWhere(id => installed.All(m => m.staticID != id));
			Rows();
			Footer();
			search.AddListener(text =>
			{
				_modSearch = text.Trim();
				Rows();
			});
		}

		private void BuildModsPlayer()
		{
			GameObject page = Vertical(Node(_modsBody, "Player"), 0f);
			page.GetComponent<VerticalLayoutGroup>().childForceExpandHeight = false;
			Fill(page);
			Note(page.transform, W.PLAYER_HELP, Dim);

			ColonyModsFrame colony = _colonyMods;
			if (colony == null)
			{
				if (_modList?.NeedsPassword == true)
				{
					Note(page.transform, W.PASSWORD_HELP, Dim);
					GameObject form = Horizontal(RowBox(page.transform, "Password", Card), 8f, 12, 8);
					FInputField2 password = Input(form.transform, string.Empty, T.JOIN_PASSWORD, 128, TMP_InputField.ContentType.Password);
					_modInputs.Add(password);
					void Submit()
					{
						if (password.Text.Length == 0)
							return;
						RelayJoin.Set(Target(_selected), _selected.Port, password.Text);
						AskModList();
						_modsDirty = true;
					}
					password.OnSubmit.AddListener(_ => Submit());
					Button(form.transform, W.SHOW, Kind.Primary, 120f, Submit);
				}
				else
				{
					Note(page.transform, _modListFailed ? W.NO_ANSWER : W.LOADING, _modListFailed ? Warning : Dim);
				}
				return;
			}

			if (colony.Mode == ModCheckMode.Off)
				Note(page.transform, W.CHECK_OFF, Yellow);
			GameObject filters = Horizontal(RowBox(page.transform, "Filters", Card), 4f, 12, 8);
			foreach (var (filter, label) in new (Filter, string)[] { (Filter.All, W.ALL), (Filter.Required, W.REQUIRED_FILTER), (Filter.Missing, W.MISSING) })
				Small(filters.transform, label, filter == _playerFilter ? Kind.Selected : Kind.Quiet, () =>
				{
					_playerFilter = filter;
					_modsDirty = true;
				}, 110f);

			var (scroll, list) = ColumnScroll(page.transform);
			_serverScroll = scroll;
			var mods = colony.Mods
				.Where(m => !RelayMods.IsListed(m, colony.Ignored))
				.Select(m => (mod: m, required: colony.Mode == ModCheckMode.Strict || RelayMods.IsListed(m, colony.Strict), have: InstalledMod(k => RelayModSync.Is(k, m))))
				.ToList();
			if (!colony.Known)
				Row(list, T.MODS_UNKNOWN, T.MODS_UNKNOWN_HELP);
			else if (mods.Count == 0)
				Row(list, T.MODS_NONE);

			foreach (var (mod, required, have) in mods.Where(m => _playerFilter switch
			{
				Filter.Required => m.required,
				Filter.Missing => m.have == null,
				_ => true,
			}))
			{
				string where = have != null ? (have.IsEnabledForActiveDlc() ? (string)W.HAVE : W.TURN_ON)
					: colony.Offered.IndexOf(mod.StaticId) is int at && at >= 0 ? string.Format(W.FROM_SERVER, (at < colony.OfferedSizes.Count ? colony.OfferedSizes[at] : 0) / 1048576f)
					: mod.SteamId != 0 && SteamManager.Initialized ? (string)W.FROM_WORKSHOP
					: W.GET_YOURSELF;
				string tag = required ? "<color=#E6A0C2>" + W.REQUIRED + "</color>" : "<color=#B4B9CC>" + W.OPTIONAL + "</color>";
				string version = RelayProtocol.Plain(mod.Version);
				GameObject row = Row(list, RelayProtocol.Plain(mod.Title) + "   " + tag, (version.Length > 0 ? version + "   " : string.Empty) + where);
				ulong steam = mod.SteamId;
				if (steam != 0)
					Button(row.transform, W.VIEW_WORKSHOP, Kind.Normal, 190f, () => Application.OpenURL("https://steamcommunity.com/sharedfiles/filedetails/?id=" + steam));
				else
					Button(row.transform, W.NOT_WORKSHOP, Kind.Quiet, 190f, null).SetInteractable(false);
			}

			int missing = mods.Count(m => m.have == null);
			GameObject foot = Horizontal(RowBox(page.transform, "Foot", Card), 8f, 12, 8);
			Size(Text(foot.transform, missing == 0 ? (string)W.ALL_THERE : string.Format(W.MISSING_COUNT, missing), 16f, Dim).gameObject, 40f, -1f, 1f);
			Button(foot.transform, T.JOIN, Kind.Primary, 150f, () =>
			{
				CloseMods();
				Join(_selected);
			}, 40f);
		}
	}
}
