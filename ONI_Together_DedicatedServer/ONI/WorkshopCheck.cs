using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using ONI_Together_DedicatedServer.Logging;

namespace ONI_Together_DedicatedServer.ONI
{
    // Asks Steam's public Workshop API, which needs neither Steam nor a key, whether uploaded Workshop mods have a newer version
    internal static class WorkshopCheck
    {
        private const string Url = "https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/";
        private static readonly TimeSpan Interval = TimeSpan.FromHours(6);
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

        public static async Task Run(ModLibrary library)
        {
            while (true)
            {
                try
                {
                    // The list may change on the server's thread meanwhile, the next round asks again
                    var ids = library.Entries.ToList().Where(e => e.Mod.SteamId != 0 && e.WorkshopUpdated > 0).Select(e => e.Mod.SteamId).Distinct().ToList();
                    if (ids.Count > 0)
                    {
                        foreach (var (id, updated) in await Ask(ids))
                            library.SetLatest(id, updated);
                        foreach (var entry in library.Entries.ToList().Where(library.IsOutdated))
                            ServerLogger.Current.Warn($"[Mods] {entry.Mod.Title} has a newer version in the Workshop. Upload it again.");
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or Newtonsoft.Json.JsonException)
                {
                    ServerLogger.Current.Info($"[Mods] Could not ask the Workshop for updates: {ex.Message}");
                }
                await Task.Delay(Interval);
            }
        }

        internal static async Task<List<(ulong id, long updated)>> Ask(IReadOnlyList<ulong> ids)
        {
            var form = new List<KeyValuePair<string, string>> { new("itemcount", ids.Count.ToString()) };
            for (int i = 0; i < ids.Count; i++)
                form.Add(new($"publishedfileids[{i}]", ids[i].ToString()));
            using var response = await Http.PostAsync(Url, new FormUrlEncodedContent(form));
            response.EnsureSuccessStatusCode();
            return Parse(await response.Content.ReadAsStringAsync());
        }

        internal static List<(ulong id, long updated)> Parse(string json) =>
            (JObject.Parse(json)["response"]?["publishedfiledetails"] as JArray ?? new JArray())
                .Where(d => (int?)d["result"] == 1 && ulong.TryParse((string?)d["publishedfileid"], out _) && (long?)d["time_updated"] > 0)
                .Select(d => (ulong.Parse((string)d["publishedfileid"]!), (long)d["time_updated"]!))
                .ToList();
    }
}
