using Delaunay.Geo;
using Epic.OnlineServices;
using Klei.CustomSettings;
using NodeEditorFramework;
using ONI_Together.DebugTools;
using ONI_Together.Menus;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.Transport;
using ONI_Together.Networking.Transport.External;
using ONI_Together.Networking.Transport.Lan;
using ONI_Together.Networking.Transport.Steamworks;
using ONI_Together.Patches.ToolPatches;
using ONI_Together.UI.Components;
using ONI_Together.UI.lib;
using PeterHan.PLib.Options;
using Shared.Helpers;
using Shared.Profiling;
using Steamworks;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UI.lib.UI.FUI;
using UI.lib.UIcmp;
using UnityEngine;
using UnityEngine.UI;
using static ONI_Together.STRINGS.UI;
using static ONI_Together.STRINGS.UI.MP_SCREEN.HOSTMENU;
using static ONI_Together.STRINGS.UI.MP_SCREEN.HOSTMENU.LOBBYSIZE;
using static ONI_Together.STRINGS.UI.PAUSESCREEN;
using static ONI_Together.UI.UnityMultiplayerScreen;

namespace ONI_Together.UI
{
	internal partial class UnityMultiplayerScreen : FScreen
	{
		internal enum JoinMode
		{
			Steam,
			LAN,
			Custom
		}
		internal enum HostMode
		{
			Steam,
			LAN,
			Custom
		}

		public static void OnSceneChanged()
		{
			using var _ = Profiler.Scope();

			if (Instance != null)
			{
				UnityEngine.Object.Destroy(Instance.gameObject);
				Instance = null;
			}
		}

		public static UnityMultiplayerScreen Instance;
		bool ShowMain, ShowLobbies, ShowHost, ShowAdditionalHostSettings;

		//Main Areas
		GameObject MainMenuSegment;
		GameObject StartHostingSegment;
		GameObject LobbyBrowserSegment;
		GameObject AdditionalHostSettingsSegment;
		GameObject MiddleSpacer;
		FButton CloseBtn;
		string BrowserTransportId = "steamworks";
		Coroutine CustomLobbyPoll;
		string LastLobbyListSignature = string.Empty;


		//MainMenuSegment:
		FButton
			HostGame,
			MainCancel;
		//Tabs for Joining
		FToggleButton SteamTabToggle, LanTabToggle;
		JoinMode CurrentJoinMode = JoinMode.Steam;
		//TabContainer:
		GameObject SteamTab, LanTab;
		//SteamTab:
		FButton JoinViaSteam, OpenLobbyBrowser;
		//Steam tab: lobby-code controls folded in below Open Lobby Browser
		FInputField2 LobbyCodeInput;
		FButton JoinViaCode;
		//LanTab:
		FInputField2 JoinIPInput, JoinPortInput;
		FButton JoinViaLan;

		//HostStartLobbySegment:
		FInputField2 LobbySize;
		FButton AdditionalLobbySettings;
		FButton StartHosting, HostCancel;

		HostMode CurrentHostMode = HostMode.Steam;
		//Tabs for Hosting
		FToggleButton HostSteamToggle, HostLanToggle;
		//TabContainer:
		GameObject HostSteamTab, HostLanTab;
		//SteamTab:
		FToggle PrivateLobbyCheckbox;
		LocText FriendsOnlyStateInfo;
		FButton IncreaseSize, DecreaseSize;
		FInputField2 PasswortInput;
		//LanTab:
		FInputField2 HostIPInput, HostPortInput;

		//LobbyBrowserSegment:
		FButton RefreshLobbiesBtn;
		FInputField2 LobbyFilter;
		GameObject LobbyListContainer;
		LobbyEntryUI LobbyEntryPrefab;
		Dictionary<LobbyListEntry, LobbyEntryUI> Lobbies = [];

		//AdditionalLobbySettingsSegment
		GameObject TogglePrefab, CyclePrefab, NumberInputPrefab;
		GameObject SettingsContainer;
		Dictionary<string, FToggle> SettingsToggles = [];
		Dictionary<string, FCycle> SettingsCycles = [];
		Dictionary<string, FInputField2> SettingsNumberInputs = [];
		Dictionary<string, FInputField2> SettingsTextInputs = [];

		Callback<LobbyDataUpdate_t> lobbyDataCallback;

		bool init = false;
		static string lastScene = string.Empty;
		Coroutine LobbyRefresh;
		Coroutine CustomLoginPoll;
		ulong _pendingLobbyId = Utils.NilUlong();

