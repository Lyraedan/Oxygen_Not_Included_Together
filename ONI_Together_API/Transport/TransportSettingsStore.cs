using JetBrains.Annotations;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ONI_Together_API.Transport
{
    /// <summary>
    /// A small per-transport settings file, modelled on the main mod's JSON
    /// configuration. The file is split into host and client sections so a
    /// transport can remember both sides of the Custom tab.
    ///
    /// Path:
    ///   &lt;persistentDataPath&gt;/ONI_Together/Transports/&lt;provider-id&gt;.json
    /// </summary>
    [PublicAPI]
    public sealed class TransportSettingsStore
    {
        private readonly object _gate = new object();
        private readonly string _providerId;
        private readonly string _path;

        private TransportSettingsFile _file;
        private bool _loaded;

        public TransportSettingsStore(string providerId)
        {
            _providerId = string.IsNullOrWhiteSpace(providerId) ? "transport" : providerId.Trim();
            _path = Path.Combine(GetRootDirectory(), SafeFileName(_providerId) + ".json");
        }

        public string FilePath => _path;

        public bool HasValues(TransportSettingScope scope)
        {
            lock (_gate)
            {
                LoadLocked();
                return GetScopeLocked(scope).Count > 0;
            }
        }

        public string Get(TransportSettingScope scope, string key, string fallback = "")
        {
            if (string.IsNullOrEmpty(key))
                return fallback ?? string.Empty;

            lock (_gate)
            {
                LoadLocked();
                Dictionary<string, string> values = GetScopeLocked(scope);
                return values.TryGetValue(key, out string value) && value != null
                    ? value
                    : (fallback ?? string.Empty);
            }
        }

        public void Set(TransportSettingScope scope, string key, string value)
        {
            if (string.IsNullOrEmpty(key))
                return;

            lock (_gate)
            {
                LoadLocked();
                GetScopeLocked(scope)[key] = value ?? string.Empty;
                SaveLocked();
            }
        }

        /// <summary>
        /// Copies the given settings into the store. When <paramref name="allowedKeys"/>
        /// is supplied, only those keys are saved; use it to keep transient keys such
        /// as transportId, displayName and hostUserId out of the file.
        /// </summary>
        public void Remember(
            TransportSettingScope scope,
            IDictionary<string, string> settings,
            IEnumerable<string> allowedKeys = null)
        {
            if (settings == null)
                return;

            HashSet<string> allowed = null;
            if (allowedKeys != null)
            {
                allowed = new HashSet<string>(StringComparer.Ordinal);
                foreach (string key in allowedKeys)
                {
                    if (!string.IsNullOrEmpty(key))
                        allowed.Add(key);
                }
            }

            lock (_gate)
            {
                LoadLocked();
                Dictionary<string, string> values = GetScopeLocked(scope);

                bool changed = false;
                foreach (KeyValuePair<string, string> pair in settings)
                {
                    if (string.IsNullOrEmpty(pair.Key))
                        continue;
                    if (allowed != null && !allowed.Contains(pair.Key))
                        continue;

                    string value = pair.Value ?? string.Empty;
                    if (!values.TryGetValue(pair.Key, out string existing) || existing != value)
                    {
                        values[pair.Key] = value;
                        changed = true;
                    }
                }

                if (changed)
                    SaveLocked();
            }
        }

        private Dictionary<string, string> GetScopeLocked(TransportSettingScope scope)
        {
            if ((scope & TransportSettingScope.Client) != 0
                && (scope & TransportSettingScope.Host) == 0)
            {
                return _file.Client ??= new Dictionary<string, string>(StringComparer.Ordinal);
            }

            return _file.Host ??= new Dictionary<string, string>(StringComparer.Ordinal);
        }

        private void LoadLocked()
        {
            if (_loaded)
                return;

            _loaded = true;

            try
            {
                if (!File.Exists(_path))
                {
                    _file = new TransportSettingsFile();
                    return;
                }

                string json = File.ReadAllText(_path);
                _file = JsonConvert.DeserializeObject<TransportSettingsFile>(json)
                        ?? new TransportSettingsFile();
            }
            catch (Exception ex)
            {
                Debug.LogWarning(
                    "[ONI Together] Could not read transport settings for '" +
                    _providerId + "': " + ex.Message);
                _file = new TransportSettingsFile();
            }
        }

        private void SaveLocked()
        {
            try
            {
                string directory = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                string json = JsonConvert.SerializeObject(_file ?? new TransportSettingsFile(), Formatting.Indented);

                // Write a temporary file first so a crash cannot leave a
                // half-written settings file behind.
                string temporary = _path + ".tmp";
                File.WriteAllText(temporary, json);

                if (File.Exists(_path))
                    File.Delete(_path);
                File.Move(temporary, _path);
            }
            catch (Exception ex)
            {
                Debug.LogWarning(
                    "[ONI Together] Could not save transport settings for '" +
                    _providerId + "': " + ex.Message);
            }
        }

        private static string GetRootDirectory()
        {
            string root = null;
            try
            {
                root = Application.persistentDataPath;
            }
            catch
            {
                // Fall through to a temp folder in non-Unity harnesses.
            }

            if (string.IsNullOrEmpty(root))
                root = Path.GetTempPath();

            return Path.Combine(root, "ONI_Together", "Transports");
        }

        private static string SafeFileName(string value)
        {
            var builder = new System.Text.StringBuilder(value.Length);
            foreach (char c in value)
            {
                builder.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
            }

            return builder.Length == 0 ? "transport" : builder.ToString();
        }
    }

    [Serializable]
    internal sealed class TransportSettingsFile
    {
        [JsonProperty("host")]
        public Dictionary<string, string> Host { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        [JsonProperty("client")]
        public Dictionary<string, string> Client { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
    }
}
