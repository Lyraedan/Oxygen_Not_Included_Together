using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking.Transport.Relay;
using ONI_Together.UI.lib.FUI;
using Shared.Helpers;
using Shared.Networking.Dedicated;
using Shared.Profiling;
using UI.lib.UI.FUI;
using UI.lib.UIcmp;
using UnityEngine;
using UnityEngine.UI;

using AdminText = ONI_Together.STRINGS.UI.MP_OVERLAY.CLIENT.RELAY.ADMIN;

namespace ONI_Together.UI
{
	internal class DedicatedServerLoginScreen : FScreen
	{
		private static DedicatedServerLoginScreen _instance;

		private LocText _status;
		private FInputField2 _password;
		private PasswordInputToggle _visibility;
		private FButton _confirm;

		internal static void Open()
		{
			using var _ = Profiler.Scope();

			if (_instance.IsNullOrDestroyed())
			{
				var screen = Util.KInstantiateUI(ModAssets.MP_PW_Dialogue, ModAssets.ParentScreen, true);
				_instance = screen.AddOrGet<DedicatedServerLoginScreen>();
				_instance.Init();
			}
			_instance._password.Text = string.Empty;
			_instance._visibility.SetPasswordVisibility(false);
			_instance._confirm.SetInteractable(true);
			_instance._status.SetText(AdminText.PASSWORD_TITLE);
			_instance.Show(true);
			_instance.ConsumeMouseScroll = true;
			_instance.transform.SetAsLastSibling();
		}

		private void Init()
		{
			transform.Find("TopBar/CloseButton").gameObject.AddOrGet<FButton>().OnClick += () => Show(false);
			SetLabel(transform.Find("TopBar"), AdminText.TITLE);

			_password = transform.Find("HostMenu/PasswordInput").FindOrAddComponent<FInputField2>();
			_password.Text = string.Empty;
			_password.inputField.placeholder?.GetComponent<LocText>()?.SetText(AdminText.PASSWORD_HINT);
			_visibility = transform.Find("HostMenu/PasswordInput/TogglePasswordVis").gameObject.AddOrGet<PasswordInputToggle>();
			_visibility.InitEyeToggle(_password);
			_status = transform.Find("HostMenu/PasswordTitle").gameObject.GetComponent<LocText>();

			_confirm = transform.Find("HostMenu/Buttons/Confirm").gameObject.AddOrGet<FButton>();
			_confirm.OnClick += Submit;
			SetLabel(_confirm.transform, AdminText.LOGIN);
			FButton cancel = transform.Find("HostMenu/Buttons/Cancel").gameObject.AddOrGet<FButton>();
			cancel.OnClick += () => Show(false);
			SetLabel(cancel.transform, AdminText.CANCEL);

			RelayAdminClient.OnLogin += OnLogin;
		}

		public override void OnCleanUp()
		{
			RelayAdminClient.OnLogin -= OnLogin;
			base.OnCleanUp();
		}

		internal static void SetLabel(Transform parent, string text) => parent.GetComponentInChildren<LocText>(true)?.SetText(text);

		private void Submit()
		{
			string password = _password.Text;
			_password.Text = string.Empty;
			if (password.Length == 0)
				return;

			_status.SetText(AdminText.CHECKING);
			_confirm.SetInteractable(false);
			if (!RelayAdminClient.Login(password))
				Show(false);
		}

		private void OnLogin(AdminLoginResult result)
		{
			if (this.IsNullOrDestroyed())
				return;

			_confirm.SetInteractable(true);
			switch (result)
			{
				case AdminLoginResult.Ok:
					Show(false);
					DedicatedServerScreen.Open();
					return;
				case AdminLoginResult.Locked:
					_status.SetText(Utils.ColorText(AdminText.LOCKED, Color.red));
					break;
				case AdminLoginResult.Disabled:
					_status.SetText(Utils.ColorText(AdminText.DISABLED, Color.red));
					break;
				default:
					_status.SetText(Utils.ColorText(AdminText.WRONG_PASSWORD, Color.red));
					break;
			}
		}

		public override void OnKeyDown(KButtonEvent e)
		{
			if (e.TryConsume(Action.Escape))
				Show(false);
			base.OnKeyDown(e);
		}
	}

	internal class DedicatedServerScreen : FScreen
	{
		private const float RefreshSeconds = 2f;

		private static DedicatedServerScreen _instance;

