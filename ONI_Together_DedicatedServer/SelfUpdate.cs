using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using ONI_Together_DedicatedServer.Logging;

namespace ONI_Together_DedicatedServer
{
    internal static class SelfUpdate
    {
        private const string LatestUrl = "https://api.github.com/repos/Lyraedan/Oxygen_Not_Included_Together/releases/latest";
        internal const string SumsName = "ONI_Together_DedicatedServer-SHA256SUMS.txt";
        private const string ExeName = "ONI_Together_DedicatedServer";

        public static string CurrentTag { get; } =
            typeof(SelfUpdate).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "dev";

        private static readonly HttpClient Http = CreateClient();

        internal static Version? ParseTag(string? tag) =>
            Version.TryParse(tag?.Trim().TrimStart('v', 'V').Replace('_', '.'), out var version) ? version : null;

        internal static string AssetName(string rid) => $"{ExeName}-{rid}.zip";

        internal static string? FindHash(string sums, string file) =>
            sums.Split('\n')
                .Select(line => line.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries))
                .Where(parts => parts.Length == 2 && parts[1].Trim().TrimStart('*') == file)
                .Select(parts => parts[0].ToLowerInvariant())
                .FirstOrDefault();

        public static async Task<bool> Run()
        {
            string? exe = Environment.ProcessPath;
            if (exe == null || Path.GetFileNameWithoutExtension(exe) != ExeName)
                return false;
            if (Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER") == "true")
            {
                ServerLogger.Current.Info("[Update] Running in a container, update the image instead.");
                return false;
            }
            TryDelete(exe + ".old");

            var current = ParseTag(CurrentTag);
            if (current == null)
            {
                ServerLogger.Current.Info($"[Update] {CurrentTag} build, no automatic updates.");
                return false;
            }

            string download = exe + ".download";
            string fresh = exe + ".new";
            try
            {
                var release = JObject.Parse(await Http.GetStringAsync(LatestUrl));
                string? tag = (string?)release["tag_name"];
                var latest = ParseTag(tag);
                if (latest == null || latest <= current)
                {
                    ServerLogger.Current.Info($"[Update] {CurrentTag} is the latest version.");
                    return false;
                }

                string asset = AssetName(RuntimeInformation.RuntimeIdentifier);
                string? Url(string name) => (string?)(release["assets"] as JArray)?.FirstOrDefault(a => (string?)a["name"] == name)?["browser_download_url"];
                string? zipUrl = Url(asset), sumsUrl = Url(SumsName);
                if (zipUrl == null || sumsUrl == null)
                {
                    ServerLogger.Current.Warn($"[Update] {tag} is out, but has no {asset}. Update by hand.");
                    return false;
                }

                string? expected = FindHash(await Http.GetStringAsync(sumsUrl), asset);
                ServerLogger.Current.Info($"[Update] Downloading {tag}...");
                await using (var file = File.Create(download))
                await using (var body = await Http.GetStreamAsync(zipUrl))
                    await body.CopyToAsync(file);

                string actual;
                await using (var file = File.OpenRead(download))
                    actual = Convert.ToHexString(await SHA256.HashDataAsync(file)).ToLowerInvariant();
                if (expected == null || actual != expected)
                {
                    ServerLogger.Current.Warn($"[Update] The download of {tag} does not match its checksum, kept {CurrentTag}.");
                    return false;
                }

                using (var zip = ZipFile.OpenRead(download))
                {
                    var entry = zip.Entries.FirstOrDefault(e => Path.GetFileNameWithoutExtension(e.Name) == ExeName && Path.GetExtension(e.Name) == Path.GetExtension(exe));
                    if (entry == null)
                    {
                        ServerLogger.Current.Warn($"[Update] {asset} has no server in it, kept {CurrentTag}.");
                        return false;
                    }
                    entry.ExtractToFile(fresh, true);
                }
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(fresh, File.GetUnixFileMode(exe));

                File.Move(exe, exe + ".old", true);
                try
                {
                    File.Move(fresh, exe);
                }
                catch
                {
                    File.Move(exe + ".old", exe, true);
                    throw;
                }
                ServerLogger.Current.Info($"[Update] Updated from {CurrentTag} to {tag}.");
                return true;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                ServerLogger.Current.Warn($"[Update] Cannot write next to {exe}, update by hand: {ex.Message}");
                return false;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException or Newtonsoft.Json.JsonException)
            {
                ServerLogger.Current.Info($"[Update] Could not check for updates: {ex.Message}");
                return false;
            }
            finally
            {
                TryDelete(download);
                TryDelete(fresh);
            }
        }

        private static HttpClient CreateClient()
        {
            var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"{ExeName}/{CurrentTag}");
            return http;
        }

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
            }
        }
    }
}
