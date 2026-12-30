using HarmonyLib;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.Navigation
{
	[HarmonyPatch(typeof(Navigator), nameof(Navigator.BeginTransition))]
	public static class Navigator_BeginTransition_SyncPatch
	{
		static void Postfix(Navigator __instance)
		{
			using var _ = Profiler.Scope();
			if (__instance.TryGetComponent<NavigatorSyncer>(out var syncer))
				syncer.OnHostTransitionBegun();
		}
	}

	[HarmonyPatch(typeof(Navigator), nameof(Navigator.Stop))]
	public static class Navigator_Stop_SyncPatch
	{
		static void Postfix(Navigator __instance)
		{
			using var _ = Profiler.Scope();
			if (__instance.TryGetComponent<NavigatorSyncer>(out var syncer))
				syncer.OnHostNavigatorStateChanged();
		}
	}

	[HarmonyPatch(typeof(Navigator), nameof(Navigator.Pause))]
	public static class Navigator_Pause_SyncPatch
	{
		static void Postfix(Navigator __instance)
		{
			using var _ = Profiler.Scope();
			if (__instance.TryGetComponent<NavigatorSyncer>(out var syncer))
				syncer.OnHostNavigatorStateChanged();
		}
	}

	[HarmonyPatch(typeof(Navigator), nameof(Navigator.Unpause))]
	public static class Navigator_Unpause_SyncPatch
	{
		static void Postfix(Navigator __instance)
		{
			using var _ = Profiler.Scope();
			if (__instance.TryGetComponent<NavigatorSyncer>(out var syncer))
				syncer.OnHostNavigatorStateChanged();
		}
	}

}