		public void Init()
		{
			using var _ = Profiler.Scope();

			if (init) { return; }

			lobbyDataCallback = Callback<LobbyDataUpdate_t>.Create(OnLobbyDataUpdateReceived);

			Debug.Log("Initializing MultiplayerScreen");

			///init main area of base screen
			MainMenuSegment = transform.Find("MainMenu").gameObject;
			StartHostingSegment = transform.Find("HostMenu").gameObject;
			LobbyBrowserSegment = transform.Find("LobbyList").gameObject;
			AdditionalHostSettingsSegment = transform.Find("AdditionalHostSettings").gameObject;
			MiddleSpacer = transform.Find("MainSpacer").gameObject;
			CloseBtn = transform.Find("TopBar/CloseButton").gameObject.AddOrGet<FButton>();
			CloseBtn.OnClick += () => Show(false);

			HostGame = transform.Find("MainMenu/HostGameButton").gameObject.AddOrGet<FButton>();
			HostGame.OnClick += () => ShowHostSegment(true);
			MainCancel = transform.Find("MainMenu/Cancel").gameObject.AddOrGet<FButton>();
			MainCancel.OnClick += () => Show(false);
			///init tabs
			SteamTabToggle = transform.Find("MainMenu/JoinViaButtons/Steam").gameObject.AddOrGet<FToggleButton>();
			SteamTabToggle.OnClick += () => SetJoinVia(JoinMode.Steam);
			LanTabToggle = transform.Find("MainMenu/JoinViaButtons/LAN").gameObject.AddOrGet<FToggleButton>();
			LanTabToggle.OnClick += () => SetJoinVia(JoinMode.LAN);

			SteamTab = transform.Find("MainMenu/SteamJoin").gameObject;
			LanTab = transform.Find("MainMenu/LanJoin").gameObject;
			///init Steam Join Tab
			JoinViaSteam = transform.Find("MainMenu/SteamJoin/JoinViaSteam").gameObject.AddOrGet<FButton>();
			JoinViaSteam.OnClick += () => SteamFriends.ActivateGameOverlay("friends");
			OpenLobbyBrowser = transform.Find("MainMenu/SteamJoin/OpenLobbyListButton").gameObject.AddOrGet<FButton>();
			OpenLobbyBrowser.OnClick += () =>
			{
				BrowserTransportId = "steamworks";
				ShowLobbySegment(true);
			};
			///init Code Join controls, then fold them into the Steam tab
			var lobbyCodeTab = transform.Find("MainMenu/LobbyCodeJoin").gameObject;
			var lobbyCodeInputTransform = transform.Find("MainMenu/LobbyCodeJoin/Input");
			var lobbyCodeButtonTransform = transform.Find("MainMenu/LobbyCodeJoin/JoinWithCodeButton");

			JoinViaCode = lobbyCodeButtonTransform.gameObject.AddOrGet<FButton>();
			JoinViaCode.OnClick += JoinLobbyWithCode;
			LobbyCodeInput = lobbyCodeInputTransform.FindOrAddComponent<FInputField2>();
			LobbyCodeInput.Text = string.Empty;
			LobbyCodeInput.inputField.characterLimit = 16;

			lobbyCodeInputTransform.SetParent(SteamTab.transform, false);
			lobbyCodeButtonTransform.SetParent(SteamTab.transform, false);
			// Keep the moved controls after Open Lobby Browser.
			lobbyCodeInputTransform.SetAsLastSibling();
			lobbyCodeButtonTransform.SetAsLastSibling();

			// The Code tab stretched its children; Steam's layout group must do the
			// same now that these controls live there.
			var steamLayout = SteamTab.GetComponent<VerticalLayoutGroup>();
			if (steamLayout != null)
				steamLayout.childControlWidth = true;

			var codeInputRect = lobbyCodeInputTransform.GetComponent<RectTransform>();
			codeInputRect.anchorMin = Vector2.zero;
			codeInputRect.anchorMax = Vector2.zero;
			codeInputRect.pivot = new Vector2(0.5f, 0.5f);
			codeInputRect.sizeDelta = new Vector2(410f, 50f);

			var codeButtonRect = lobbyCodeButtonTransform.GetComponent<RectTransform>();
			codeButtonRect.anchorMin = Vector2.zero;
			codeButtonRect.anchorMax = Vector2.zero;
			codeButtonRect.pivot = new Vector2(0.5f, 0.5f);
			codeButtonRect.sizeDelta = new Vector2(410f, 50f);

			lobbyCodeTab.SetActive(false);
			Destroy(lobbyCodeTab);

			var codeTabToggle = transform.Find("MainMenu/JoinViaButtons/Code");
			if (codeTabToggle != null)
			{
				codeTabToggle.gameObject.SetActive(false);
				Destroy(codeTabToggle.gameObject);
			}

			///init LAN Join Tab
			JoinIPInput = transform.Find("MainMenu/LanJoin/Inputs/IpInput").FindOrAddComponent<FInputField2>();
			JoinIPInput.Text = string.Empty;
			JoinPortInput = transform.Find("MainMenu/LanJoin/Inputs/Port").FindOrAddComponent<FInputField2>();
			JoinPortInput.Text = "8080";
			JoinViaLan = transform.Find("MainMenu/LanJoin/JoinLANButton").gameObject.AddOrGet<FButton>();
			JoinViaLan.OnClick += JoinLanLobby;

			// Load last used LAN settings
			if (!string.IsNullOrEmpty(Configuration.Instance.Client.LanSettings.Ip))
			{
				JoinIPInput.Text = Configuration.Instance.Client.LanSettings.Ip;
				JoinPortInput.Text = Configuration.Instance.Client.LanSettings.Port.ToString();
			}

			JoinIPInput.AddListener(_ => SaveLanJoinSettings());
			JoinPortInput.AddListener(_ => SaveLanJoinSettings());

			HostSteamTab = transform.Find("HostMenu/SteamHosting").gameObject;
			HostLanTab = transform.Find("HostMenu/LanHosting").gameObject;
			HostSteamToggle = transform.Find("HostMenu/HostViaButtons/Steam").gameObject.AddOrGet<FToggleButton>();
			HostSteamToggle.OnClick += () => SetHostVia(HostMode.Steam);
			HostLanToggle = transform.Find("HostMenu/HostViaButtons/LAN").gameObject.AddOrGet<FToggleButton>();
			HostLanToggle.OnClick += () => SetHostVia(HostMode.LAN);

			HostIPInput = transform.Find("HostMenu/LanHosting/IpTarget/Input").FindOrAddComponent<FInputField2>();
			HostIPInput.Text = "127.0.0.1";
			HostPortInput = transform.Find("HostMenu/LanHosting/Port/Input").FindOrAddComponent<FInputField2>();
			HostPortInput.Text = "8080";

			if (!string.IsNullOrEmpty(Configuration.Instance.Host.LanSettings.Ip))
			{
				HostIPInput.Text = Configuration.Instance.Host.LanSettings.Ip;
				HostPortInput.Text = Configuration.Instance.Host.LanSettings.Port.ToString();
			}

			HostIPInput.AddListener(_ => SaveLanHostSettings());
			HostPortInput.AddListener(_ => SaveLanHostSettings());


			LobbySize = transform.Find("HostMenu/LobbySize/LobbySizeInput").gameObject.AddOrGet<FInputField2>();
			LobbySize.Text = NetworkConfig.LOBBY_SIZE_DEFAULT.ToString();

			if (!string.IsNullOrEmpty(Configuration.Instance.Host.MaxLobbySize.ToString()))
			{
				LobbySize.Text = Configuration.Instance.Host.MaxLobbySize.ToString();
			}

			InitializeCustomTransportTabs();

			LobbySize.OnValueChanged.AddListener(ClampLobbySize);
			IncreaseSize = transform.Find("HostMenu/LobbySize/LobbySizeInput/Increase").gameObject.AddOrGet<FButton>();
			IncreaseSize.OnClick += IncreaseLobbySize;
			DecreaseSize = transform.Find("HostMenu/LobbySize/LobbySizeInput/Decrease").gameObject.AddOrGet<FButton>();
			DecreaseSize.OnClick += DecreaseLobbySize;


			FriendsOnlyStateInfo = transform.Find("HostMenu/SteamHosting/FriendsOnly/State").gameObject.GetComponent<LocText>();
			PrivateLobbyCheckbox = transform.Find("HostMenu/SteamHosting/FriendsOnly/Checkbox").gameObject.AddOrGet<FToggle>();
			PrivateLobbyCheckbox.SetCheckmark("Checkmark");
			bool privateLobby = Configuration.Instance.Host.Lobby.IsPrivate;
			PrivateLobbyCheckbox.SetOnFromCode(privateLobby);
			TintLobbyState(privateLobby);
			PrivateLobbyCheckbox.OnChange += OnPrivateLobbyChanged;

			PasswortInput = transform.Find("HostMenu/SteamHosting/PasswordInput").gameObject.AddOrGet<FInputField2>();
			PasswortInput.Text = string.Empty;

			AdditionalLobbySettings = transform.Find("HostMenu/AdditionalSettings").gameObject.AddOrGet<FButton>();
			AdditionalLobbySettings.SetInteractable(true);
			AdditionalLobbySettings.OnClick += ToggleAdditionalHostSettingsSegment;
			//UIUtils.AddSimpleTooltipToObject(AdditionalLobbySettings.gameObject, WORK_IN_PROGRESS);

			StartHosting = transform.Find("HostMenu/Buttons/StartHosting").gameObject.AddOrGet<FButton>();
			StartHosting.OnClick += () => StartHostingGame();
			HostCancel = transform.Find("HostMenu/Buttons/Cancel").gameObject.AddOrGet<FButton>();
			HostCancel.OnClick += () => CancelHosting();

			RefreshLobbiesBtn = transform.Find("LobbyList/SearchBar/RefreshButton").gameObject.AddOrGet<FButton>();
			RefreshLobbiesBtn.OnClick += () => RefreshLobbies();
			LobbyFilter = transform.Find("LobbyList/SearchBar/Input").gameObject.AddOrGet<FInputField2>();
			LobbyFilter.Text = string.Empty;
			LobbyListContainer = transform.Find("LobbyList/ScrollArea/Content").gameObject;

			SettingsContainer = transform.Find("AdditionalHostSettings/ScrollArea/Content").gameObject;
			TogglePrefab = transform.Find("AdditionalHostSettings/ScrollArea/Content/TogglePrefab").gameObject;
			TogglePrefab.SetActive(false);
			CyclePrefab = transform.Find("AdditionalHostSettings/ScrollArea/Content/SwitchPrefab").gameObject;
			CyclePrefab.SetActive(false);
			NumberInputPrefab = transform.Find("AdditionalHostSettings/ScrollArea/Content/NumInputPrefab").gameObject;
			NumberInputPrefab.SetActive(false);

			InitializeJoinDisplayNameInputs();

			var entryPrefabGO = transform.Find("LobbyList/ScrollArea/Content/EntryPrefab").gameObject;
			entryPrefabGO.SetActive(false);
			LobbyEntryPrefab = entryPrefabGO.AddOrGet<LobbyEntryUI>();
			RefreshLobbySizeButtons();

			SetJoinVia(JoinMode.Steam);
			SetHostVia(HostMode.Steam);
			NetworkConfig.UpdateTransport(NetworkConfig.NetworkTransport.STEAMWORKS); // default to steam

			ApplyLocalization();

			init = true;
		}

