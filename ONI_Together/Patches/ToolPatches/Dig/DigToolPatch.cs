using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Orders;
using ONI_Together.Networking.Packets.Tools.Dig;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.ToolPatches.Dig
{
    [HarmonyPatch(typeof(DigTool), nameof(DigTool.PlaceDig))]
    public static class DigTool_PlaceDig_Patch
    {
        public static void Prefix(int cell, out GameObject __state)
        {
            __state = Grid.IsValidCell(cell) ? Grid.Objects[cell, 7] : null;
        }

        public static void Postfix(int cell, int animationDelay, GameObject __state, GameObject __result)
        {
            using var _ = Profiler.Scope();

            if (!MultiplayerSession.InActiveSession)
                return;

            if (DiggablePacket.ProcessingIncoming)
                return;

            if (__result != null && __result != __state)
            {
                PlanningOrderOwner existingOwner = __result.GetComponent<PlanningOrderOwner>();
                if (existingOwner == null || !existingOwner.HasOwner)
                {
                    ulong ownerId = MultiplayerSession.LocalUserID;
                    Color ownerColor = PlanningOrderOwnership.ResolvePlayerColor(ownerId);
                    PlanningOrderOwnership.Attach(__result, ownerId, ownerColor, onlyIfMissing: true);
                }
            }

            var packet = new DiggablePacket(cell, animationDelay);
            PlanningOrderOwner owner = __result != null ? __result.GetComponent<PlanningOrderOwner>() : null;
            if (owner != null && owner.HasOwner)
            {
                packet.HasOwner = true;
                packet.OwnerId = owner.OwnerId;
                packet.OwnerColor = owner.SavedColor;
            }

            PacketSender.SendToAllOtherPeers(packet);
        }
    }
}