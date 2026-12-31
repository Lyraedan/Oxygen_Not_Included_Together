using HarmonyLib;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
	internal static class LorePatches
	{
		[HarmonyPatch(typeof(LoreBearer), nameof(LoreBearer.OnSpawn))]
		public static class LoreBearer_OnSpawn_Patch
		{
			public static void Postfix(LoreBearer __instance)
			{
				using var _ = Profiler.Scope();
				// Most of this junk is just decoration and has no id.
				__instance.gameObject.AddOrGet<NetworkIdentity>().RegisterIdentity();
				__instance.gameObject.AddOrGet<LoreSyncer>();
			}
		}

		[HarmonyPatch(typeof(LoreBearer), nameof(LoreBearer.OnClickRead))]
		public static class LoreBearer_OnClickRead_Patch
		{
			public static void Prefix(LoreBearer __instance)
			{
				using var _ = Profiler.Scope();
				if (__instance.TryGetComponent<LoreSyncer>(out var syncer))
					syncer.BeginRead(!__instance.BeenClicked);
			}

			// Also runs when the click throws, or no databank would ever appear again.
			public static void Finalizer() => LoreSyncer.EndRead();
		}
	}
}