		private void ApplyLocalization()
		{
			using var _ = Profiler.Scope();

			try
			{
				var addSettingsBtnText = transform.Find("HostMenu/AdditionalSettings")?.GetComponentInChildren<LocText>()
					?? AdditionalLobbySettings?.GetComponentInChildren<LocText>();
				if (addSettingsBtnText != null)
					addSettingsBtnText.SetText(STRINGS.UI.MP_SCREEN.HOSTMENU.ADDITIONALSETTINGS.TEXT);

				var addHostTitleText = transform.Find("AdditionalHostSettings/Title")?.GetComponent<LocText>()
					?? transform.Find("AdditionalHostSettings/Header")?.GetComponent<LocText>()
					?? transform.Find("AdditionalHostSettings/TopBar/Title")?.GetComponent<LocText>()
					?? transform.Find("AdditionalHostSettings")?.GetComponent<LocText>()
					?? transform.Find("AdditionalHostSettings")?.GetComponentInChildren<LocText>();
				if (addHostTitleText != null)
					addHostTitleText.SetText(STRINGS.UI.MP_SCREEN.ADDITIONALHOSTSETTINGS.TITLE);

				var hostingTitle = transform.Find("MainMenu/HostingTitle")?.GetComponent<LocText>();
				if (hostingTitle != null)
					hostingTitle.SetText(STRINGS.UI.MP_SCREEN.MAINMENU.HOSTINGTITLE);

				var joiningTitle = transform.Find("MainMenu/JoiningTitle")?.GetComponent<LocText>();
				if (joiningTitle != null)
					joiningTitle.SetText(STRINGS.UI.MP_SCREEN.MAINMENU.JOININGTITLE);

				var hostMenuTitle = transform.Find("HostMenu/Title")?.GetComponent<LocText>();
				if (hostMenuTitle != null)
					hostMenuTitle.SetText(STRINGS.UI.MP_SCREEN.HOSTMENU.TITLE);

				var lobbySizeLabel = transform.Find("HostMenu/LobbySize/Label")?.GetComponent<LocText>();
				if (lobbySizeLabel != null)
					lobbySizeLabel.SetText(STRINGS.UI.MP_SCREEN.HOSTMENU.LOBBYSIZE.LABEL);

				var ipLabel = transform.Find("HostMenu/LanHosting/IpTarget/Label")?.GetComponent<LocText>();
				if (ipLabel != null)
					ipLabel.SetText(STRINGS.UI.MP_SCREEN.HOSTMENU.LANHOSTING.IPTARGET.LABEL);

				var portLabel = transform.Find("HostMenu/LanHosting/Port/Label")?.GetComponent<LocText>();
				if (portLabel != null)
					portLabel.SetText(STRINGS.UI.MP_SCREEN.HOSTMENU.LANHOSTING.PORT.LABEL);

				var privateLobbyLabel = transform.Find("HostMenu/SteamHosting/FriendsOnly/Label")?.GetComponent<LocText>();
				if (privateLobbyLabel != null)
					privateLobbyLabel.SetText(STRINGS.UI.MP_SCREEN.HOSTMENU.STEAMHOSTING.FRIENDSONLY.LABEL);

				var passwordTitle = transform.Find("HostMenu/SteamHosting/Password/PasswordTitle")?.GetComponent<LocText>();
				if (passwordTitle != null)
					passwordTitle.SetText(STRINGS.UI.MP_SCREEN.HOSTMENU.STEAMHOSTING.PASSWORD.PASSWORDTITLE);

				var hostGameBtnText = transform.Find("MainMenu/HostGameButton")?.GetComponentInChildren<LocText>();
				if (hostGameBtnText != null)
					hostGameBtnText.SetText(STRINGS.UI.MP_SCREEN.MAINMENU.HOSTGAMEBUTTON.TEXT);

				var mainCancelBtnText = transform.Find("MainMenu/Cancel")?.GetComponentInChildren<LocText>();
				if (mainCancelBtnText != null)
					mainCancelBtnText.SetText(STRINGS.UI.MP_SCREEN.MAINMENU.CANCEL.TEXT);

				var startHostBtnText = transform.Find("HostMenu/Buttons/StartHosting")?.GetComponentInChildren<LocText>();
				if (startHostBtnText != null)
					startHostBtnText.SetText(STRINGS.UI.MP_SCREEN.HOSTMENU.BUTTONS.STARTHOSTING.TEXT);

				var hostCancelBtnText = transform.Find("HostMenu/Buttons/Cancel")?.GetComponentInChildren<LocText>();
				if (hostCancelBtnText != null)
					hostCancelBtnText.SetText(STRINGS.UI.MP_SCREEN.HOSTMENU.BUTTONS.CANCEL.TEXT);
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[UnityMultiplayerScreen.ApplyLocalization] Error applying localization: {ex}");
			}
		}

		private void SetHostVia(HostMode current)
		{
			CurrentHostMode = current;

			HostLanTab.SetActive(current == HostMode.LAN);
			HostSteamTab.SetActive(current == HostMode.Steam);
			if (HostCustomTab != null)
				HostCustomTab.SetActive(current == HostMode.Custom);

			HostLanToggle.SetIsSelected(current == HostMode.LAN);
			HostSteamToggle.SetIsSelected(current == HostMode.Steam);
			HostCustomToggle?.SetIsSelected(current == HostMode.Custom);

			if (current == HostMode.Custom)
				RefreshCustomHostTab();

			UpdateStartHostingInteractable();
			ResizeMenuPanel(StartHostingSegment);

			if (ShowAdditionalHostSettings)
				ShowLobbySettings();
		}

