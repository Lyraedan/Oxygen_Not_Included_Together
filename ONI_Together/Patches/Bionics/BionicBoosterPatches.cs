using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Patches.World.SideScreen;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.Bionics
{
	internal static class BionicBoosterPatches
	{
		[HarmonyPatch(typeof(BionicMinionConfig), nameof(BionicMinionConfig.CreatePrefab))]
		public static class BionicMinionConfig_CreatePrefab_Patch
		{
			public static void Postfix(GameObject __result)
			{
				using var _ = Profiler.Scope();
				__result.AddOrGet<BionicBoosterSyncer>();
			}
		}

		// Boosters and the owned items panel pick a slot and call this one. The patch next door only
		// knows the other Assign, so every click in here went straight into the trash. Well done, us.
		[HarmonyPatch(typeof(Assignable), nameof(Assignable.Assign), typeof(IAssignableIdentity), typeof(AssignableSlotInstance))]
		public static class Assignable_AssignToSlot_Patch
		{
			public static void Postfix(Assignable __instance, IAssignableIdentity new_assignee, AssignableSlotInstance specificSlotInstance)
			{
				// Without a slot this was called by the patched one.
				if (specificSlotInstance != null)
					Assignable_Assign_Patch.Postfix(__instance, new_assignee);
			}
		}

		// The first booster of a new bionic comes from the host, too.
		[HarmonyPatch(typeof(BionicUpgradesMonitor), nameof(BionicUpgradesMonitor.SpawnAndInstallInitialUpgrade))]
		public static class BionicUpgradesMonitor_SpawnAndInstallInitialUpgrade_Patch
		{
			public static bool Prefix(BionicUpgradesMonitor.Instance smi)
			{
				if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
					return true;
				smi.sm.InitialUpgradeSpawned.Set(true, smi);
				smi.GoTo(smi.sm.inactive);
				return false;
			}
		}
	}
}
