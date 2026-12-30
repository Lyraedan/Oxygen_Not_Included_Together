using HarmonyLib;
using ONI_Together.Networking.Packets.Tools.Sandbox;

namespace ONI_Together.Patches.ToolPatches.Sandbox
{
    [HarmonyPatch(typeof(SandboxSettings), nameof(SandboxSettings.GetIntSetting))]
    internal static class SandboxSettingsGetIntSettingPatch
    {
        private static bool Prefix(string prefsKey, ref int __result)
        {
            if (!SandboxSettingsOverride.TryGetInt(prefsKey, out int value))
                return true;

            __result = value;
            return false;
        }
    }

    [HarmonyPatch(typeof(SandboxSettings), nameof(SandboxSettings.GetFloatSetting))]
    internal static class SandboxSettingsGetFloatSettingPatch
    {
        private static bool Prefix(string prefsKey, ref float __result)
        {
            if (!SandboxSettingsOverride.TryGetFloat(prefsKey, out float value))
                return true;

            __result = value;
            return false;
        }
    }

    [HarmonyPatch(typeof(SandboxSettings), nameof(SandboxSettings.GetStringSetting))]
    internal static class SandboxSettingsGetStringSettingPatch
    {
        private static bool Prefix(string prefsKey, ref string __result)
        {
            if (!SandboxSettingsOverride.TryGetString(prefsKey, out string value))
                return true;

            __result = value;
            return false;
        }
    }
}