		private void SetJoinVia(JoinMode current)
		{
			CurrentJoinMode = current;

			SteamTab.SetActive(current == JoinMode.Steam);
			LanTab.SetActive(current == JoinMode.LAN);
			if (JoinCustomTab != null)
				JoinCustomTab.SetActive(current == JoinMode.Custom);

			SteamTabToggle.SetIsSelected(current == JoinMode.Steam);
			LanTabToggle.SetIsSelected(current == JoinMode.LAN);
			JoinCustomToggle?.SetIsSelected(current == JoinMode.Custom);

			if (current == JoinMode.Custom)
				RefreshCustomJoinTab();
			else if (current == JoinMode.Steam)
				ResizeTabToPreferredHeight(SteamTab);
			else if (current == JoinMode.LAN)
				ResizeTabToPreferredHeight(LanTab);

			ResizeMenuPanel(MainMenuSegment);
		}

		void IncreaseLobbySize()
		{
			using var _ = Profiler.Scope();

			if (int.TryParse(LobbySize.Text, out int lobbySize))
			{
				lobbySize++;
				lobbySize = Mathf.Clamp(lobbySize, NetworkConfig.LOBBY_SIZE_MIN, NetworkConfig.LOBBY_SIZE_MAX);
				LobbySize.SetTextFromData(lobbySize.ToString());
				RefreshLobbySizeButtons();

				Configuration.Instance.Host.MaxLobbySize = lobbySize;
				Configuration.Instance.Save();
			}
		}

		void DecreaseLobbySize()
		{
			using var _ = Profiler.Scope();

			if (int.TryParse(LobbySize.Text, out int lobbySize))
			{
				lobbySize--;
				lobbySize = Mathf.Clamp(lobbySize, NetworkConfig.LOBBY_SIZE_MIN, NetworkConfig.LOBBY_SIZE_MAX);
				LobbySize.SetTextFromData(lobbySize.ToString());
				RefreshLobbySizeButtons();

				Configuration.Instance.Host.MaxLobbySize = lobbySize;
				Configuration.Instance.Save();
			}
		}
		void RefreshLobbySizeButtons()
		{
			using var _ = Profiler.Scope();

			if (!int.TryParse(LobbySize.Text, out int lobbySize))
				lobbySize = NetworkConfig.LOBBY_SIZE_DEFAULT;

			LobbySize.inputField.ForceLabelUpdate();

			IncreaseSize.SetInteractable(lobbySize < NetworkConfig.LOBBY_SIZE_MAX);
			DecreaseSize.SetInteractable(lobbySize > NetworkConfig.LOBBY_SIZE_MIN);
		}
		void CancelHosting()
		{
			using var _ = Profiler.Scope();

			if (ShowMain)
				ShowHostSegment(false);
			else
				Show(false);
		}
		void ClampLobbySize(string text)
		{
			using var _ = Profiler.Scope();

			if (int.TryParse(text, out int lobbySize))
			{
				lobbySize = Mathf.Clamp(lobbySize, NetworkConfig.LOBBY_SIZE_MIN, NetworkConfig.LOBBY_SIZE_MAX);
				LobbySize.SetTextFromData(lobbySize.ToString());
			}
			else
			{
				lobbySize = NetworkConfig.LOBBY_SIZE_DEFAULT;
				LobbySize.SetTextFromData(lobbySize.ToString());
			}

			if (Configuration.Instance.Host.MaxLobbySize != lobbySize)
			{
				Configuration.Instance.Host.MaxLobbySize = lobbySize;
				Configuration.Instance.Save();
			}

			RefreshLobbySizeButtons();
		}

		public static void ShowWindow()
		{
			using var _ = Profiler.Scope();

			string currentScene = App.GetCurrentSceneName();
			if (currentScene != lastScene)
				OnSceneChanged();
			lastScene = currentScene;
			if (Instance == null)
			{
				var screen = Util.KInstantiateUI(ModAssets.MP_ScreenPrefab, ModAssets.ParentScreen, true);
				Instance = screen.AddOrGet<UnityMultiplayerScreen>();
				Instance.Init();
			}
			Instance.Show(true);
			Instance.ConsumeMouseScroll = true;
			Instance.transform.SetAsLastSibling();
		}
		public override void OnSpawn()
		{
			base.OnSpawn();
			RefreshLobbySizeButtons();
		}

		public override void OnShow(bool show)
		{
			using var _ = Profiler.Scope();

			base.OnShow(show);

			if (show)
			{
				ApplyLocalization();
				LobbyRefresh = StartCoroutine(RefreshLobbiesEnumerator());

				if (CustomLoginPoll != null)
					StopCoroutine(CustomLoginPoll);

				CustomLoginPoll = StartCoroutine(PollCustomLoginStatus());
			}
			else
			{
				StopCoroutine(LobbyRefresh);

				if (CustomLoginPoll != null)
				{
					StopCoroutine(CustomLoginPoll);
					CustomLoginPoll = null;
				}
			}
		}

		private IEnumerator PollCustomLoginStatus()
		{
			var wait = new WaitForSecondsRealtime(0.5f);

			while (true)
			{
				RefreshCustomLoginStatus(true);
				RefreshCustomLoginStatus(false);
				yield return wait;
			}
		}

		public override void OnKeyDown(KButtonEvent e)
		{
			if (e.TryConsume(Action.Escape) || e.TryConsume(Action.MouseRight))
			{
				this.Show(false);
			}
			base.OnKeyDown(e);
		}


		public static void OpenFromMainMenu()
		{
			using var _ = Profiler.Scope();

			ShowWindow();
			Instance.ShowMainSegment(true);
			Instance.ShowHostSegment(false);
			Instance.ShowLobbySegment(false);
			Instance.ShowAdditionalHostSettingsSegment(false);
		}
		public static void OpenFromPauseScreen()
		{
			using var _ = Profiler.Scope();

			ShowWindow();
			Instance.ShowMainSegment(false);
			Instance.ShowLobbySegment(false);
			Instance.ShowHostSegment(true);
			Instance.ShowAdditionalHostSettingsSegment(false);
		}

		void SaveLanJoinSettings()
		{
			var lan = Configuration.Instance.Client.LanSettings;
			bool changed = false;

			string ip = JoinIPInput?.Text ?? string.Empty;
			if (lan.Ip != ip)
			{
				lan.Ip = ip;
				changed = true;
			}

			if (int.TryParse(JoinPortInput?.Text, out int port)
				&& port > 0
				&& port <= ushort.MaxValue
				&& lan.Port != port)
			{
				lan.Port = port;
				changed = true;
			}

			if (changed)
				Configuration.Instance.Save();
		}

		void SaveLanHostSettings()
		{
			var lan = Configuration.Instance.Host.LanSettings;
			bool changed = false;

			string ip = HostIPInput?.Text ?? string.Empty;
			if (lan.Ip != ip)
			{
				lan.Ip = ip;
				changed = true;
			}

			if (int.TryParse(HostPortInput?.Text, out int port)
				&& port > 0
				&& port <= ushort.MaxValue
				&& lan.Port != port)
			{
				lan.Port = port;
				changed = true;
			}

			if (changed)
				Configuration.Instance.Save();
		}

