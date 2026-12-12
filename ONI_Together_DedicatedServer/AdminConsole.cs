using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ONI_Together_DedicatedServer.Logging;
using ONI_Together_DedicatedServer.ONI;
using ONI_Together_DedicatedServer.Transports;
using Shared.Networking.Dedicated;

namespace ONI_Together_DedicatedServer
{
    internal sealed class AdminConsole
    {
        private readonly DedicatedLiteNetLibServer _server;
        private readonly SaveStore _store;

        public Func<SaveFile?> Colony { get; set; } = () => null;
        // The mods players are checked against: the colony's plus the turned on uploaded ones
        public Func<IReadOnlyList<RelayMod>?> Mods { get; set; } = () => null;

        // The mods the colony's save uses
        public Func<IReadOnlyList<RelayMod>?> SavedMods { get; set; } = () => null;
        public ModLibrary? Library { get; set; }
        public Action ClearMods { get; set; } = () => { };
        public Action ConfigChanged { get; set; } = () => { };
        public Func<string, bool> Restore { get; set; } = _ => false;
        public Func<string, string> Load { get; set; } = _ => "invalid";
        public Action Stop { get; set; } = () => { };
        public Action JoinChanged { get; set; } = () => { };

        public AdminConsole(DedicatedLiteNetLibServer server, SaveStore store)
        {
            _server = server;
            _store = store;
        }

        public string Execute(ulong adminId, string json)
        {
            string result;
            try
            {
                var request = JObject.Parse(json);
                result = Run(adminId, (string?)request["cmd"] ?? string.Empty, (string?)request["key"] ?? string.Empty, (string?)request["value"] ?? string.Empty);
            }
            catch (Exception ex) when (ex is JsonException || ex is InvalidCastException || ex is ArgumentException || ex is FormatException || ex is OverflowException)
            {
                result = "invalid";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
            {
                ServerLogger.Current.Error($"[Admin] {ex.Message}");
                result = "failed";
            }

            var state = State();
            state["result"] = result;
            return state.ToString(Formatting.None);
        }

        private string Run(ulong adminId, string command, string key, string value)
        {
            if (command != "refresh")
                ServerLogger.Current.Info($"[Admin] Player {adminId}: {command} {key} {(key == "JoinPassword" ? "***" : value)}".TrimEnd());

            switch (command)
            {
                case "refresh":
                    return "ok";
                case "set":
                    return Set(key, value) ? "ok" : "invalid";
                case "kick":
                    return ulong.TryParse(value, out ulong kicked) && _server.Kick(kicked) ? "ok" : "invalid";
                case "allow":
                    return List(config => config.Whitelist, "Whitelist", value, true);
                case "disallow":
                    return List(config => config.Whitelist, "Whitelist", value, false);
                case "ban":
                    string banned = List(config => config.Banlist, "Banlist", value, true);
                    _server.DisconnectBanned();
                    return banned;
                case "unban":
                    return List(config => config.Banlist, "Banlist", value, false);
                case "host":
                    return ulong.TryParse(value, out ulong heir) && _server.RequestHandover(heir) ? "ok" : "invalid";
                case "save":
                    return _server.RequestSave() ? "ok" : "nohost";
                case "moddelete":
                    return Library?.Remove(value) == true ? "ok" : "invalid";
                case "modenable":
                    return bool.TryParse(value, out bool enabled) && Library?.SetEnabled(key, enabled) == true ? "ok" : "invalid";
                case "clearmods":
                    ClearMods();
                    return "ok";
                case "restore":
                    return Restore(value) ? "ok" : "invalid";
                case "load":
                    return Load(value);
                case "delete":
                    return _store.DeleteStored(value) ? "ok" : "invalid";
                case "keep":
                    return Keep();
                case "stop":
                    Stop();
                    return "ok";
                default:
                    return "invalid";
            }
        }

        private string List(Func<DedicatedConfig, Dictionary<string, string>> pick, string key, string value, bool add)
        {
            var list = pick(ServerConfiguration.Instance.Config);
            // A Discord id has 17 to 20 digits
            if (value.Length < 17 || !ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) || id.ToString() != value)
                return "invalid";
            if (add && !list.ContainsKey(value) && list.Count >= DedicatedConfig.MaxListed)
                return "invalid";

            if (add)
                list[value] = _server.GetPlayers().Values.FirstOrDefault(p => _server.DiscordIdOf(p) == id) is { } player ? _server.DiscordNameOf(player) : string.Empty;
            else
                list.Remove(value);
            ServerConfiguration.Instance.SaveValues(key);
            return "ok";
        }

