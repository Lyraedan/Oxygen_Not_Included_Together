using DiscordRPC;
using DiscordRPC.Exceptions;
using DiscordRPC.Message;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.Transport.Relay;
using ONI_Together.Networking.Transport.Steamworks;
using ONI_Together.UI;
using Steamworks;
using System;
using System.Collections;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together
{
    public class DiscordRichPresence : MonoBehaviour
    {
        private const string APP_ID = "1511834433542688870";
        private const string LARGE_IMAGE_KEY = "oni_together_logo";
        private const string LARGE_IMAGE_TEXT = "ONI Together";
        private const float PRESENCE_UPDATE_INTERVAL = 5f;

        // Kept for the whole run, a player who closes Discord while playing can still reconnect
        private static ulong _userId;
        internal static string UserName { get; private set; } = string.Empty;
        internal static ulong UserId => Configuration.Instance.UseDiscordRichPresence ? _userId : 0;

        private DiscordRpcClient _client;
        private System.DateTime _sessionStartTime = System.DateTime.UtcNow;
        private bool _hasRecordedStartTime;
        private float _presenceUpdateTimer;
        
        private ClusterIcons.Entry? _cachedAstroidData;
        private bool _hasCachedAstroidData;
        private string _lastPresenceError;

        private int _activeWorldChangedHandle;

        private void Start()
        {
            try
            {
                _client = new DiscordRpcClient(APP_ID);
                _client.OnReady += OnDiscordReady;
                _client.OnError += OnDiscordError;
                _client.OnJoin += OnDiscordJoin;

                try
                {
                    _client.RegisterUriScheme("457140");
                }
                catch (Exception ex)
                {
                    DebugConsole.LogWarning($"[DiscordRichPresence] URI scheme registration failed: {ex.Message}");
                }

                _client.Initialize();

                DebugConsole.Log("[DiscordRichPresence] Initialized");
            }
            catch (Exception ex)
            {
                DebugConsole.LogError($"[DiscordRichPresence] Failed to initialize: {ex.Message}");
                enabled = false;
                return;
            }

            if (Game.Instance != null)
            {
                _hasRecordedStartTime = true;
                Game.Instance.OnSpawnComplete += RefreshAstroid;
                _activeWorldChangedHandle = Game.Instance.Subscribe((int) GameHashes.ActiveWorldChanged, OnActiveWorldChanged);
            }

            App.OnPostLoadScene += OnSceneLoaded;
        }

        private void OnSceneLoaded()
        {
            if (Game.Instance != null && !_hasRecordedStartTime)
            {
                _sessionStartTime = System.DateTime.UtcNow;
                _hasRecordedStartTime = true;
            }

            _hasCachedAstroidData = false;
        }

        private void RefreshAstroid()
        {
            _hasCachedAstroidData = false;
        }

        private void OnActiveWorldChanged(object data)
        {
            RefreshAstroid();
        }

        private void Update()
        {
            if (_client != null)
                _client.Invoke();

            _presenceUpdateTimer += Time.unscaledDeltaTime;
            if (_presenceUpdateTimer >= PRESENCE_UPDATE_INTERVAL)
            {
                _presenceUpdateTimer = 0f;
                UpdatePresence();
            }
        }

        private void UpdatePresence()
        {
            using var _ = Profiler.Scope();
            
            if (_client == null || !_client.IsInitialized)
                return;

            if (!Configuration.Instance.UseDiscordRichPresence)
            {
                _client.ClearPresence();
                return;
            }

            var info = PresenceInfo.Capture();

            var presence = new RichPresence
            {
                Assets = new DiscordRPC.Assets
                {
                    LargeImageKey = LARGE_IMAGE_KEY,
                    LargeImageText = LARGE_IMAGE_TEXT
                },
                Timestamps = new DiscordRPC.Timestamps
                {
                    Start = (System.DateTime?)_sessionStartTime
                }
            };

            // Cluster data is only valid once a save is loaded. Resolving it on the
            // frontend throws inside Klei's GetCurrentQualitySetting (see ClusterIcons).
            if (info.InGame)
            {
                var asteroid = GetAstroidData();
                if (asteroid.HasValue)
                {
                    presence.Assets.SmallImageKey = asteroid.Value.IconUrl;
                    presence.Assets.SmallImageText = asteroid.Value.Name;
                }
            }

            if (!string.IsNullOrEmpty(info.Details))
                presence.Details = info.Details;

            if (!string.IsNullOrEmpty(info.State))
                presence.State = info.State;

            if (info.InSession)
            {
                string party_id = info.DedicatedServer ? $"oni_together_{RelaySession.ServerSessionId}" : "oni_together_session";
                bool isPublic = false;
                NetworkConfig.GetPartySizes(out int partySize, out int partyMax);
                
                if (_client.HasRegisteredUriScheme && info.SteamTransport && SteamLobby.InLobby)
                {
                    party_id = $"{SteamLobby.CurrentLobby.m_SteamID}";
                    string visibility = SteamMatchmaking.GetLobbyData(SteamLobby.CurrentLobby, "visibility");
                    isPublic = visibility != "private";
                    if (isPublic)
                    {
                        presence.Secrets = new DiscordRPC.Secrets
                        {
                            JoinSecret = $"{SteamLobby.CurrentLobbyCode}"
                        };
                    }
                }

                presence.Party = new DiscordRPC.Party
                {
                    ID = party_id,
                    Size = partySize,
                    Max = partyMax,
                    Privacy = isPublic ? Party.PrivacySetting.Public : Party.PrivacySetting.Private,
                };
            }

            try
            {
                _client.SetPresence(presence);
                _lastPresenceError = null;
            }
            catch (BadPresenceException ex)
            {
                // Never let a rejected presence escape into Update and repeat every tick.
                if (_lastPresenceError != ex.Message)
                {
                    _lastPresenceError = ex.Message;
                    DebugConsole.LogWarning($"[DiscordRichPresence] Discord rejected presence: {ex.Message}");
                }
            }
            catch (Exception ex)
            {
                if (_lastPresenceError != ex.Message)
                {
                    _lastPresenceError = ex.Message;
                    DebugConsole.LogWarning($"[DiscordRichPresence] Failed to update presence: {ex.Message}");
                }
            }
        }

        private void OnDiscordReady(object sender, ReadyMessage msg)
        {
            DebugConsole.Log($"[DiscordRichPresence] Discord RPC ready for user {msg.User.Username}");
            _userId = msg.User.ID;
            UserName = msg.User.Username;
            UpdatePresence();
        }

        private void OnDiscordError(object sender, ErrorMessage msg)
        {
            DebugConsole.LogError($"[DiscordRichPresence] Error: {msg.Message}");
        }

        private void OnDiscordJoin(object sender, JoinMessage msg)
        {
            DebugConsole.Log($"[DiscordRichPresence] Join with secret: {msg.Secret}");

            if (msg.Secret != null)
            {
                if (LobbyCodeHelper.TryParseCode(msg.Secret, out ulong lobbyId))
                {
                    DebugConsole.Log($"[DiscordRichPresence] Joining Steam lobby: {lobbyId}");
                    NetworkConfig.UpdateTransport(NetworkConfig.NetworkTransport.STEAMWORKS);
                    StartCoroutine(JoinViaDiscord(lobbyId.AsCSteamID()));
                }
            }
        }

        private System.Collections.IEnumerator JoinViaDiscord(CSteamID lobbyId)
        {
            SteamMatchmaking.RequestLobbyData(lobbyId);
            yield return new WaitForSeconds(0.5f);

            string hasPassword = SteamMatchmaking.GetLobbyData(lobbyId, "has_password");
            if (hasPassword == "1")
            {
                UnityPasswordInputDialogueUI.ShowPasswordDialogueFor(lobbyId.m_SteamID);
            }
            else
            {
                SteamLobby.JoinLobby(lobbyId);
            }
        }

        private void OnDestroy()
        {
            if (_client != null)
            {
                if (_client.IsInitialized)
                    _client.ClearPresence();
                _client.Dispose();
                _client = null;
            }

            if (Game.Instance != null)
            {
                Game.Instance.OnSpawnComplete -= RefreshAstroid;
                Game.Instance.Unsubscribe(ref _activeWorldChangedHandle);
            }

            App.OnPostLoadScene -= OnSceneLoaded;
        }

        public ClusterIcons.Entry? GetAstroidData()
        {
            using var _ = Profiler.Scope();

            if (!_hasCachedAstroidData)
            {
                _cachedAstroidData = ClusterIcons.ResolveCurrent();
                _hasCachedAstroidData = true;
            }

            return _cachedAstroidData;
        }
    }
}