		void JoinLanLobby()
		{
			using var _ = Profiler.Scope();
			NetworkConfig.UpdateLanTransport();

			string ipAdress = JoinIPInput.Text;
			string portText = JoinPortInput.Text;

			if (int.TryParse(portText, out int port))
			{
				Configuration.Instance.Client.LanSettings.Ip = ipAdress;
				Configuration.Instance.Client.LanSettings.Port = int.Parse(portText);
				Configuration.Instance.Save();

				Debug.Log("Trying to join LAN lobby with IP: " + ipAdress + " and Port: " + portText);
				GameClient.ConnectToHost(ip: ipAdress, port: port);
			}

		}

		void JoinLobbyWithCode()
		{
			using var _ = Profiler.Scope();

			// First step: Validate and parse code
			string code = LobbyCodeHelper.CleanCode(LobbyCodeInput.Text);

			if (string.IsNullOrEmpty(code))
			{
				DialogUtil.CreateConfirmDialogFrontend(JOINBYDIALOGMENU.JOIN_BY_CODE, STRINGS.UI.JOINBYDIALOGMENU.ERR_ENTER_CODE);
				return;
			}

			if (!LobbyCodeHelper.IsValidCodeFormat(code))
			{
				DialogUtil.CreateConfirmDialogFrontend(JOINBYDIALOGMENU.JOIN_BY_CODE, STRINGS.UI.JOINBYDIALOGMENU.ERR_INVALID_CODE);
				return;
			}

			if (!LobbyCodeHelper.TryParseCode(code, out ulong lobbyId))
			{
				DialogUtil.CreateConfirmDialogFrontend(JOINBYDIALOGMENU.JOIN_BY_CODE, STRINGS.UI.JOINBYDIALOGMENU.ERR_PARSE_CODE_FAILED);
				return;
			}

			NetworkConfig.UpdateTransport(NetworkConfig.NetworkTransport.STEAMWORKS); // joining via steam code
			_pendingLobbyId = lobbyId;

			// We need to join the lobby to get its metadata (including password status)
			// But first, let's check if we can get the data by requesting lobby data
			SteamMatchmaking.RequestLobbyData(lobbyId.AsCSteamID());
		}

		void OnLobbyDataUpdateReceived(LobbyDataUpdate_t data)
		{
			using var _ = Profiler.Scope();

			if (data.m_ulSteamIDLobby != _pendingLobbyId)
				return;

			if (data.m_bSuccess == 0)
				return;

			JoinOrOpenPasswordDialogue(_pendingLobbyId);
			_pendingLobbyId = Utils.NilUlong();
		}

		void JoinOrOpenPasswordDialogue(ulong lobbyId)
		{
			using var _ = Profiler.Scope();

			bool hasPassword = SteamMatchmaking.GetLobbyData(lobbyId.AsCSteamID(), "has_password") == "1";

			if (!hasPassword)
				JoinSteamLobby(lobbyId);
			else
				OpenPasswordDialogue(lobbyId);

		}
		void JoinSteamLobby(ulong lobbyId)
		{
			using var _ = Profiler.Scope();
			NetworkConfig.UpdateTransport(NetworkConfig.NetworkTransport.STEAMWORKS);

			SteamLobby.JoinLobby(lobbyId.AsCSteamID(), (lobbyId) =>
			{
				DebugConsole.Log($"[LobbyBrowser] Successfully joined lobby: {lobbyId}");
				this.Show(false);
			});
		}
		void OpenPasswordDialogue(ulong lobbyId)
		{
			using var _ = Profiler.Scope();

			UnityPasswordInputDialogueUI.ShowPasswordDialogueFor(lobbyId);
		}


		void ShowMainSegment(bool show)
		{
			using var _ = Profiler.Scope();

			ShowMain = show;
			MainMenuSegment.SetActive(show);
			if (show)
				ResizeMenuPanel(MainMenuSegment);
			RefreshSpacer();
		}
		void ShowHostSegment(bool show)
		{
			using var _ = Profiler.Scope();

			if (ShowLobbies && show)
				ShowLobbySegment(false);
			ShowHost = show;
			StartHostingSegment.SetActive(show);
			if (ShowAdditionalHostSettings && !show)
				ShowAdditionalHostSettingsSegment(false);
			if (show)
				ResizeMenuPanel(StartHostingSegment);
			RefreshSpacer();
		}
		void ToggleAdditionalHostSettingsSegment()
		{
			using var _ = Profiler.Scope();
			ShowAdditionalHostSettingsSegment(!ShowAdditionalHostSettings);
		}
		void ShowAdditionalHostSettingsSegment(bool show)
		{
			using var _ = Profiler.Scope();

			ShowAdditionalHostSettings = show;
			AdditionalHostSettingsSegment.SetActive(show);
			if (show)
			{
				ShowLobbySettings();
				ResizeMenuPanel(AdditionalHostSettingsSegment);
			}
		}
		void ShowLobbySegment(bool show)
		{
			using var _ = Profiler.Scope();

			if (ShowHost && show)
			{
				ShowHostSegment(false);
			}
			ShowLobbies = show;
			LobbyBrowserSegment.SetActive(show);

			if (!show && CustomLobbyPoll != null)
			{
				StopCoroutine(CustomLobbyPoll);
				CustomLobbyPoll = null;
			}

			RefreshSpacer();
			if (show)
			{
				RefreshLobbies();
				ResizeMenuPanel(LobbyBrowserSegment);
			}
		}

		static Color PublicLobbyTint = new Color(0.4f, 1f, 0.6f), PrivateLobbyTint = new Color(1f, 0.8f, 0.4f);

		void OnPrivateLobbyChanged(bool isPrivate)
		{
			TintLobbyState(isPrivate);

			var lobby = Configuration.Instance.Host.Lobby;
			if (lobby.IsPrivate != isPrivate)
			{
				lobby.IsPrivate = isPrivate;
				Configuration.Instance.Save();
			}
		}

		void TintLobbyState(bool isPrivate)
		{
			using var _ = Profiler.Scope();
			//string text = isPrivate ? STRINGS.UI.MP_SCREEN.HOSTMENU.FRIENDSONLY.LOBBY_VISIBILITY_FRIENDSONLY : STRINGS.UI.MP_SCREEN.HOSTMENU.FRIENDSONLY.LOBBY_VISIBILITY_PUBLIC;
			//LobbyStateInfo.SetText(Utils.ColorText(text, isPrivate ? PrivateLobbyTint : PublicLobbyTint));
			string text = isPrivate ? STRINGS.UI.FRIENDSONLYMODE.LOBBY_VISIBILITY_FRIENDSONLY : STRINGS.UI.FRIENDSONLYMODE.LOBBY_VISIBILITY_PUBLIC;
			FriendsOnlyStateInfo.SetText(Utils.ColorText(text, isPrivate ? PrivateLobbyTint : PublicLobbyTint));
		}


		void RefreshSpacer()
		{
			using var _ = Profiler.Scope();

			MiddleSpacer.SetActive(ShowMain && (ShowLobbies || ShowHost));
			UpdateMiddleSpacerHeight();
		}

		int secondsPassed = 0;
		IEnumerator RefreshLobbiesEnumerator()
		{
			using var _ = Profiler.Scope();

			for (; ; )
			{
				RefreshLobbies();
				yield return new WaitForSeconds(10);
			}
		}

