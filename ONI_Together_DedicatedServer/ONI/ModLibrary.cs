using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Shared.Networking.Dedicated;

namespace ONI_Together_DedicatedServer.ONI
{
    // Mods the server owner uploaded. Players who lack one download it from here, never from the host.
    public sealed class ModLibrary
    {
        public const int MaxModBytes = 64 * 1024 * 1024;
        public const long MaxUnpackedBytes = 256L * 1024 * 1024;
        public const int MaxEntries = 10000;
        public const int MaxMods = 100;

        public sealed class Entry
        {
            public RelayMod Mod = new();
            public bool Enabled = true;
            public long Size;
            public string Hash = string.Empty;

            // When the uploaded Workshop copy was last updated in the Workshop, 0 for other mods
            public long WorkshopUpdated;
        }

        // The newest Workshop update times Steam reported, kept only in memory
        private readonly ConcurrentDictionary<ulong, long> _latest = new();

        public void SetLatest(ulong steamId, long updated) => _latest[steamId] = updated;

        public bool IsOutdated(Entry entry) =>
            entry.Mod.SteamId != 0 && entry.WorkshopUpdated > 0 && _latest.TryGetValue(entry.Mod.SteamId, out long latest) && latest > entry.WorkshopUpdated;

        private readonly string _root;
        private List<Entry> _entries;

        public ModLibrary(string root)
        {
            _root = Path.GetFullPath(root);
            Directory.CreateDirectory(_root);
            try { _entries = JsonConvert.DeserializeObject<List<Entry>>(File.ReadAllText(IndexPath)) ?? new(); }
            catch (Exception ex) when (ex is IOException or JsonException) { _entries = new(); }
            _entries.RemoveAll(e => !IsSafeId(e.Mod.StaticId) || !File.Exists(ZipPath(e.Mod.StaticId)));
        }

        private string IndexPath => Path.Combine(_root, "mods.json");

        private string ZipPath(string id) => Path.Combine(_root, id + ".zip");

        public IReadOnlyList<Entry> Entries => _entries;

        // The colony's mods plus the turned on uploaded ones, null while neither is known
        public List<RelayMod>? With(IReadOnlyList<RelayMod>? colony)
        {
            var enabled = _entries.Where(e => e.Enabled).Select(e => e.Mod).ToList();
            if (enabled.Count == 0)
                return colony?.ToList();
            if (colony == null)
                return enabled;
            return colony.Concat(enabled.Where(m => !colony.Any(m.Matches))).ToList();
        }

        public bool Offers(string id) => _entries.Any(e => e.Enabled && e.Mod.StaticId == id);

        public static bool IsSafeId(string? id) =>
            !string.IsNullOrEmpty(id) && id.Length <= 128 && id != "." && id != ".." && id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && id.IndexOfAny(new[] { '/', '\\', ':' }) < 0;

        // A zip with every file below "<id>/", nothing outside of it
        public static bool IsValidZip(string id, byte[] zip)
        {
            if (zip.Length == 0 || zip.Length > MaxModBytes)
                return false;
            try
            {
                using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
                if (archive.Entries.Count == 0 || archive.Entries.Count > MaxEntries || archive.Entries.Sum(e => e.Length) > MaxUnpackedBytes)
                    return false;
                string root = Path.GetFullPath(Path.Combine("/check", id)) + Path.DirectorySeparatorChar;
                return archive.Entries.All(e =>
                {
                    string name = e.FullName.Replace('\\', '/');
                    return name.StartsWith(id + "/", StringComparison.Ordinal)
                        && Path.GetFullPath(Path.Combine("/check", name)).StartsWith(root, StringComparison.Ordinal);
                });
            }
            catch (InvalidDataException)
            {
                return false;
            }
        }

        public string Add(RelayMod mod, byte[] zip, long workshopUpdated = 0)
        {
            if (!IsSafeId(mod.StaticId) || !IsValidZip(mod.StaticId, zip))
                return "invalid";
            if (_entries.Count >= MaxMods && _entries.All(e => e.Mod.StaticId != mod.StaticId))
                return "full";

            string path = ZipPath(mod.StaticId);
            string tmp = path + ".tmp";
            File.WriteAllBytes(tmp, zip);
            File.Move(tmp, path, true);
            _entries.RemoveAll(e => e.Mod.StaticId == mod.StaticId);
            _entries.Add(new Entry { Mod = mod, Size = zip.Length, Hash = Convert.ToHexString(SHA256.HashData(zip)), WorkshopUpdated = mod.SteamId == 0 ? 0 : workshopUpdated });
            Save();
            return "uploaded";
        }

        public bool Remove(string id)
        {
            if (_entries.RemoveAll(e => e.Mod.StaticId == id) == 0)
                return false;
            File.Delete(ZipPath(id));
            Save();
            return true;
        }

        public bool SetEnabled(string id, bool enabled)
        {
            var entry = _entries.FirstOrDefault(e => e.Mod.StaticId == id);
            if (entry == null)
                return false;
            entry.Enabled = enabled;
            Save();
            return true;
        }

        // One zip with all asked mods that are offered, null if none is
        public byte[]? Pack(IEnumerable<string> ids)
        {
            var wanted = ids.Distinct().Where(Offers).ToList();
            if (wanted.Count == 0)
                return null;
            using var memory = new MemoryStream();
            using (var combined = new ZipArchive(memory, ZipArchiveMode.Create, true))
            {
                foreach (string id in wanted)
                {
                    using var source = ZipFile.OpenRead(ZipPath(id));
                    foreach (var entry in source.Entries)
                    {
                        var copy = combined.CreateEntry(entry.FullName, CompressionLevel.Fastest);
                        using var from = entry.Open();
                        using var to = copy.Open();
                        from.CopyTo(to);
                    }
                }
            }
            return memory.Length > MaxModBytes ? null : memory.ToArray();
        }

        private void Save()
        {
            string tmp = IndexPath + ".tmp";
            File.WriteAllText(tmp, JsonConvert.SerializeObject(_entries, Formatting.Indented));
            File.Move(tmp, IndexPath, true);
        }
    }
}
