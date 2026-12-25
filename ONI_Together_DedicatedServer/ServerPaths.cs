using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ONI_Together_DedicatedServer
{
    public static class ServerPaths
    {
        public const string AppName = "ONI_Together_DedicatedServer";
        private const string GameFolder = "OxygenNotIncluded";

        public static string DefaultDataDirectory() => ChooseDataDirectory(
            Environment.GetEnvironmentVariable,
            AppContext.BaseDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify),
            Directory.Exists,
            File.Exists);

        internal static string ChooseDataDirectory(
            Func<string, string?> env, string appDirectory, string? appData,
            Func<string, bool> directoryExists, Func<string, bool> fileExists)
        {
            foreach (string name in new[] { "ONI_SERVER_CONFIG_DIR", "ONI_DATA_DIR" })
            {
                string? configured = env(name);
                if (!string.IsNullOrWhiteSpace(configured))
                    return Path.GetFullPath(configured);
            }

            string? systemd = env("STATE_DIRECTORY")?.Split(':')[0];
            if (!OperatingSystem.IsWindows() && !string.IsNullOrWhiteSpace(systemd))
                return systemd;

            string portable = Path.Combine(appDirectory, "data");
            if (directoryExists(Path.Combine(portable, "saves")) || fileExists(Path.Combine(portable, "multiplayer_settings.json")))
                return portable;

            if (!string.IsNullOrWhiteSpace(appData) && Path.IsPathRooted(appData))
                return Path.Combine(appData, AppName);

            return Path.Combine(appDirectory, "dedicated_server_config");
        }

        public static IEnumerable<string> GameSaveDirectories()
        {
            string home = Home();
            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify);

            var roots = new List<string>();
            if (documents.Length > 0)
                roots.Add(Path.Combine(documents, "Klei", GameFolder));
            if (home.Length > 0)
            {
                roots.Add(Path.Combine(home, ".config", "unity3d", "Klei", "Oxygen Not Included"));
                roots.Add(Path.Combine(home, "Library", "Application Support", "unity.Klei.Oxygen Not Included"));
            }

            return SaveDirectoriesUnder(roots);
        }

        internal static IEnumerable<string> SaveDirectoriesUnder(IEnumerable<string> kleiRoots)
        {
            foreach (string root in kleiRoots)
            {
                string local = Path.Combine(root, "save_files");
                if (Directory.Exists(local))
                    yield return local;

                string cloud = Path.Combine(root, "cloud_save_files");
                foreach (string account in SubDirectories(cloud))
                    yield return account;
            }
        }

        internal static string? FindSave(string name, IEnumerable<string> saveDirectories)
        {
            string colony = name.EndsWith(".sav", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
            if (!Security.PathSandbox.IsSafeFileName(colony))
                return null;

            return saveDirectories
                .SelectMany(dir => new[] { Path.Combine(dir, colony, colony + ".sav"), Path.Combine(dir, colony + ".sav") })
                .Where(File.Exists)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
        }

        public static string? FindNewestSave(string directory)
        {
            try
            {
                return Directory.EnumerateFiles(directory)
                    .Where(f => f.EndsWith(".sav", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }

        public static IEnumerable<string> GameInstallDirectories()
        {
            var steamRoots = SteamRoots().Where(r => r.Length > 0).ToList();
            foreach (string library in steamRoots.Concat(steamRoots.SelectMany(SteamLibraries)))
                yield return Path.Combine(library, "steamapps", "common", GameFolder);
        }

        internal static IEnumerable<string> SteamLibraries(string steamRoot)
        {
            string file = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
            string text;
            try
            {
                if (!File.Exists(file))
                    return Array.Empty<string>();
                text = File.ReadAllText(file);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return Array.Empty<string>();
            }

            return Regex.Matches(text, "\"path\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"")
                .Select(m => m.Groups[1].Value.Replace("\\\\", "\\"))
                .Where(p => p.Length > 0)
                .ToArray();
        }

        private static IEnumerable<string> SteamRoots()
        {
            if (OperatingSystem.IsWindows())
            {
                yield return RegistrySteamPath();
                yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
                yield break;
            }

            string home = Home();
            if (home.Length == 0)
                yield break;

            yield return Path.Combine(home, ".local", "share", "Steam");
            yield return Path.Combine(home, ".steam", "steam");
            yield return Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam");
            yield return Path.Combine(home, "snap", "steam", "common", ".local", "share", "Steam");
            yield return Path.Combine(home, "Library", "Application Support", "Steam");
        }

        private static string RegistrySteamPath()
        {
            if (!OperatingSystem.IsWindows())
                return string.Empty;

            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
                return key?.GetValue("SteamPath") is string path ? Path.GetFullPath(path) : string.Empty;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is IOException || ex is UnauthorizedAccessException)
            {
                return string.Empty;
            }
        }

        private static string Home() =>
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify);

        private static IEnumerable<string> SubDirectories(string directory)
        {
            try
            {
                return Directory.Exists(directory) ? Directory.GetDirectories(directory) : Array.Empty<string>();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return Array.Empty<string>();
            }
        }
    }
}
