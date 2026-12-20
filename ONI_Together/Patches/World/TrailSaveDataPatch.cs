using HarmonyLib;
using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
	[HarmonyPatch(typeof(SaveGame), nameof(SaveGame.OnPrefabInit))]
	public static class SaveGame_OnPrefabInit_Patch
	{
		public static void Postfix(SaveGame __instance)
		{
			using var _ = Profiler.Scope();

			__instance.gameObject.AddOrGet<TrailSaveData>();
			SaveLoadRoot saveRoot = __instance.GetComponent<SaveLoadRoot>();
			if (saveRoot != null)
				saveRoot.TryDeclareOptionalComponent<TrailSaveData>();
		}
	}
}
