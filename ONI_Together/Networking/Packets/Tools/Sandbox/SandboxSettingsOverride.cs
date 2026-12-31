using System.Collections.Generic;

namespace ONI_Together.Networking.Packets.Tools.Sandbox
{
    /// <summary>
    /// Read-only override for SandboxSettings while applying a received sandbox packet.
    /// Avoids SandboxSettings setters because they persist KPlayerPrefs (full YAML write) and refresh host UI per call.
    /// </summary>
    internal static class SandboxSettingsOverride
    {
        private static readonly Dictionary<string, int> Ints = new Dictionary<string, int>();
        private static readonly Dictionary<string, float> Floats = new Dictionary<string, float>();
        private static readonly Dictionary<string, string> Strings = new Dictionary<string, string>();
        private static bool _active;

        public static void Begin()
        {
            Ints.Clear();
            Floats.Clear();
            Strings.Clear();
            _active = true;
        }

        public static void End()
        {
            _active = false;
            Ints.Clear();
            Floats.Clear();
            Strings.Clear();
        }

        public static void SetInt(string key, int value) => Ints[key] = value;

        public static void SetFloat(string key, float value) => Floats[key] = value;

        public static void SetString(string key, string value) => Strings[key] = value ?? string.Empty;

        public static bool TryGetInt(string key, out int value)
        {
            if (_active && Ints.TryGetValue(key, out value))
                return true;
            value = 0;
            return false;
        }

        public static bool TryGetFloat(string key, out float value)
        {
            if (_active && Floats.TryGetValue(key, out value))
                return true;
            value = 0f;
            return false;
        }

        public static bool TryGetString(string key, out string value)
        {
            if (_active && Strings.TryGetValue(key, out value))
                return true;
            value = null;
            return false;
        }
    }
}