		void RefreshLobbies()
		{
			using var _ = Profiler.Scope();

			if (!ShowLobbies)
				return;

			if (string.IsNullOrEmpty(BrowserTransportId) || BrowserTransportId == "steamworks")
			{
				if (CustomLobbyPoll != null)
				{
					StopCoroutine(CustomLobbyPoll);
					CustomLobbyPoll = null;
				}

				if (SteamManager.Initialized)
					SteamLobby.RequestLobbyList(OnSteamLobbyListReceived);
				else
					ApplyLobbyList("steamworks", new List<LobbyListEntry>());

				return;
			}

			var provider = TransportRegistry.GetExternalProvider(BrowserTransportId);
			if (provider == null || !provider.SupportsLobbyBrowser)
			{
				if (CustomLobbyPoll != null)
				{
					StopCoroutine(CustomLobbyPoll);
					CustomLobbyPoll = null;
				}

				ApplyLobbyList(BrowserTransportId, new List<LobbyListEntry>());
				return;
			}

			provider.RefreshLobbyList();

			if (CustomLobbyPoll != null)
				StopCoroutine(CustomLobbyPoll);

			CustomLobbyPoll = StartCoroutine(PollCustomLobbies(provider));
		}

		private void OnSteamLobbyListReceived(List<LobbyListEntry> lobbies)
		{
			using var _ = Profiler.Scope();

			foreach (var lobby in lobbies)
			{
				lobby.TransportId = "steamworks";
				if (string.IsNullOrEmpty(lobby.ExternalLobbyId))
					lobby.ExternalLobbyId = lobby.LobbyId.ToString();
			}

			ApplyLobbyList("steamworks", lobbies);
		}

		private IEnumerator PollCustomLobbies(ExternalTransportProvider provider)
		{
			float deadline = Time.realtimeSinceStartup + 5f;

			while (ShowLobbies && BrowserTransportId == provider.Id && Time.realtimeSinceStartup < deadline)
			{
				ApplyLobbyList(provider.Id, ToLobbyEntries(provider, provider.GetLobbyList()));
				yield return new WaitForSeconds(0.5f);
			}

			if (ShowLobbies && BrowserTransportId == provider.Id)
				ApplyLobbyList(provider.Id, ToLobbyEntries(provider, provider.GetLobbyList()));

			CustomLobbyPoll = null;
		}

		private static List<LobbyListEntry> ToLobbyEntries(
			ExternalTransportProvider provider, List<ExternalTransportLobbyInfo> infos)
		{
			var result = new List<LobbyListEntry>();
			if (infos == null)
				return result;

			foreach (var info in infos)
			{
				result.Add(new LobbyListEntry
				{
					TransportId = provider.Id,
					ExternalLobbyId = info.LobbyId ?? string.Empty,
					LobbyName = string.IsNullOrEmpty(info.Name) ? "Custom Lobby" : info.Name,
					HostName = string.IsNullOrEmpty(info.HostName) ? "---" : info.HostName,
					PlayerCount = info.PlayerCount,
					MaxPlayers = info.MaxPlayers,
					PingMs = info.PingMs,
					HasPassword = info.HasPassword,
					Visibility = info.Visibility,
					IsPrivate = info.Visibility != ExternalTransportLobbyVisibility.Public,
					ColonyName = info.ColonyName,
					Cycle = info.Cycle,
					DuplicantAlive = info.DuplicantAlive,
					DuplicantTotal = info.DuplicantTotal,
					JoinSettings = info.JoinSettings ?? new Dictionary<string, string>()
				});
			}

			return result;
		}

		private void ApplyLobbyList(string transportId, List<LobbyListEntry> lobbies)
		{
			using var _ = Profiler.Scope();

			if (!ShowLobbies || BrowserTransportId != transportId)
				return;

			string signature = transportId + ":" + string.Join("|", lobbies.Select(lobby =>
				$"{lobby.ExternalLobbyId}:{lobby.LobbyName}:{lobby.HostName}:{lobby.PlayerCount}:{lobby.MaxPlayers}:{lobby.HasPassword}:{lobby.Cycle}:{lobby.DuplicantAlive}:{lobby.DuplicantTotal}"));

			if (signature == LastLobbyListSignature)
				return;

			LastLobbyListSignature = signature;

			foreach (var existing in Lobbies.Values)
			{
				existing.Hide();
				Destroy(existing.gameObject);
			}

			Lobbies.Clear();

			foreach (var current in lobbies)
			{
				var entry = AddOrGetLobbyEntryUI(current);
				entry.RefreshDisplayedInfo();
			}
		}

		LobbyEntryUI AddOrGetLobbyEntryUI(LobbyListEntry lobby)
		{
			using var _ = Profiler.Scope();

			if (Lobbies.TryGetValue(lobby, out LobbyEntryUI entryUI))
			{
				entryUI.gameObject.SetActive(true);
				return entryUI;
			}
			entryUI = Util.KInstantiateUI<LobbyEntryUI>(LobbyEntryPrefab.gameObject, LobbyListContainer);
			entryUI.gameObject.SetActive(true);
			entryUI.SetLobby(lobby);
			entryUI.SetJoinFunction(OnLobbyJoinClicked);
			Lobbies[lobby] = entryUI;
			return entryUI;
		}

		void ShowLobbySettings()
		{
			AddOrGetLobbySettingsEntry_NumInput("HardSyncInterval", OnHardSyncIntervalChanged,
				STRINGS.UI.CONFIGURATION.TITLES.HOST_SETTINGS.SERVER_SETTINGS.HARD_SYNC_CYCLE_INTERVAL,
				STRINGS.UI.CONFIGURATION.TOOLTIPS.HOST_SETTINGS.SERVER_SETTINGS.HARD_SYNC_CYCLE_INTERVAL,
				placeholder: "0",
				defaultValue: Configuration.Instance.Host.Server.GetHardSyncCycleInterval());

			AddOrGetLobbySettingsEntry_Toggle("PauseSimOnPlayerLeft", TogglePauseSimOnPlayerLeftSetting,
				STRINGS.UI.CONFIGURATION.TITLES.HOST_SETTINGS.SERVER_SETTINGS.PAUSE_SIM_ON_PLAYER_DISCONNECT,
				STRINGS.UI.CONFIGURATION.TOOLTIPS.HOST_SETTINGS.SERVER_SETTINGS.PAUSE_SIM_ON_PLAYER_DISCONNECT)
				.SetOnFromCode(Configuration.Instance.Host.Server.PauseSimOnPlayerDisconnect);

			var tickRateOptions = new List<FCycle.Option>
			{
				new("TPS_20", "20 TPS", ""),
				new("TPS_30", "30 TPS", ""),
				new("TPS_60", "60 TPS", ""),
				new("TPS_90", "90 TPS", ""),
				new("TPS_120", "120 TPS", ""),
				new("TPS_128", "128 TPS", ""),
			};

			AddOrGetLobbySettingsEntry_Cycle("ServerTickRate", tickRateOptions, OnTickRateChanged,
				STRINGS.UI.CONFIGURATION.TITLES.HOST_SETTINGS.SERVER_SETTINGS.SERVER_TICK_RATE,
				STRINGS.UI.CONFIGURATION.TOOLTIPS.HOST_SETTINGS.SERVER_SETTINGS.SERVER_TICK_RATE)
				.SetValueById(Configuration.Instance.Host.Server.TickRate.ToString());

			AddOrGetLobbySettingsEntry_TextInput("LanDisplayName", OnLanDisplayNameChanged,
				STRINGS.UI.CONFIGURATION.TITLES.LAN_SETTINGS.LAN_DISPLAY_NAME,
				STRINGS.UI.CONFIGURATION.TOOLTIPS.LAN_SETTINGS.LAN_DISPLAY_NAME,
				placeholder: "Player <id>",
				value: Configuration.Instance.Host.LanSettings.DisplayName,
				characterLimit: Utils.MaxLocalPlayerNameLength);
		}