		private GameObject _content, _togglePrefab, _cyclePrefab, _inputPrefab, _buttonPrefab;
		private readonly List<GameObject> _rows = new();
		private readonly List<FInputField2> _inputs = new();
		private string _shown = string.Empty;
		private float _nextRefresh;

		internal static void Open()
		{
			using var _ = Profiler.Scope();

			if (!RelayAdminClient.LoggedIn)
			{
				DedicatedServerLoginScreen.Open();
				return;
			}

			if (_instance.IsNullOrDestroyed())
			{
				var screen = Util.KInstantiateUI(ModAssets.MP_ScreenPrefab, ModAssets.ParentScreen, true);
				_instance = screen.AddOrGet<DedicatedServerScreen>();
				_instance.Init();
			}
			_instance._shown = string.Empty;
			_instance.Show(true);
			_instance.ConsumeMouseScroll = true;
			_instance.transform.SetAsLastSibling();
			RelayAdminClient.Request("refresh");
		}

		private void Init()
		{
			foreach (string name in new[] { "MainMenu", "HostMenu", "LobbyList", "MainSpacer" })
				transform.Find(name)?.gameObject.SetActive(false);

			GameObject panel = transform.Find("AdditionalHostSettings").gameObject;
			panel.SetActive(true);
			transform.Find("TopBar/CloseButton").gameObject.AddOrGet<FButton>().OnClick += () => Show(false);
			DedicatedServerLoginScreen.SetLabel(transform.Find("TopBar"), AdminText.TITLE);

			_content = transform.Find("AdditionalHostSettings/ScrollArea/Content").gameObject;
			_togglePrefab = _content.transform.Find("TogglePrefab").gameObject;
			_cyclePrefab = _content.transform.Find("SwitchPrefab").gameObject;
			_inputPrefab = _content.transform.Find("NumInputPrefab").gameObject;
			_buttonPrefab = transform.Find("HostMenu/Buttons/Cancel").gameObject;
			foreach (LocText title in panel.GetComponentsInChildren<LocText>(true).Where(text => !text.transform.IsChildOf(_content.transform)))
				title.SetText(AdminText.SETTINGS_TITLE);
			foreach (GameObject prefab in new[] { _togglePrefab, _cyclePrefab, _inputPrefab })
				prefab.SetActive(false);

			foreach (ScrollRect scroll in panel.GetComponentsInChildren<ScrollRect>(true))
			{
				scroll.scrollSensitivity = 400f;
				if (scroll is KScrollRect smooth)
					smooth.scrollVelocity = 0f;
			}

			RelayAdminClient.OnState += OnState;
			RelayAdminClient.OnLogin += OnLogin;
		}

		public override void OnCleanUp()
		{
			RelayAdminClient.OnState -= OnState;
			RelayAdminClient.OnLogin -= OnLogin;
			base.OnCleanUp();
		}

		private void Update()
		{
			if (!isActiveAndEnabled || Time.unscaledTime < _nextRefresh)
				return;

			_nextRefresh = Time.unscaledTime + RefreshSeconds;
			if (!RelayAdminClient.LoggedIn)
				Show(false);
			else if (!_inputs.Any(input => !input.IsNullOrDestroyed() && input.inputField.isFocused))
				RelayAdminClient.Request("refresh");
		}

		private void OnLogin(AdminLoginResult result)
		{
			if (!this.IsNullOrDestroyed() && result != AdminLoginResult.Ok)
				Show(false);
		}

		private void OnState(JObject state)
		{
			if (this.IsNullOrDestroyed() || !gameObject.activeSelf)
				return;

			string result = (string)state["result"] ?? "ok";
			if (result != "ok")
			{
				string text = result == "nohost" ? AdminText.NO_HOST : result == "failed" ? AdminText.FAILED : AdminText.INVALID;
				Ask(text);
			}

			var stable = (JObject)state.DeepClone();
			foreach (JToken player in stable["players"])
				((JObject)player).Remove("ping");
			stable.Remove("result");
			string signature = stable.ToString(Newtonsoft.Json.Formatting.None);
			if (signature == _shown)
				return;
			if (_inputs.Any(input => !input.IsNullOrDestroyed() && input.inputField.isFocused))
				return;

			_shown = signature;
			try
			{
				Build(state);
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[DedicatedServerScreen] {ex}");
			}
		}

