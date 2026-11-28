using ONI_Together.DebugTools;
using ONI_Together.Misc;
using System;
using System.Collections.Generic;

namespace ONI_Together.Networking.Transport.External
{
    /// <summary>
    /// Builds the shared lobby advertisement for custom transports and refreshes it
    /// while the host is in game so the server browser can show colony metadata.
    /// </summary>
    internal static class ExternalLobbyMetadata
    {
        public static ExternalTransportLobbyAdvertisement BuildAdvertisement()
        {
            try
            {
                string displayName = Configuration.Instance.Host.LanSettings.DisplayName;
                if (string.IsNullOrWhiteSpace(displayName))
                    displayName = Utils.GetLocalPlayerName();

                string lobbyName = Configuration.Instance.Host.Lobby.LobbyName;
                if (string.IsNullOrWhiteSpace(lobbyName))
                    lobbyName = $"{displayName}'s Lobby";

                var data = new Dictionary<string, string>
                {
                    ["colony_name"] = GetColonyName(),
                    // GameClock.GetCycle() is 0-based; the HUD, presence and the
                    // LiteNetLib lobby advertisement all display it as 1-based.
                    ["cycle"] = (GameClock.Instance != null ? GameClock.Instance.GetCycle() + 1 : 0).ToString(),
                    ["duplicant_alive"] = (global::Components.LiveMinionIdentities?.Count ?? 0).ToString(),
                    ["duplicant_count"] = (global::Components.MinionIdentities?.Count ?? 0).ToString()
                };

                return new ExternalTransportLobbyAdvertisement
                {
                    Name = lobbyName,
                    HostName = displayName,
                    Visibility = ToExternalVisibility(Configuration.Instance.Host.Lobby.EffectiveVisibility),
                    HasPassword = false,
                    PasswordHash = string.Empty,
                    MaxPlayers = Configuration.Instance.Host.MaxLobbySize,
                    Data = data
                };
            }
            catch (Exception ex)
            {
                DebugConsole.LogWarning($"[ExternalLobbyMetadata] Could not build advertisement: {ex.Message}");
                return new ExternalTransportLobbyAdvertisement();
            }
        }

        /// <summary>
        /// Called periodically by the host while in game. The transport decides how
        /// to publish the fields (for example EOS lobby attributes).
        /// </summary>
        public static void UpdateGameInfo()
        {
            if (!MultiplayerSession.IsHost || !MultiplayerSession.InActiveSession)
                return;

            var provider = NetworkConfig.ActiveExternalProvider;
            if (provider == null)
                return;

            if (!provider.SupportsLobbyBrowser && !provider.SupportsLobbyVisibility)
                return;

            provider.SetLobbyAdvertisement(BuildAdvertisement());
        }

        private static string GetColonyName()
        {
            try
            {
                string name = SaveGame.Instance?.BaseName;
                return string.IsNullOrWhiteSpace(name) ? string.Empty : name;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static ExternalTransportLobbyVisibility ToExternalVisibility(LobbyVisibility visibility)
        {
            switch (visibility)
            {
                case LobbyVisibility.FriendsOnly:
                    return ExternalTransportLobbyVisibility.FriendsOnly;
                case LobbyVisibility.Private:
                    return ExternalTransportLobbyVisibility.Private;
                default:
                    return ExternalTransportLobbyVisibility.Public;
            }
        }
    }
}
