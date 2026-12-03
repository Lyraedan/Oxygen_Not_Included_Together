using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using ONI_Together_DedicatedServer.Security;
using Shared.Networking.Dedicated;

namespace ONI_Together_DedicatedServer.ONI
{
    /// <summary>
    /// Server-owned save storage with atomic writes, backups and retention.
    /// Saves are confined to <see cref="SavesDirectory"/>.
    /// </summary>
    public sealed class SaveStore
    {
        public string SavesDirectory { get; }
        public int BackupCount { get; set; }
        public long MaxSaveBytes { get; }

        public SaveStore(string savesDirectory, int backupCount = 5, long maxSaveBytes = 256L * 1024 * 1024)
        {
            if (string.IsNullOrWhiteSpace(savesDirectory))
                throw new ArgumentException("Saves directory cannot be empty.", nameof(savesDirectory));
            SavesDirectory = Path.GetFullPath(savesDirectory);
            BackupCount = Math.Max(0, backupCount);
            MaxSaveBytes = Math.Max(1024, maxSaveBytes);
            Directory.CreateDirectory(SavesDirectory);
            MoveOldLayout();
        }

        // Older servers kept timed backups and backups before mod changes in folders of their own,
        // and the colony's name and mods in two files. Now all backups are in backups/, and <name>.json holds both.
        private void MoveOldLayout()
        {
            foreach (var (folder, prefix) in new[] { ("scheduled", TimedPrefix), ("before-mod-change", ModsPrefix) })
            {
                string old = Path.Combine(SavesDirectory, folder);
                if (!Directory.Exists(old))
                    continue;
                Directory.CreateDirectory(BackupsDirectory);
                foreach (string file in Directory.GetFiles(old, "*.sav"))
                {
                    string target = Path.Combine(BackupsDirectory, prefix + Path.GetFileName(file));
                    if (!File.Exists(target))
                        File.Move(file, target);
                }
                if (!Directory.EnumerateFileSystemEntries(old).Any())
                    Directory.Delete(old);
            }

            foreach (string name in Directory.GetFiles(SavesDirectory, "*.colony").Concat(Directory.GetFiles(SavesDirectory, "*.mods.json")))
            {
                string stem = name.EndsWith(".mods.json", StringComparison.Ordinal) ? Path.GetFileName(name)[..^".mods.json".Length] : Path.GetFileNameWithoutExtension(name);
                if (!PathSandbox.IsSafeFileName(stem) || !File.Exists(name))
                    continue;
                string colony = Path.Combine(SavesDirectory, stem + ".colony"), mods = Path.Combine(SavesDirectory, stem + ".mods.json");
                if (!File.Exists(InfoPath(stem)))
                {
                    var info = new ColonyInfo { Name = File.Exists(colony) ? File.ReadAllText(colony, Encoding.UTF8) : null };
                    try { info.Mods = File.Exists(mods) ? JsonConvert.DeserializeObject<List<RelayMod>>(File.ReadAllText(mods, Encoding.UTF8)) : null; }
                    catch (JsonException) { }
                    WriteInfo(stem, info);
                }
                TryDelete(colony);
                TryDelete(mods);
            }
        }

        private const string TimedPrefix = "timed-";
        private const string ModsPrefix = "before-mods-";

        // The colony's real name and its mods, next to its save
        private sealed class ColonyInfo
        {
            public string? Name;
            public List<RelayMod>? Mods;
        }

        private string InfoPath(string baseName) => Path.Combine(SavesDirectory, (PathSandbox.IsSafeFileName(baseName) ? baseName : "current") + ".json");

        private ColonyInfo? TryReadInfo(string baseName)
        {
            string path = InfoPath(baseName);
            if (!File.Exists(path))
                return null;
            try { return JsonConvert.DeserializeObject<ColonyInfo>(File.ReadAllText(path, Encoding.UTF8)); }
            catch (JsonException) { return null; }
        }

        private void WriteInfo(string baseName, ColonyInfo info) =>
            AtomicWrite(InfoPath(baseName), Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(info, Formatting.Indented)));

        public string CurrentSavePath => Path.Combine(SavesDirectory, "current.sav");

        public bool LastSaveUnchanged { get; private set; }
        public string BackupsDirectory => Path.Combine(SavesDirectory, "backups");

        /// <summary>Atomically write <paramref name="data"/> to <paramref name="path"/> (must be inside SavesDirectory).</summary>
        public void AtomicWrite(string path, byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (data.LongLength > MaxSaveBytes)
                throw new InvalidOperationException($"Save exceeds maximum size of {MaxSaveBytes} bytes.");

            string? safe = PathSandbox.ResolveInsideRoot(SavesDirectory, path)
                           ?? throw new InvalidOperationException($"Refusing to write outside saves directory: {path}");
            string dir = Path.GetDirectoryName(safe) ?? SavesDirectory;
            Directory.CreateDirectory(dir);

            string tmp = safe + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllBytes(tmp, data);
            // Atomic replace where supported; fall back to move.
            if (File.Exists(safe))
            {
                string backup = safe + ".bak";
                try
                {
                    File.Replace(tmp, safe, backup, ignoreMetadataErrors: true);
                    TryDelete(backup);
                }
                catch (PlatformNotSupportedException)
                {
                    File.Copy(safe, backup, overwrite: true);
                    File.Delete(safe);
                    File.Move(tmp, safe);
                    TryDelete(backup);
                }
                catch (IOException)
                {
                    File.Delete(safe);
                    File.Move(tmp, safe);
                }
            }
            else
            {
                File.Move(tmp, safe);
            }
        }