		void OnHardSyncIntervalChanged(int value)
		{
			int clampedValue = Mathf.Max(value, 0);

			if (SettingsNumberInputs.TryGetValue("HardSyncInterval", out var input))
				input.SetTextFromData(clampedValue.ToString());

			var config = Configuration.Instance;
			config.Host.Server.SetHardSyncCycleInterval(clampedValue);
			config.Save();
		}

		void TogglePauseSimOnPlayerLeftSetting(bool enabled)
		{
			var config = Configuration.Instance;
			config.Host.Server.PauseSimOnPlayerDisconnect = enabled;
			config.Save();
		}

		void OnTickRateChanged(FCycle.Option option)
		{
			if (Enum.TryParse<ServerTickRate>(option.id, out var rate))
			{
				var config = Configuration.Instance;
				config.Host.Server.TickRate = rate;
				config.Save();

				if (MultiplayerSession.IsHost)
					ONI_Together.Networking.GameServer.RefreshTickRate();
			}
		}

		void OnLanDisplayNameChanged(string text)
		{
			SettingsTextInputs.TryGetValue("LanDisplayName", out var source);
			SetPlayerDisplayName(text, source);
		}

		public FToggle AddOrGetLobbySettingsEntry_Toggle(string id, System.Action<bool> onToggleChange, string label, string tooltip = "")
		{
			if (!SettingsToggles.TryGetValue(id, out var optionToggle))
			{
				var toggle = Util.KInstantiateUI(TogglePrefab, SettingsContainer, true).gameObject.AddOrGet<FToggle>();

				var settingLabel = toggle.transform.Find("Label").gameObject.AddOrGet<LocText>();
				settingLabel.text = label;
				if (tooltip.Any())
					UIUtils.AddSimpleTooltipToObject(settingLabel.transform, tooltip, alignCenter: true, onBottom: true);

				toggle.SetCheckmark("Background/Checkmark");
				toggle.OnClick += onToggleChange;
				optionToggle = SettingsToggles[id] = toggle;
			}
			optionToggle.gameObject.SetActive(true);
			return optionToggle;
		}

		public FInputField2 AddOrGetLobbySettingsEntry_NumInput(string id, System.Action<int> onInputChanged, string label, string tooltip = "", string placeholder = "", int defaultValue = 0)
		{
			if (!SettingsNumberInputs.TryGetValue(id, out FInputField2 numOption))
			{
				var go = Util.KInstantiateUI(NumberInputPrefab, SettingsContainer, true);
				var numberInput = go.transform.Find("Input").gameObject.AddOrGet<FInputField2>();
				numberInput.Text = string.Empty;
				numberInput.inputField.characterLimit = 10;
				var settingLabel = go.transform.Find("Label").gameObject.AddOrGet<LocText>();
				numberInput.transform.Find("TextArea/Placeholder").gameObject.GetComponent<LocText>().SetText(placeholder);

				settingLabel.text = label;
				if (tooltip.Any())
					UIUtils.AddSimpleTooltipToObject(settingLabel.transform, tooltip, alignCenter: true, onBottom: true);

				numberInput.AddListener(text => ParseNumber(text, onInputChanged));
				numOption = SettingsNumberInputs[id] = numberInput;
			}
			numOption.SetTextFromData(defaultValue.ToString());
			numOption.transform.parent.gameObject.SetActive(true);
			numOption.SetInteractable(true);
			return numOption;
		}

		static void ParseNumber(string text, System.Action<int> OnParse)
		{
			if (int.TryParse(text, out int value))
				OnParse(value);
		}

		public FInputField2 AddOrGetLobbySettingsEntry_TextInput(string id, System.Action<string> onTextChanged, string label, string tooltip = "", string placeholder = "", string value = "", int characterLimit = 16)
		{
			if (!SettingsTextInputs.TryGetValue(id, out FInputField2 textInput))
			{
				var go = Util.KInstantiateUI(NumberInputPrefab, SettingsContainer, true);
				var input = go.transform.Find("Input").gameObject.AddOrGet<FInputField2>();
				input.inputField.contentType = TMPro.TMP_InputField.ContentType.Standard;
				input.Text = string.Empty;
				input.inputField.characterLimit = characterLimit;
				var settingLabel = go.transform.Find("Label").gameObject.AddOrGet<LocText>();
				input.transform.Find("TextArea/Placeholder").gameObject.GetComponent<LocText>().SetText(placeholder);

				settingLabel.text = label;
				if (tooltip.Any())
					UIUtils.AddSimpleTooltipToObject(settingLabel.transform, tooltip, alignCenter: true, onBottom: true);

				input.AddListener(text => onTextChanged(text));
				textInput = SettingsTextInputs[id] = input;
			}
			textInput.SetTextFromData(value);
			textInput.transform.parent.gameObject.SetActive(true);
			textInput.SetInteractable(true);
			return textInput;
		}

		public FCycle AddOrGetLobbySettingsEntry_Cycle(string id, List<FCycle.Option> options, System.Action<FCycle.Option> onOptionSelect, string label, string tooltip = "")
		{
			if (!SettingsCycles.TryGetValue(id, out var optionCycle))
			{
				var cycle = Util.KInstantiateUI(CyclePrefab, SettingsContainer, true).AddOrGet<FCycle>();

				cycle.SetDescriptionFormatter(desc => desc.Replace("\n\n", "\n"));
				var settingLabel = cycle.transform.Find("Label").gameObject.AddOrGet<LocText>();
				settingLabel.text = label;
				if (tooltip.Any())
					UIUtils.AddSimpleTooltipToObject(settingLabel.transform, tooltip, alignCenter: true, onBottom: true);

				cycle.Initialize(
					cycle.transform.Find("Left").gameObject.AddOrGet<FButton>(),
					cycle.transform.Find("Right").gameObject.AddOrGet<FButton>(),
					cycle.transform.Find("ChoiceLabel").gameObject.AddOrGet<LocText>(),
					cycle.transform.Find("ChoiceLabel/Description").gameObject.AddOrGet<LocText>());

				cycle.Options = options;
				cycle.OnChange += onOptionSelect;
				optionCycle = SettingsCycles[id] = cycle;
			}
			optionCycle.gameObject.SetActive(true);
			return optionCycle;
		}
		void OnLobbyJoinClicked(LobbyListEntry lobby)
		{
			using var _ = Profiler.Scope();

			if (lobby.TransportId == "steamworks" || lobby.IsLan)
			{
				if (lobby.HasPassword)
					OpenPasswordDialogue(lobby.LobbyId);
				else
					JoinSteamLobby(lobby.LobbyId);

				return;
			}

			var provider = TransportRegistry.GetExternalProvider(lobby.TransportId);
			if (provider == null)
			{
				ShowCustomTransportError("That transport is no longer available.");
				return;
			}

			if (provider.RequiresLogin && provider.LoginState != ExternalTransportLoginState.Ready)
			{
				ShowCustomTransportError(string.IsNullOrWhiteSpace(provider.LoginMessage)
					? "Provider login is not ready yet."
					: provider.LoginMessage);
				return;
			}

			if (lobby.HasPassword)
			{
				ShowCustomTransportError("Password-protected custom lobbies are not supported yet.");
				return;
			}

			string displayName = Configuration.Instance.Host.LanSettings.DisplayName;
			if (string.IsNullOrWhiteSpace(displayName))
				displayName = Utils.GetLocalPlayerName();
			Configuration.Instance.Host.LanSettings.DisplayName = displayName;

			var settings = new Dictionary<string, string>(lobby.JoinSettings ?? new Dictionary<string, string>());
			settings["transportId"] = provider.Id;
			settings["displayName"] = displayName;
			settings["isHost"] = "0";

			provider.PersistSettings(false, settings);

			Configuration.Instance.Client.CustomTransportId = provider.Id;
			Configuration.Instance.Save();

			if (!NetworkConfig.ConnectCustom(provider.Id, settings))
			{
				ShowCustomTransportError("Failed to start the custom transport.");
				return;
			}

			Show(false);
		}