        private static JArray Listed(Dictionary<string, string> list) => new(list.Select(p => new JObject { ["id"] = p.Key, ["name"] = p.Value }));

        private string Keep()
        {
            var colony = Colony();
            if (colony == null)
                return "invalid";
            return _store.KeepInLibrary(colony) != null ? "ok" : "full";
        }

        private bool Set(string key, string value)
        {
            var config = ServerConfiguration.Instance.Config;
            switch (key)
            {
                case "ServerName":
                    if (string.IsNullOrWhiteSpace(value) || value.Length > 64)
                        return false;
                    config.ServerName = value;
                    break;
                case "MaxLobbySize":
                    if (!InRange(value, 1, DedicatedConfig.MaxPlayers, out int players))
                        return false;
                    config.MaxLobbySize = players;
                    break;
                case "TimeoutSeconds":
                    if (!InRange(value, 5, 120, out int timeout))
                        return false;
                    config.TimeoutSeconds = timeout;
                    break;
                case "SaveBackupCount":
                    if (!InRange(value, 0, 100, out int backups))
                        return false;
                    config.SaveBackupCount = backups;
                    break;
                case "WhitelistEnabled":
                    config.WhitelistEnabled = bool.Parse(value);
                    break;
                case "JoinPassword":
                    string[] parts = value.Length == 0 ? new[] { "", "" } : value.Split(':');
                    var probe = new Security.AdminAccess();
                    if (parts.Length == 2)
                        probe.Configure(parts[0], parts[1]);
                    if (parts.Length != 2 || probe.Enabled != (value.Length > 0))
                        return false;
                    (config.JoinSalt, config.JoinKey) = (parts[0], parts[1]);
                    ServerConfiguration.Instance.SaveValues("JoinSalt", "JoinKey");
                    JoinChanged();
                    return true;
                case "BackupIntervalMinutes":
                    if (!InRange(value, 0, 10080, out int minutes))
                        return false;
                    config.BackupIntervalMinutes = minutes;
                    break;
                case "BackupKeepDays":
                    if (!InRange(value, 1, 365, out int days))
                        return false;
                    config.BackupKeepDays = days;
                    break;
                case "RestartTimes":
                    if (!Schedule.TryParse(value, out var times))
                        return false;
                    config.RestartTimes = times;
                    break;
                case "HardSyncInterval":
                    if (!InRange(value, 0, 1000, out int cycles))
                        return false;
                    config.HardSyncInterval = cycles;
                    break;
                case "PauseOnDisconnect":
                    config.PauseOnDisconnect = bool.Parse(value);
                    break;
                case "GameTickRate":
                    if (!int.TryParse(value, out int rate) || !DedicatedConfig.GameTickRates.Contains(rate))
                        return false;
                    config.GameTickRate = rate;
                    break;
                case "PreferFastestHost":
                    config.PreferFastestHost = bool.Parse(value);
                    break;
                case "DiscoveryEnabled":
                    config.DiscoveryEnabled = bool.Parse(value);
                    break;
                case "ModCheck":
                    if (!Enum.TryParse(value, out ModCheckMode mode) || !Enum.IsDefined(mode))
                        return false;
                    config.ModCheck = mode;
                    break;
                // value: rule:staticId, rule = required (refuses even in Warn), optional (follows ModCheck) or ignored (never checked)
                case "ModRule":
                    string[] rule = value.Split(':', 2);
                    var mod = rule.Length == 2 ? Mods()?.FirstOrDefault(m => m.StaticId == rule[1]) : null;
                    if (mod == null || (rule[0] != "required" && rule[0] != "optional" && rule[0] != "ignored"))
                        return false;
                    bool Other(string id) => id != mod.StaticId && id != mod.SteamId.ToString();
                    config.IgnoredMods = config.IgnoredMods.Where(Other).Concat(rule[0] == "ignored" ? new[] { mod.StaticId } : Array.Empty<string>()).ToArray();
                    config.RequiredMods = config.RequiredMods.Where(Other).Concat(rule[0] == "required" ? new[] { mod.StaticId } : Array.Empty<string>()).ToArray();
                    break;
                default:
                    return false;
            }

            config.Sanitize();
            if (key == "ModRule")
                ServerConfiguration.Instance.SaveValues("IgnoredMods", "RequiredMods");
            else
                ServerConfiguration.Instance.SaveValues(key);
            ConfigChanged();
            return true;
        }