        /// <summary>Persist server-owned save to current.sav, rotating backups.</summary>
        public string SaveCurrent(byte[] data, string baseName = "current")
        {
            string fileName = PathSandbox.IsSafeFileName(baseName) ? baseName : "current";
            string target = Path.Combine(SavesDirectory, fileName + ".sav");
            string safeTarget = PathSandbox.ResolveInsideRoot(SavesDirectory, target)
                                ?? throw new InvalidOperationException("Unsafe save target.");

            LastSaveUnchanged = data != null && File.Exists(safeTarget) && File.ReadAllBytes(safeTarget).AsSpan().SequenceEqual(data);
            if (LastSaveUnchanged)
                return safeTarget;

            RotateBackups(safeTarget);
            AtomicWrite(safeTarget, data!);
            return safeTarget;
        }

        public void WriteColonyName(string baseName, string colonyName)
        {
            var info = TryReadInfo(baseName) ?? new ColonyInfo();
            info.Name = colonyName;
            WriteInfo(baseName, info);
        }

        public void WriteMods(string baseName, IReadOnlyList<RelayMod> mods)
        {
            var info = TryReadInfo(baseName) ?? new ColonyInfo();
            info.Mods = mods.ToList();
            WriteInfo(baseName, info);
        }

        public List<RelayMod>? TryReadMods(string baseName) => TryReadInfo(baseName)?.Mods?.Where(m => m != null).ToList();

        public void DeleteMods(string baseName)
        {
            if (TryReadInfo(baseName) is not { Mods: not null } info)
                return;
            info.Mods = null;
            WriteInfo(baseName, info);
        }

        public void KeepBeforeModChange(string baseName)
        {
            byte[]? current = TryReadSave(PathSandbox.IsSafeFileName(baseName) ? baseName : "current");
            if (current == null)
                return;

            AtomicWrite(Path.Combine(BackupsDirectory, ModsPrefix + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + ".sav"), current);
            foreach (string old in Directory.GetFiles(BackupsDirectory, ModsPrefix + "*.sav").OrderByDescending(f => f, StringComparer.Ordinal).Skip(Math.Max(1, BackupCount)))
                TryDelete(old);
        }

        public const int MaxScheduledBackups = 1000;

        // The newest file tells when the last backup was, so a restart does not start the interval again
        public bool KeepScheduled(byte[] data, DateTime nowUtc, TimeSpan interval, TimeSpan keep)
        {
            var files = Directory.Exists(BackupsDirectory)
                ? Directory.GetFiles(BackupsDirectory, TimedPrefix + "*.sav").OrderByDescending(f => f, StringComparer.Ordinal).ToList()
                : new List<string>();
            foreach (string old in files.Skip(1).Where(f => nowUtc - File.GetLastWriteTimeUtc(f) > keep).Concat(files.Skip(MaxScheduledBackups - 1)).Distinct().ToList())
                TryDelete(old);

            if (files.Count > 0 && (nowUtc - File.GetLastWriteTimeUtc(files[0]) < interval || File.ReadAllBytes(files[0]).AsSpan().SequenceEqual(data)))
                return false;
            string path = Path.Combine(BackupsDirectory, TimedPrefix + nowUtc.ToString("yyyyMMdd-HHmmss-fff") + ".sav");
            AtomicWrite(path, data);
            File.SetLastWriteTimeUtc(path, nowUtc);
            return true;
        }

        public IEnumerable<(string name, DateTime timeUtc, int cycle)> ListBackups()
        {
            return new[] { BackupsDirectory }
                .Where(Directory.Exists)
                .SelectMany(dir => Directory.EnumerateFiles(dir, "*.sav"))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .Select(file => (Path.GetRelativePath(SavesDirectory, file).Replace('\\', '/'), File.GetLastWriteTimeUtc(file), ReadCycle(file)));
        }

        private readonly Dictionary<string, (DateTime time, int cycle)> _cycles = new();

        private int ReadCycle(string file)
        {
            var time = File.GetLastWriteTimeUtc(file);
            if (!_cycles.TryGetValue(file, out var known) || known.time != time)
                _cycles[file] = known = (time, ReadCycleFromFile(file));
            return known.cycle;
        }

        private static int ReadCycleFromFile(string file)
        {
            try
            {
                using var stream = File.OpenRead(file);
                var head = new byte[Math.Min(stream.Length, 64 * 1024)];
                stream.ReadExactly(head);
                return SaveHeader.TryRead(head)?.DisplayCycle ?? 0;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return 0;
            }
        }