		void StoreHostConfigurationSettings()
		{
			using var _ = Profiler.Scope();

			Configuration.Instance.Host.Lobby.IsPrivate = PrivateLobbyCheckbox.On;
			string lobbySize = LobbySize.Text;
			if (lobbySize.Any())
			{
				if (!int.TryParse(lobbySize, out int maxLobbySize))
					maxLobbySize = NetworkConfig.LOBBY_SIZE_MIN;
				maxLobbySize = Mathf.Clamp(maxLobbySize, NetworkConfig.LOBBY_SIZE_MIN, NetworkConfig.LOBBY_SIZE_MAX);
				Configuration.Instance.Host.MaxLobbySize = maxLobbySize;
			}
			else
			{
				Configuration.Instance.Host.MaxLobbySize = NetworkConfig.LOBBY_SIZE_DEFAULT;
			}

			string password = PasswortInput.Text;
			if (password.Any())
			{
				Configuration.Instance.Host.Lobby.RequirePassword = true;
				Configuration.Instance.Host.Lobby.PasswordHash = PasswordHelper.HashPassword(password);
			}
			else
			{
				Configuration.Instance.Host.Lobby.RequirePassword = false;
				Configuration.Instance.Host.Lobby.PasswordHash = string.Empty;
			}
			Configuration.Instance.Save();
		}

		void StartHostingGame()
		{
			switch (CurrentHostMode)
			{
				case HostMode.Steam:
					StartHostingSteamGame();
					break;
				case HostMode.LAN:
					StartHostingLanGame();
					break;
				case HostMode.Custom:
					StartHostingCustomGame();
					break;
			}
		}
		private void StartHostingLanGame()
		{
			using var _ = Profiler.Scope();
			NetworkConfig.UpdateLanTransport();

			string ipAdress = HostIPInput.Text;
			string portText = HostPortInput.Text;

			if (int.TryParse(portText, out int port))
			{
				Configuration.Instance.Host.LanSettings.Ip = ipAdress;
				Configuration.Instance.Host.LanSettings.Port = port;
				Configuration.Instance.Save();

				string lobbySize = LobbySize.Text;
				if (lobbySize.Any())
				{
					if (!int.TryParse(lobbySize, out int maxLobbySize))
						maxLobbySize = NetworkConfig.LOBBY_SIZE_MIN;
					maxLobbySize = Mathf.Clamp(maxLobbySize, NetworkConfig.LOBBY_SIZE_MIN, NetworkConfig.LOBBY_SIZE_MAX);
					Configuration.Instance.Host.MaxLobbySize = maxLobbySize;
				}
				else
				{
					Configuration.Instance.Host.MaxLobbySize = NetworkConfig.LOBBY_SIZE_DEFAULT;
				}

				Debug.Log("Trying to start LAN lobby with IP: " + ipAdress + " and Port: " + portText);

				if (Utils.IsInGame())
				{
					NetworkConfig.StartServer();
				}
				else
				{
					MultiplayerSession.ShouldHostAfterLoad = true; // Set flag to start hosting after loading

					string saveForCurrentDlc = SaveLoader.GetLatestSaveForCurrentDLC();
					bool hasVersionCompatibleSave = !string.IsNullOrEmpty(saveForCurrentDlc) && System.IO.File.Exists(saveForCurrentDlc);
					if (hasVersionCompatibleSave)
					{
						DebugConsole.Log($"[UnityMultiplayerScreen/StartHostingGame] Found existing compatible savefile. Opening load sequence");
						MainMenu.Instance?.LoadGame();
						RegisterOnExitLoadScreenTriggers();
					}
					else
					{
						DebugConsole.Log("$[UnityMultiplayerScreen/StartHostingGame] No saves found! Running new game sequence.");
						MainMenu.Instance?.NewGame();
					}
				}
				Show(false);
			}
		}

		private void StartHostingSteamGame()
		{
			using var _ = Profiler.Scope();
			NetworkConfig.UpdateTransport(NetworkConfig.NetworkTransport.STEAMWORKS);

			// Save the host config
			StoreHostConfigurationSettings();

			if (Utils.IsInGame())
			{
				NetworkConfig.StartServer();
			}
			else
			{
				MultiplayerSession.ShouldHostAfterLoad = true; // Set flag to start hosting after loading

				string saveForCurrentDlc = SaveLoader.GetLatestSaveForCurrentDLC();
				bool hasVersionCompatibleSave = !string.IsNullOrEmpty(saveForCurrentDlc) && System.IO.File.Exists(saveForCurrentDlc);
				if (hasVersionCompatibleSave)
				{
					DebugConsole.Log($"[UnityMultiplayerScreen/StartHostingGame] Found existing compatible savefile. Opening load sequence");
					MainMenu.Instance?.LoadGame();
					RegisterOnExitLoadScreenTriggers();
				}
				else
				{
					DebugConsole.Log("$[UnityMultiplayerScreen/StartHostingGame] No saves found! Running new game sequence.");
					MainMenu.Instance?.NewGame();
				}
			}
			Show(false);
		}
		void RegisterOnExitLoadScreenTriggers()
		{
			using var _ = Profiler.Scope();

			LoadScreen.Instance.closeButton.onClick += OnLoadScreenExited;
			UI_Patches.OnLoadScreenExited = OnLoadScreenExited;
		}
		void OnLoadScreenExited()
		{
			using var _ = Profiler.Scope();

			UI_Patches.OnLoadScreenExited = null;
			LoadScreen.Instance.closeButton.onClick -= OnLoadScreenExited;
			MultiplayerSession.ShouldHostAfterLoad = false; // Reset the flag if the load screen is closed
			OpenFromMainMenu();
		}
	}
}


