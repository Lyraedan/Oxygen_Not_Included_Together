using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Orders;
using ONI_Together.Networking.Packets.Tools.Mop;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.ToolPatches.Mop
{
	[HarmonyPatch(typeof(MopTool), "OnDragTool")]
	public static class MoptoolPatch
	{
		public static void Prefix(int cell, int distFromOrigin)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession)
				return;

			if (!Grid.IsValidCell(cell))
				return;

			if (MopToolPacket.ProcessingIncoming)
				return;

			var packet = new MopToolPacket { cell = cell, distFromOrigin = distFromOrigin };
			GameObject existing = Grid.Objects[cell, 8];
			PlanningOrderOwner owner = existing != null ? existing.GetComponent<PlanningOrderOwner>() : null;
			if (owner != null && owner.HasOwner)
			{
				packet.HasOwner = true;
				packet.OwnerId = owner.OwnerId;
				packet.OwnerColor = owner.SavedColor;
			}
			else
			{
				ulong ownerId = MultiplayerSession.LocalUserID;
				packet.HasOwner = ownerId != 0;
				packet.OwnerId = ownerId;
				packet.OwnerColor = PlanningOrderOwnership.ResolvePlayerColor(ownerId);
			}

			PacketSender.SendToAllOtherPeers(packet);
		}

		public static void Postfix(int cell)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || !Grid.IsValidCell(cell))
				return;

			GameObject mopObject = Grid.Objects[cell, 8];
			if (mopObject == null || mopObject.GetComponent<Moppable>() == null)
				return;

			ulong ownerId;
			Color ownerColor;
			if (MopToolPacket.ProcessingIncoming)
			{
				if (!MopToolPacket.HasIncomingOwner || MopToolPacket.HadTargetBefore)
					return;
				ownerId = MopToolPacket.IncomingOwnerId;
				ownerColor = MopToolPacket.IncomingOwnerColor;
			}
			else
			{
				ownerId = MultiplayerSession.LocalUserID;
				ownerColor = PlanningOrderOwnership.ResolvePlayerColor(ownerId);
			}

			PlanningOrderOwnership.Attach(mopObject, ownerId, ownerColor, onlyIfMissing: true);
		}
	}
}