        public byte[]? ReadBackup(string name)
        {
            if (!ListBackups().Any(b => b.name == name))
                return null;
            string path = Path.Combine(SavesDirectory, name);
            return new FileInfo(path).Length > MaxSaveBytes ? null : File.ReadAllBytes(path);
        }

        public const int MaxLibrarySaves = 100;

        public string LibraryDirectory => Path.Combine(SavesDirectory, "library");

        public IEnumerable<(string name, DateTime timeUtc, int cycle, long size)> ListLibrary()
        {
            if (!Directory.Exists(LibraryDirectory))
                return Array.Empty<(string, DateTime, int, long)>();
            return Directory.EnumerateFiles(LibraryDirectory, "*.sav")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .Select(file => ("library/" + Path.GetFileName(file), File.GetLastWriteTimeUtc(file), ReadCycle(file), new FileInfo(file).Length));
        }

        public string? AddToLibrary(string name, byte[] data)
        {
            string clean = RelayProtocol.SanitizeColonyName(name);
            if (!PathSandbox.IsSafeFileName(clean) || ListLibrary().Count() >= MaxLibrarySaves)
                return null;

            string path = Path.Combine(LibraryDirectory, clean + ".sav");
            for (int i = 2; File.Exists(path); i++)
                path = Path.Combine(LibraryDirectory, $"{clean} ({i}).sav");
            AtomicWrite(path, data);
            return "library/" + Path.GetFileName(path);
        }

        public string? KeepInLibrary(SaveFile colony)
        {
            foreach (var (stored, _, _, size) in ListLibrary())
            {
                if (size == colony.Data.Length && ReadStored(stored) is { } data && data.AsSpan().SequenceEqual(colony.Data))
                    return stored;
            }
            return AddToLibrary($"{Path.GetFileNameWithoutExtension(colony.Name)} - {SaveHeader.TryRead(colony.Data)?.DisplayCycle ?? 0}", colony.Data);
        }

        private bool IsStored(string name) => ListLibrary().Any(s => s.name == name) || ListBackups().Any(b => b.name == name);

        public byte[]? ReadStored(string name)
        {
            if (!IsStored(name))
                return null;
            string path = Path.Combine(SavesDirectory, name);
            return new FileInfo(path).Length > MaxSaveBytes ? null : File.ReadAllBytes(path);
        }

        public bool DeleteStored(string name)
        {
            if (!IsStored(name))
                return false;
            File.Delete(Path.Combine(SavesDirectory, name));
            return true;
        }

        public bool HasColony(string baseName) => TryReadSave(PathSandbox.IsSafeFileName(baseName) ? baseName : "current") is { Length: > 0 };

        public SaveFile? TryLoadColony(string baseName)
        {
            string fileName = PathSandbox.IsSafeFileName(baseName) ? baseName : "current";
            byte[]? data = TryReadSave(fileName);
            if (data == null || data.Length == 0) return null;

            string colonyName = TryReadInfo(fileName)?.Name ?? fileName;
            return new SaveFile(RelayProtocol.SanitizeColonyName(colonyName) + ".sav", data);
        }

        public void RotateBackups(string targetPath)
        {
            if (BackupCount <= 0) return;
            if (!File.Exists(targetPath)) return;

            string safeTarget = PathSandbox.ResolveInsideRoot(SavesDirectory, targetPath)
                                ?? throw new InvalidOperationException("Unsafe save target.");
            Directory.CreateDirectory(BackupsDirectory);
            string stem = Path.GetFileNameWithoutExtension(safeTarget);

            // Shift existing backups.
            for (int i = BackupCount - 1; i >= 1; i--)
            {
                string from = BackupPath(stem, i);
                string to = BackupPath(stem, i + 1);
                if (File.Exists(from))
                {
                    TryDelete(to);
                    File.Move(from, to);
                }
            }
            string first = BackupPath(stem, 1);
            TryDelete(first);
            File.Copy(safeTarget, first, overwrite: true);

            // Trim beyond retention.
            foreach (var file in Directory.EnumerateFiles(BackupsDirectory, stem + ".*.sav").OrderByDescending(f => f))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (int.TryParse(name.Substring(stem.Length + 1), out int idx) && idx > BackupCount)
                    TryDelete(file);
            }
        }

        private string BackupPath(string stem, int index) => Path.Combine(BackupsDirectory, $"{stem}.{index}.sav");

        public IReadOnlyList<string> ListSaves()
        {
            if (!Directory.Exists(SavesDirectory)) return Array.Empty<string>();
            return Directory.EnumerateFiles(SavesDirectory, "*.sav", SearchOption.TopDirectoryOnly)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public byte[]? TryReadSave(string name)
        {
            if (!PathSandbox.IsSafeFileName(name)) return null;
            string candidate = name.EndsWith(".sav", StringComparison.OrdinalIgnoreCase) ? name : name + ".sav";
            string? safe = PathSandbox.ResolveInsideRoot(SavesDirectory, Path.Combine(SavesDirectory, candidate));
            if (safe == null || !File.Exists(safe)) return null;
            var info = new FileInfo(safe);
            if (info.Length > MaxSaveBytes) return null;
            return File.ReadAllBytes(safe);
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { /* ignore */ }
        }
    }
}
