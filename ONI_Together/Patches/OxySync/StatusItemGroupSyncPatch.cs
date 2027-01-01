using System;
using HarmonyLib;
using ONI_Together.Networking.Components;

namespace ONI_Together.Patches.OxySync
{
    /// <summary>
    /// Status items are replicated by the central StatusItemsSyncService. Only the
    /// AddStatusItem hook is needed to register a group the first time it becomes non-empty;
    /// the central 0.5s tick handles changes, empty clears, and cleanup.
    /// </summary>
    [HarmonyPatch(typeof(StatusItemGroup), nameof(StatusItemGroup.AddStatusItem))]
    public static class StatusItemGroupAddSyncPatch
    {
        public static void Postfix(StatusItemGroup __instance)
        {
            StatusItemsSyncService.NotifyStatusGroupChanged(__instance);
        }
    }
}
