using System.Linq;
using HarmonyLib;
using ONI_Together.Networking.Transport.Relay;

namespace ONI_Together.Patches
{
	[HarmonyPatch(typeof(CodexCache), nameof(CodexCache.CodexCacheInit))]
	internal static class CodexReusePatch
	{
		private static string _builtFor;

		private static string Key()
		{
			var dlcs = SaveLoader.Instance?.GameInfo.dlcIds;
			return dlcs == null ? null : string.Join("|", dlcs.OrderBy(id => id)) + "#" + Localization.GetCurrentLanguageCode();
		}

		private static bool OnlyOurs()
		{
			var info = Harmony.GetPatchInfo(AccessTools.Method(typeof(CodexCache), nameof(CodexCache.CodexCacheInit)));
			return info == null || info.Owners.Count <= 1;
		}

		private static bool Prefix(out bool __state)
		{
			string key = Key();
			__state = !(RelayModSync.OnServer && key != null && key == _builtFor
				&& CodexCache.entries != null && CodexCache.entries.Count > 0 && OnlyOurs());
			return __state;
		}

		private static void Postfix(bool __state)
		{
			if (__state)
				_builtFor = Key();
		}
	}
}
