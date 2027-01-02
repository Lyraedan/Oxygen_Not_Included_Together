using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using PeterHan.PLib.Options;
using UnityEngine;

namespace ONI_Together
{
    [Serializable]
    [ConfigFile(SharedConfigLocation: true)]
    public class Configuration : SingletonOptions<Configuration>, IOptions
    {
 
        [JsonProperty]
        public HostSettings Host { get; set; } = new HostSettings();

        [JsonProperty]
        public ClientSettings Client { get; set; } = new ClientSettings();

        [JsonProperty]
        public NetworkSettings Network { get; set; } = new NetworkSettings();

        [Option("STRINGS.UI.CONFIGURATION.TITLES.HOST_SETTINGS.MAX_MESSAGES_PER_POLL", "STRINGS.UI.CONFIGURATION.TOOLTIPS.HOST_SETTINGS.MAX_MESSAGES_PER_POLL", "STRINGS.UI.CONFIGURATION.HEADERS.A_HOST_SETTINGS")]
        [JsonIgnore]
        public int HostMaxMessagesPerPoll
        {
            get => Host.MaxMessagesPerPoll;
            set => Host.MaxMessagesPerPoll = Mathf.Clamp(value, 1, 1024);
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.HOST_SETTINGS.SAVE_FILE_TRANSFER_CHUNK", "STRINGS.UI.CONFIGURATION.TOOLTIPS.HOST_SETTINGS.SAVE_FILE_TRANSFER_CHUNK", "STRINGS.UI.CONFIGURATION.HEADERS.A_HOST_SETTINGS")]
        [JsonIgnore]
        public int SaveFileTransferChunkKB
        {
            get => Host.SaveFileTransferChunkKB;
            set => Host.SaveFileTransferChunkKB = Mathf.Clamp(value, 1, 1024);
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.HOST_SETTINGS.SERVER_SETTINGS.TIMEOUT_SECONDS", "STRINGS.UI.CONFIGURATION.TOOLTIPS.HOST_SETTINGS.SERVER_SETTINGS.TIMEOUT_SECONDS", "STRINGS.UI.CONFIGURATION.HEADERS.A_HOST_SETTINGS")]
        [JsonIgnore]
        public int HostTimeoutSeconds
        {
            get => Host.TimeoutSeconds;
            set => Host.TimeoutSeconds = Mathf.Max(value, 30);
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.HOST_SETTINGS.SERVER_SETTINGS.HARD_SYNC_CYCLE_INTERVAL", "STRINGS.UI.CONFIGURATION.TOOLTIPS.HOST_SETTINGS.SERVER_SETTINGS.HARD_SYNC_CYCLE_INTERVAL", "STRINGS.UI.CONFIGURATION.HEADERS.A_HOST_SETTINGS")]
        [JsonIgnore]
        public int HardSyncCycleInterval
        {
            get => Host.Server.GetHardSyncCycleInterval();
            set => Host.Server.SetHardSyncCycleInterval(value);
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.HOST_SETTINGS.SERVER_SETTINGS.PAUSE_SIM_ON_PLAYER_DISCONNECT", "STRINGS.UI.CONFIGURATION.TOOLTIPS.HOST_SETTINGS.SERVER_SETTINGS.PAUSE_SIM_ON_PLAYER_DISCONNECT", "STRINGS.UI.CONFIGURATION.HEADERS.A_HOST_SETTINGS")]
        [JsonIgnore]
        public bool PauseSimOnPlayerDisconnect
        {
            get => Host.Server.PauseSimOnPlayerDisconnect;
            set => Host.Server.PauseSimOnPlayerDisconnect = value;
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.HOST_SETTINGS.SERVER_SETTINGS.SERVER_TICK_RATE", "STRINGS.UI.CONFIGURATION.TOOLTIPS.HOST_SETTINGS.SERVER_SETTINGS.SERVER_TICK_RATE", "STRINGS.UI.CONFIGURATION.HEADERS.A_HOST_SETTINGS")]
        [JsonIgnore]
        public ServerTickRate ServerTickRate
        {
            get => Host.Server.TickRate;
            set => Host.Server.TickRate = value;
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.CLIENT_SETTINGS.MAX_MESSAGES_PER_POLL", "STRINGS.UI.CONFIGURATION.TOOLTIPS.CLIENT_SETTINGS.MAX_MESSAGES_PER_POLL", "STRINGS.UI.CONFIGURATION.HEADERS.B_CLIENT_SETTINGS")]
        [JsonIgnore]
        public int ClientMaxMessagesPerPoll
        {
            get => Client.MaxMessagesPerPoll;
            set => Client.MaxMessagesPerPoll = Mathf.Clamp(value, 1, 1024);
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.CLIENT_SETTINGS.TIMEOUT_SECONDS", "STRINGS.UI.CONFIGURATION.TOOLTIPS.CLIENT_SETTINGS.TIMEOUT_SECONDS", "STRINGS.UI.CONFIGURATION.HEADERS.B_CLIENT_SETTINGS")]
        [JsonIgnore]
        public int ClientTimeoutSeconds
        {
            get => Client.TimeoutSeconds;
            set => Client.TimeoutSeconds = Mathf.Max(value, 30);
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.LAN_SETTINGS.LAN_TRANSPORT", "STRINGS.UI.CONFIGURATION.TOOLTIPS.LAN_SETTINGS.LAN_TRANSPORT", "STRINGS.UI.CONFIGURATION.HEADERS.C_NETWORK_SETTINGS")]
        [JsonIgnore]
        public LanTransportType LanTransport
        {
            get => Host.LanSettings.Transport;
            set => Host.LanSettings.Transport = value;
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.LAN_SETTINGS.LAN_DISPLAY_NAME", "STRINGS.UI.CONFIGURATION.TOOLTIPS.LAN_SETTINGS.LAN_DISPLAY_NAME", "STRINGS.UI.CONFIGURATION.HEADERS.C_NETWORK_SETTINGS")]
        [JsonIgnore]
        public string LanDisplayName
        {
            get => Host.LanSettings.DisplayName;
            set => Host.LanSettings.DisplayName = value;
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.NETWORK_SETTINGS.ENABLE_PACKET_QUEUE", "STRINGS.UI.CONFIGURATION.TOOLTIPS.NETWORK_SETTINGS.ENABLE_PACKET_QUEUE", "STRINGS.UI.CONFIGURATION.HEADERS.C_NETWORK_SETTINGS")]
        [JsonIgnore]
        public bool EnablePacketQueue
        {
            get => Network.EnablePacketQueue;
            set => Network.EnablePacketQueue = value;
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.NETWORK_SETTINGS.MAX_PACKETS_PER_SECOND", "STRINGS.UI.CONFIGURATION.TOOLTIPS.NETWORK_SETTINGS.MAX_PACKETS_PER_SECOND", "STRINGS.UI.CONFIGURATION.HEADERS.C_NETWORK_SETTINGS")]
        [JsonIgnore]
        public int MaxPacketsPerSecond
        {
            get => Network.MaxPacketsPerSecond;
            set => Network.MaxPacketsPerSecond = Mathf.Clamp(value, 500, 1000);
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.NETWORK_SETTINGS.BYPASS_PROTOCOL_CHECKS", "STRINGS.UI.CONFIGURATION.TOOLTIPS.NETWORK_SETTINGS.BYPASS_PROTOCOL_CHECKS", "STRINGS.UI.CONFIGURATION.HEADERS.C_NETWORK_SETTINGS")]
        [JsonIgnore]
        public bool BypassProtocolCompatibilityChecks
        {
            get => Network.BypassProtocolCompatibilityChecks;
            set => Network.BypassProtocolCompatibilityChecks = value;
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.CURSOR_SETTINGS.RANDOM_COLOR", "STRINGS.UI.CONFIGURATION.TOOLTIPS.CURSOR_SETTINGS.RANDOM_COLOR", "STRINGS.UI.CONFIGURATION.HEADERS.D_CURSOR_SETTINGS")]
        [JsonIgnore]
        public bool UseRandomPlayerColor
        {
            get => Client.UseRandomPlayerColor;
            set => Client.UseRandomPlayerColor = value;
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.CURSOR_SETTINGS.CURSOR_COLOR", "STRINGS.UI.CONFIGURATION.TOOLTIPS.CURSOR_SETTINGS.CURSOR_COLOR", "STRINGS.UI.CONFIGURATION.HEADERS.D_CURSOR_SETTINGS")]
        [JsonIgnore]
        public Color32 CursorColor
        {
            get => Client.PlayerColor.ToColor32();
            set => Client.PlayerColor.SetFromColor32(value);
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.CURSOR_SETTINGS.ENABLE_PLAYER_TINTS", "STRINGS.UI.CONFIGURATION.TOOLTIPS.CURSOR_SETTINGS.ENABLE_PLAYER_TINTS", "STRINGS.UI.CONFIGURATION.HEADERS.D_CURSOR_SETTINGS")]
        [JsonIgnore]
        public bool EnablePlayerTints
        {
            get => Client.EnablePlayerTints;
            set => Client.EnablePlayerTints = value;
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.MISC_SETTINGS.PUFT_LOADINGSCREEN", "STRINGS.UI.CONFIGURATION.TOOLTIPS.MISC_SETTINGS.PUFT_LOADINGSCREEN", "STRINGS.UI.CONFIGURATION.HEADERS.E_MISC_SETTINGS")]
        [JsonIgnore]
        public bool PuftAsLoadingIcon
        {
            get => Client.PuftAsLoadingIcon;
            set => Client.PuftAsLoadingIcon = value;
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.MISC_SETTINGS.LOADINGSCREEN_COLOR", "STRINGS.UI.CONFIGURATION.TOOLTIPS.MISC_SETTINGS.LOADINGSCREEN_COLOR", "STRINGS.UI.CONFIGURATION.HEADERS.E_MISC_SETTINGS")]
        [JsonIgnore]
        public bool UseCustomLoadingScreenColor
        {
            get => Client.UseCustomLoadingScreenColor;
            set => Client.UseCustomLoadingScreenColor = value;
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.MISC_SETTINGS.USE_DISCORD_RICH_PRESENCE", "STRINGS.UI.CONFIGURATION.TOOLTIPS.MISC_SETTINGS.USE_DISCORD_RICH_PRESENCE", "STRINGS.UI.CONFIGURATION.HEADERS.E_MISC_SETTINGS")]
        [JsonIgnore]
        public bool UseDiscordRichPresence
        {
            get => Client.Discord.UseDiscordRichPresence;
            set => Client.Discord.UseDiscordRichPresence = value;
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.MISC_SETTINGS.USE_STEAM_RICH_PRESENCE", "STRINGS.UI.CONFIGURATION.TOOLTIPS.MISC_SETTINGS.USE_STEAM_RICH_PRESENCE", "STRINGS.UI.CONFIGURATION.HEADERS.E_MISC_SETTINGS")]
        [JsonIgnore]
        public bool UseSteamRichPresence
        {
            get => Client.Steam?.UseSteamRichPresence ?? true;
            set
            {
                Client.Steam ??= new SteamSettings();
                Client.Steam.UseSteamRichPresence = value;
            }
        }

        public static T GetHostProperty<T>(string propertyName)
        {
            return Instance.GetProperty<T>(Instance.Host, propertyName);
        }

        public static T GetClientProperty<T>(string propertyName)
        {
            return Instance.GetProperty<T>(Instance.Client, propertyName);
        }

        public static void SetHostProperty<T>(string propertyName, T value)
        {
            Instance.SetProperty(Instance.Host, propertyName, value);
            Instance.Save();
        }

        public static void SetClientProperty<T>(string propertyName, T value)
        {
            Instance.SetProperty(Instance.Client, propertyName, value);
            Instance.Save();
        }

        private T GetProperty<T>(object obj, string propertyName)
        {
            var prop = obj.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);

            if (prop == null)
                throw new ArgumentException($"Property '{propertyName}' not found on {obj.GetType().Name}");

            if (!typeof(T).IsAssignableFrom(prop.PropertyType))
                throw new InvalidCastException($"Property '{propertyName}' is of type {prop.PropertyType}, not {typeof(T)}");

            return (T)prop.GetValue(obj);
        }

        private void SetProperty<T>(object obj, string propertyName, T value)
        {
            var prop = obj.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);

            if (prop == null)
                throw new ArgumentException($"Property '{propertyName}' not found on {obj.GetType().Name}");

            if (!typeof(T).IsAssignableFrom(prop.PropertyType))
                throw new InvalidCastException($"Value of type {typeof(T)} cannot be assigned to property '{propertyName}'");

            prop.SetValue(obj, value);
        }

        public void Save()
        {
            POptions.WriteSettings(this);
        }

        public IEnumerable<IOptionsEntry> CreateOptions()
        {
            return new List<IOptionsEntry>();
        }

        public void OnOptionsChanged()
        {
            Instance = this;
        }
    }

    [Serializable]
    public class HostSettings
    {
        [JsonProperty] public int NetworkTransport { get; set; } = 0;
        [JsonProperty] public int MaxLobbySize { get; set; } = 4;
        [JsonProperty] public int MaxMessagesPerPoll { get; set; } = 256;
        [JsonProperty] public int SaveFileTransferChunkKB { get; set; } = 256;
        [JsonProperty] public int TimeoutSeconds { get; set; } = 30;
        [JsonProperty] public string CustomTransportId { get; set; } = string.Empty;
        [JsonProperty] public Dictionary<string, Dictionary<string, string>> CustomTransportSettings { get; set; } = new();

        [JsonProperty] public LanSettings LanSettings { get; set; } = new LanSettings();
        [JsonProperty] public LobbySettings Lobby { get; set; } = new LobbySettings();
        [JsonProperty] public ServerSettings Server { get; set; } = new ServerSettings();

    }

    [Serializable]
    public class ClientSettings
    {
        [JsonProperty] public int MaxMessagesPerPoll { get; set; } = 256;
        [JsonProperty] public string CustomTransportId { get; set; } = string.Empty;
        [JsonProperty] public Dictionary<string, Dictionary<string, string>> CustomTransportSettings { get; set; } = new();
        [JsonProperty] public bool UseRandomPlayerColor { get; set; } = true;
        [JsonProperty] public ColorRGB PlayerColor { get; set; } = new ColorRGB(255, 255, 255);
        [JsonProperty] public bool EnablePlayerTints { get; set; } = true;
        [JsonProperty] public LanSettings LanSettings { get; set; } = new LanSettings();
        [JsonProperty] public bool PuftAsLoadingIcon { get; set; } = true;
        [JsonProperty] public bool UseCustomLoadingScreenColor { get; set; } = true;
        [JsonProperty] public int TimeoutSeconds { get; set; } = 30;
        [JsonProperty] public bool ChatWindowPositionSaved { get; set; } = false;
        [JsonProperty] public float ChatPositionX { get; set; } = 0;
        [JsonProperty] public float ChatPositionY { get; set; } = 250;
		[JsonProperty] public bool ChatWindowDimensionsSaved { get; set; } = false;
		[JsonProperty] public float ChatWidth { get; set; } = 400;
        [JsonProperty] public float ChatHeight { get; set; } = 230;
        [JsonProperty] public bool ChatWindowExpanded { get; set; } = true;

        [JsonProperty] public DiscordSettings Discord { get; set; } = new DiscordSettings();
        [JsonProperty] public SteamSettings Steam { get; set; } = new SteamSettings();
    }

    [Serializable]
    public class DiscordSettings
    {
        [JsonProperty] public bool UseDiscordRichPresence { get; set; } = true;
    }

    [Serializable]
    public class SteamSettings
    {
        [JsonProperty] public bool UseSteamRichPresence { get; set; } = true;
    }

    [Serializable]
    public class ServerSettings
    {
        // Legacy setting from before the interval option. Only read to migrate old configs.
        [JsonProperty("HardSyncAtCycleStart")] public bool LegacyHardSyncAtCycleStart { get; set; } = false;
        [JsonProperty] public int HardSyncCycleInterval { get; set; } = 0;
        [JsonProperty] public bool PauseSimOnPlayerDisconnect { get; set; } = false;
        [JsonProperty] public ServerTickRate TickRate { get; set; } = ServerTickRate.TPS_60;

        public int GetHardSyncCycleInterval()
        {
            int value = HardSyncCycleInterval > 0
                ? HardSyncCycleInterval
                : (LegacyHardSyncAtCycleStart ? 1 : 0);

            return Mathf.Max(value, 0);
        }

        public void SetHardSyncCycleInterval(int value)
        {
            HardSyncCycleInterval = Mathf.Max(value, 0);
            LegacyHardSyncAtCycleStart = false;
        }
    }

    public enum ServerTickRate
    {
        TPS_20 = 0,
        TPS_30 = 1,
        TPS_60 = 2,
        TPS_90 = 3,
        TPS_120 = 4,
        TPS_128 = 5,
    }

    [Serializable]
    public class NetworkSettings
    {
        [JsonProperty] public bool EnablePacketQueue { get; set; } = false;
        [JsonProperty] public int MaxPacketsPerSecond { get; set; } = 500;
        [JsonProperty] public bool BypassProtocolCompatibilityChecks { get; set; } = false;
    }

    [Serializable]
    public enum LobbyVisibility
    {
        Public = 0,
        FriendsOnly = 1,
        Private = 2
    }

    public class LobbySettings
    {
        [JsonProperty] public bool IsPrivate { get; set; } = false;
        [JsonProperty] public LobbyVisibility Visibility { get; set; } = LobbyVisibility.Public;

        public LobbyVisibility EffectiveVisibility =>
            Visibility == LobbyVisibility.Public && IsPrivate
                ? LobbyVisibility.FriendsOnly
                : Visibility;
        [JsonProperty] public bool RequirePassword { get; set; } = false;
        [JsonProperty] public string PasswordHash { get; set; } = "";
        [JsonProperty] public string LobbyName { get; set; } = "";
        [JsonProperty] public string Region { get; set; } = "";
    }

    public enum LanTransportType
    {
        LiteNetLib = 1
    }

    [Serializable]
    public class LanSettings
    {
        [JsonProperty] public string Ip { get; set; } = "127.0.0.1";
        [JsonProperty] public int Port { get; set; } = 8080;
        [JsonProperty] public LanTransportType Transport { get; set; } = LanTransportType.LiteNetLib;
        [JsonProperty] public string DisplayName { get; set; } = "";

        public string GetHashedAddress()
        {
            string value = $"{Ip}:{Port}";
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            return Convert.ToBase64String(bytes);
        }
    }

    [Serializable]
    public class ColorRGB
    {
        public byte R { get; set; }
        public byte G { get; set; }
        public byte B { get; set; }

        public ColorRGB() { }

        public ColorRGB(byte r, byte g, byte b)
        {
            R = r;
            G = g;
            B = b;
        }

        public Color ToColor() => new Color(R / 255f, G / 255f, B / 255f);

        public static ColorRGB FromColor(Color color) =>
            new ColorRGB(
                (byte)(color.r * 255),
                (byte)(color.g * 255),
                (byte)(color.b * 255)
            );

        public Color32 ToColor32()
        {
            return new Color32(R, G, B, 255);
        }

        public void SetFromColor32(Color32 color)
        {
            R = color.r;
            G = color.g;
            B = color.b;
        }

        public override string ToString()
        {
            return $"({R}, {G}, {B})";
        }
    }
}
