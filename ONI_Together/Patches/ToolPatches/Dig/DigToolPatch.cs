using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Orders;
using ONI_Together.Networking.Orders;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.ToolPatches.Dig
{
    [HarmonyPatch(typeof(DigTool), nameof(DigTool.PlaceDig))]
    public static class DigTool_PlaceDig_Patch
    {
        public static void Postfix(GameObject __result)
        {
            using var _ = Profiler.Scope();

            if (!MultiplayerSession.InActiveSession || PlanningOrderSyncer.IsApplyingOrders)
                return;

            if (__result != null)
            {
                PlanningOrderOwner existingOwner = __result.GetComponent<PlanningOrderOwner>();
                if (existingOwner == null || !existingOwner.HasOwner)
                {
                    ulong ownerId = MultiplayerSession.LocalUserID;
                    Color ownerColor = PlanningOrderOwnership.ResolvePlayerColor(ownerId);
                    PlanningOrderOwnership.Attach(__result, ownerId, ownerColor, onlyIfMissing: true);
                }
            }
        }
    }
}
