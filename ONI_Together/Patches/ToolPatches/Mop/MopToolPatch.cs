using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Orders;
using ONI_Together.Networking.Orders;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.ToolPatches.Mop
{
	[HarmonyPatch(typeof(MopTool), nameof(MopTool.OnDragTool))]
	public static class MoptoolPatch
	{
		public static void Postfix(int cell)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || PlanningOrderSyncer.IsApplyingOrders || !Grid.IsValidCell(cell))
				return;

			GameObject mopObject = Grid.Objects[cell, 8];
			if (mopObject == null || mopObject.GetComponent<Moppable>() == null)
				return;

			ulong ownerId = MultiplayerSession.LocalUserID;
			Color ownerColor = PlanningOrderOwnership.ResolvePlayerColor(ownerId);
			PlanningOrderOwnership.Attach(mopObject, ownerId, ownerColor, onlyIfMissing: true);
		}
	}
}
