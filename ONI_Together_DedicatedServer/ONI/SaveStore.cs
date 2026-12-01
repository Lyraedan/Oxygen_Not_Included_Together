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
        }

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
            AtomicWrite(ColonyNamePath(baseName), Encoding.UTF8.GetBytes(colonyName));
        }

        private string ModsPath(string baseName) => Path.ChangeExtension(ColonyNamePath(baseName), ".mods.json");

        public void WriteMods(string baseName, IReadOnlyList<RelayMod> mods)
        {
            AtomicWrite(ModsPath(baseName), Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(mods, Formatting.Indented)));
        }

        public List<RelayMod>? TryReadMods(string baseName)
        {
            string path = ModsPath(baseName);
            if (!File.Exists(path))
                return null;

            try
            {
                return JsonConvert.DeserializeObject<List<RelayMod>>(File.ReadAllText(path, Encoding.UTF8))?.Where(m => m != null).ToList();
            }
            catch (JsonException)
            {
                return null;
            }
        }

        public void DeleteMods(string baseName) => TryDelete(ModsPath(baseName));

        public void KeepBeforeModChange(string baseName)
        {
            byte[]? current = TryReadSave(PathSandbox.IsSafeFileName(baseName) ? baseName : "current");
            if (current == null)
                return;

            string folder = Path.Combine(SavesDirectory, "before-mod-change");
            AtomicWrite(Path.Combine(folder, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + ".sav"), current);
            foreach (string old in Directory.GetFiles(folder, "*.sav").OrderByDescending(f => f, StringComparer.Ordinal).Skip(Math.Max(1, BackupCount)))
                TryDelete(old);
        }

        public const int MaxScheduledBackups = 1000;

        public string ScheduledDirectory => Path.Combine(SavesDirectory, "scheduled");

        // The newest file tells when the last backup was, so a restart does not start the interval again
        public bool KeepScheduled(byte[] data, DateTime nowUtc, TimeSpan interval, TimeSpan keep)
        {
            var files = Directory.Exists(ScheduledDirectory)
                ? Directory.GetFiles(ScheduledDirectory, "*.sav").OrderByDescending(f => f, StringComparer.Ordinal).ToList()
                : new List<string>();
            foreach (string old in files.Skip(1).Where(f => nowUtc - File.GetLastWriteTimeUtc(f) > keep).Concat(files.Skip(MaxScheduledBackups - 1)).Distinct().ToList())
                TryDelete(old);

            if (files.Count > 0 && (nowUtc - File.GetLastWriteTimeUtc(files[0]) < interval || File.ReadAllBytes(files[0]).AsSpan().SequenceEqual(data)))
                return false;
            string path = Path.Combine(ScheduledDirectory, nowUtc.ToString("yyyyMMdd-HHmmss-fff") + ".sav");
            AtomicWrite(path, data);
            File.SetLastWriteTimeUtc(path, nowUtc);
            return true;
        }

        public IEnumerable<(string name, DateTime timeUtc, int cycle)> ListBackups()
        {
            return new[] { BackupsDirectory, ScheduledDirectory, Path.Combine(SavesDirectory, "before-mod-change") }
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

            string namePath = ColonyNamePath(fileName);
            string colonyName = File.Exists(namePath) ? File.ReadAllText(namePath, Encoding.UTF8) : fileName;
            return new SaveFile(RelayProtocol.SanitizeColonyName(colonyName) + ".sav", data);
        }

        private string ColonyNamePath(string baseName)
        {
            string fileName = PathSandbox.IsSafeFileName(baseName) ? baseName : "current";
            return Path.Combine(SavesDirectory, fileName + ".colony");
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
