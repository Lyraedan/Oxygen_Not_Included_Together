using HarmonyLib;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	internal static class MonumentPatches
	{
		[HarmonyPatch(typeof(MonumentPart), nameof(MonumentPart.OnSpawn))]
		public static class MonumentPart_OnSpawn_Patch
		{
			public static void Postfix(MonumentPart __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<MonumentSyncer>();
			}
		}

		[HarmonyPatch(typeof(MonumentPart), nameof(MonumentPart.SetState))]
		public static class MonumentPart_SetState_Patch
		{
			public static bool Prefix(MonumentPart __instance, string state)
			{
				using var _ = Profiler.Scope();
				return !__instance.TryGetComponent<MonumentSyncer>(out var syncer) || !syncer.TryRequestLook(state);
			}
		}

		// The flip button calls this directly from a lambda in the side screen. Whoever did that owes me an hour of sleep.
		[HarmonyPatch(typeof(Rotatable), nameof(Rotatable.Rotate))]
		public static class Rotatable_Rotate_Patch
		{
			public static bool Prefix(Rotatable __instance, ref Orientation __result)
			{
				if (!__instance.TryGetComponent<MonumentSyncer>(out var syncer) || !syncer.TryRequestFlip())
					return true;
				__result = __instance.Orientation;
				return false;
			}
		}
	}
}