        private static bool InRange(string text, int min, int max, out int value) => int.TryParse(text, out value) && value >= min && value <= max;

        private JObject State()
        {
            var config = ServerConfiguration.Instance.Config;
            var colony = Colony();
            var header = colony == null ? null : SaveHeader.TryRead(colony.Data);
            var mods = Mods();

            return new JObject
            {
                ["settings"] = new JObject
                {
                    ["ServerName"] = config.ServerName,
                    ["MaxLobbySize"] = config.MaxLobbySize,
                    ["TimeoutSeconds"] = config.TimeoutSeconds,
                    ["SaveBackupCount"] = config.SaveBackupCount,
                    ["WhitelistEnabled"] = config.WhitelistEnabled,
                    ["JoinPassword"] = _server.Join.Enabled,
                    ["BackupIntervalMinutes"] = config.BackupIntervalMinutes,
                    ["BackupKeepDays"] = config.BackupKeepDays,
                    ["RestartTimes"] = string.Join(", ", config.RestartTimes),
                    ["HardSyncInterval"] = config.HardSyncInterval,
                    ["PauseOnDisconnect"] = config.PauseOnDisconnect,
                    ["GameTickRate"] = config.GameTickRate,
                    ["PreferFastestHost"] = config.PreferFastestHost,
                    ["DiscoveryEnabled"] = config.DiscoveryEnabled,
                    ["ModCheck"] = config.ModCheck.ToString(),
                },
                ["colony"] = colony == null ? string.Empty : Path.GetFileNameWithoutExtension(colony.Name),
                ["cycle"] = header?.DisplayCycle ?? 0,
                ["duplicants"] = header?.Duplicants ?? 0,
                ["players"] = new JArray(_server.GetPlayers().Values.OrderBy(p => p.ClientID).Select(p => new JObject
                {
                    ["id"] = p.ClientID.ToString(),
                    ["name"] = p.Name,
                    ["host"] = p.IsMaster,
                    ["ping"] = p.PingMs,
                    ["score"] = p.Score,
                    ["upload"] = (long)p.Upload,
                    ["discord"] = _server.DiscordIdOf(p).ToString(),
                    ["discordName"] = _server.DiscordNameOf(p),
                })),
                ["whitelist"] = Listed(config.Whitelist),
                ["banlist"] = Listed(config.Banlist),
                ["modsKnown"] = mods != null,
                ["mods"] = new JArray((mods ?? Array.Empty<RelayMod>()).Select(m => new JObject
                {
                    ["id"] = m.StaticId,
                    ["title"] = m.Title,
                    ["version"] = m.Version,
                    ["steam"] = m.SteamId.ToString(),
                    ["rule"] = RelayMods.IsListed(m, config.IgnoredMods) ? "ignored" : RelayMods.IsListed(m, config.RequiredMods) ? "required" : "optional",
                    ["saved"] = SavedMods()?.Any(m.Matches) == true,
                })),
                ["serverMods"] = new JArray((Library?.Entries ?? Array.Empty<ModLibrary.Entry>()).Select(e => new JObject
                {
                    ["id"] = e.Mod.StaticId,
                    ["title"] = e.Mod.Title,
                    ["version"] = e.Mod.Version,
                    ["steam"] = e.Mod.SteamId.ToString(),
                    ["size"] = e.Size,
                    ["hash"] = e.Hash,
                    ["enabled"] = e.Enabled,
                    ["outdated"] = Library.IsOutdated(e),
                })),
                ["library"] = new JArray(_store.ListLibrary().Take(SaveStore.MaxLibrarySaves).Select(s => new JObject
                {
                    ["name"] = s.name,
                    ["time"] = s.timeUtc.ToString("yyyy-MM-dd HH:mm:ss"),
                    ["cycle"] = s.cycle,
                    ["size"] = s.size,
                })),
                ["backups"] = new JArray(_store.ListBackups().Take(50).Select(b => new JObject
                {
                    ["name"] = b.name,
                    ["time"] = b.timeUtc.ToString("yyyy-MM-dd HH:mm:ss"),
                    ["cycle"] = b.cycle,
                })),
            };
        }
    }
}