		private void Build(JObject state)
		{
			foreach (GameObject row in _rows)
				Destroy(row);
			_rows.Clear();
			_inputs.Clear();

			var settings = (JObject)state["settings"];
			AddLabel(string.Format(AdminText.COLONY, (string)state["colony"], (int)state["cycle"], (int)state["duplicants"]));

			AddHeader(AdminText.PLAYERS);
			foreach (JToken player in state["players"])
			{
				string id = (string)player["id"];
				string name = (string)player["name"];
				if (string.IsNullOrEmpty(name))
					name = id;
				if ((bool)player["host"])
					AddLabel(string.Format(AdminText.HOST, name));
				else
					AddButtons(string.Format(AdminText.PLAYER, name, (int)player["ping"]),
						(AdminText.MAKE_HOST, () => Confirm(string.Format(AdminText.CONFIRM_HOST, name), "host", id)),
						(AdminText.KICK, () => Confirm(string.Format(AdminText.CONFIRM_KICK, name), "kick", id)));
			}

			AddHeader(AdminText.SETTINGS);
			AddInput(AdminText.SERVER_NAME, "ServerName", settings, 64, false);
			AddInput(AdminText.MAX_PLAYERS, "MaxLobbySize", settings, 2, true);
			AddInput(AdminText.TIMEOUT, "TimeoutSeconds", settings, 3, true);
			AddInput(AdminText.BACKUPS_KEPT, "SaveBackupCount", settings, 3, true);
			AddToggle(AdminText.FASTEST_HOST, (bool)settings["PreferFastestHost"], on => Set("PreferFastestHost", on));
			AddToggle(AdminText.MATCH_DLC, (bool)settings["MatchColonyDlc"], on => Set("MatchColonyDlc", on));
			AddToggle(AdminText.DISCOVERY, (bool)settings["DiscoveryEnabled"], on => Set("DiscoveryEnabled", on));
			AddModCheck((string)settings["ModCheck"]);

			AddHeader(AdminText.MODS_TITLE);
			if (!(bool)state["modsKnown"])
				AddLabel(AdminText.MODS_UNKNOWN);
			else if (!state["mods"].Any())
				AddLabel(AdminText.MODS_NONE);
			foreach (JToken mod in state["mods"])
			{
				string id = (string)mod["id"];
				AddToggle($"{mod["title"]} {mod["version"]}", !(bool)mod["ignored"], on => RelayAdminClient.Request("set", on ? "RequireMod" : "IgnoreMod", id));
			}
			AddButtons(string.Empty, (AdminText.CLEAR_MODS, () => Confirm(AdminText.CONFIRM_CLEAR, "clearmods", string.Empty)));

			AddHeader(AdminText.SAVES_TITLE);
			AddButtons(string.Empty, (AdminText.SAVE_NOW, () => RelayAdminClient.Request("save")));
			foreach (JToken backup in state["backups"])
			{
				string name = (string)backup["name"];
				System.DateTime.TryParse((string)backup["time"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out System.DateTime time);
				string when = time.ToString("g");
				AddButtons(string.Format(AdminText.BACKUP, when, (int)backup["cycle"]),
					(AdminText.RESTORE, () => Confirm(string.Format(AdminText.CONFIRM_RESTORE, when), "restore", name)));
			}

			AddButtons(string.Empty, (AdminText.STOP, () => Confirm(AdminText.CONFIRM_STOP, "stop", string.Empty)));
		}

		private static void Set(string key, bool value) => RelayAdminClient.Request("set", key, value ? "true" : "false");

		private void Confirm(string question, string command, string value)
		{
			Ask(question, AdminText.CONFIRM, () => RelayAdminClient.Request(command, value: value), AdminText.CANCEL, () => { });
		}

		private void Ask(string text, string confirm = null, System.Action onConfirm = null, string cancel = null, System.Action onCancel = null)
		{
			ConfirmDialogScreen dialog = DialogUtil.CreateConfirmDialog(AdminText.TITLE, text, confirm, onConfirm, cancel, onCancel, parent: transform.parent.gameObject);
			dialog.transform.SetAsLastSibling();
		}

		private GameObject NewRow(GameObject prefab, string label)
		{
			GameObject row = Util.KInstantiateUI(prefab, _content, true);
			row.transform.SetAsLastSibling();
			row.transform.Find("Label").gameObject.AddOrGet<LocText>().SetText(label);
			_rows.Add(row);
			return row;
		}

		private GameObject AddLabel(string text)
		{
			GameObject row = NewRow(_inputPrefab, text);
			row.transform.Find("Input").gameObject.SetActive(false);
			return row;
		}

		private void AddHeader(string text) => AddLabel($"<b>{text}</b>");

		private void AddToggle(string label, bool on, System.Action<bool> changed)
		{
			FToggle toggle = NewRow(_togglePrefab, label).AddOrGet<FToggle>();
			toggle.SetCheckmark("Background/Checkmark");
			toggle.SetOnFromCode(on);
			toggle.OnClick += changed;
		}

		private void AddInput(string label, string key, JObject settings, int limit, bool number)
		{
			FInputField2 input = NewRow(_inputPrefab, label).transform.Find("Input").gameObject.AddOrGet<FInputField2>();
			input.inputField.contentType = number ? TMPro.TMP_InputField.ContentType.IntegerNumber : TMPro.TMP_InputField.ContentType.Standard;
			if (!number)
			{
				var layout = input.gameObject.AddOrGet<LayoutElement>();
				layout.minWidth = layout.preferredWidth = 280f;
				var rect = input.GetComponent<RectTransform>();
				float edge = rect.anchoredPosition.x + rect.rect.width * (1f - rect.pivot.x);
				rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 280f);
				rect.anchoredPosition = new Vector2(edge - 280f * (1f - rect.pivot.x), rect.anchoredPosition.y);
			}
			input.Text = string.Empty;
			input.inputField.characterLimit = limit;
			input.SetTextFromData((string)settings[key]);
			string before = input.Text;
			input.inputField.onEndEdit.AddListener(text =>
			{
				if (text == before)
					return;
				before = text;
				_shown = string.Empty;
				RelayAdminClient.Request("set", key, text);
			});
			_inputs.Add(input);
		}

