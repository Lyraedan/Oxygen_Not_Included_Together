using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.Critters
{
	internal static class TrapPatches
	{
		[HarmonyPatch(typeof(TrapTrigger), nameof(TrapTrigger.OnSpawn))]
		public static class TrapTrigger_OnSpawn_Patch
		{
			public static void Postfix(TrapTrigger __instance)
			{
				using var _ = Profiler.Scope();
				// Not for plants that eat critters, they have their own states.
				if (__instance.TryGetComponent<Trap>(out var _trap) || __instance.gameObject.GetDef<ReusableTrap.Def>() != null)
					__instance.gameObject.AddOrGet<TrapSyncer>();
			}
		}

		// Only the host decides what gets caught.
		[HarmonyPatch(typeof(TrapTrigger), nameof(TrapTrigger.OnCreatureOnTrap))]
		public static class TrapTrigger_OnCreatureOnTrap_Patch
		{
			public static bool Prefix(TrapTrigger __instance)
			{
				return !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient
					|| !__instance.TryGetComponent<TrapSyncer>(out var _syncer);
			}
		}

		[HarmonyPatch(typeof(CreatureLure), nameof(CreatureLure.OnSpawn))]
		public static class CreatureLure_OnSpawn_Patch
		{
			public static void Postfix(CreatureLure __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<LureSyncer>();
				__instance.gameObject.AddOrGet<StorageSyncer>();
			}
		}

		[HarmonyPatch(typeof(CreatureLure), nameof(CreatureLure.ChangeBaitSetting))]
		public static class CreatureLure_ChangeBaitSetting_Patch
		{
			public static bool Prefix(CreatureLure __instance, Tag baitSetting)
			{
				using var _ = Profiler.Scope();
				if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
					return true;
				// Not there yet while the lure spawns with the bait from the save.
				if (!__instance.TryGetComponent<LureSyncer>(out var syncer) || syncer.IsApplying)
					return true;
				syncer.RequestBait(baitSetting);
				return false;
			}
		}
	}
}