		private void AddModCheck(string current)
		{
			GameObject row = NewRow(_cyclePrefab, AdminText.MOD_CHECK);
			FCycle cycle = row.AddOrGet<FCycle>();
			cycle.Initialize(
				row.transform.Find("Left").gameObject.AddOrGet<FButton>(),
				row.transform.Find("Right").gameObject.AddOrGet<FButton>(),
				row.transform.Find("ChoiceLabel").gameObject.AddOrGet<LocText>(),
				row.transform.Find("ChoiceLabel/Description").gameObject.AddOrGet<LocText>());
			cycle.Options = new List<FCycle.Option>
			{
				new(nameof(ModCheckMode.Off), AdminText.MOD_CHECK_OFF, AdminText.MOD_CHECK_OFF_DESC),
				new(nameof(ModCheckMode.Warn), AdminText.MOD_CHECK_WARN, AdminText.MOD_CHECK_WARN_DESC),
				new(nameof(ModCheckMode.Strict), AdminText.MOD_CHECK_STRICT, AdminText.MOD_CHECK_STRICT_DESC),
			};
			cycle.SetValueById(current);
			cycle.OnChange += option =>
			{
				if (option.id != current)
				{
					current = option.id;
					RelayAdminClient.Request("set", "ModCheck", option.id);
				}
			};
		}

		private void AddButtons(string label, params (string text, System.Action click)[] buttons)
		{
			GameObject row = AddLabel(label);
			float right = -10f;
			float width = label.Length == 0 ? 300f : buttons.Length > 1 ? 120f : 150f;
			foreach (var (text, click) in Enumerable.Reverse(buttons))
			{
				GameObject button = Util.KInstantiateUI(_buttonPrefab, row, true);
				button.AddOrGet<LayoutElement>().ignoreLayout = true;
				var rect = button.GetComponent<RectTransform>();
				rect.anchorMin = rect.anchorMax = new Vector2(1f, 0.5f);
				rect.pivot = new Vector2(1f, 0.5f);
				rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
				rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 34f);
				rect.anchoredPosition = new Vector2(right, 0f);
				right -= width + 6f;

				DedicatedServerLoginScreen.SetLabel(button.transform, text);
				FButton component = button.AddOrGet<FButton>();
				component.ClearOnClick();
				component.OnClick += click;
			}
		}

		public override void OnKeyDown(KButtonEvent e)
		{
			if (e.TryConsume(Action.Escape))
				Show(false);
			base.OnKeyDown(e);
		}
	}
}
