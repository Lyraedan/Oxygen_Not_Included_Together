using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.States;
using Steamworks;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using ONI_Together.Networking.OxySync;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;
using UnityEngine;
using YamlDotNet.Core;

namespace ONI_Together.Networking.Packets.Core
{
	public class PlayerCursorPacket : IPacket
	{
		private const int CursorStateBits = 6;
		private const int CursorStateMask = (1 << CursorStateBits) - 1; // 0x3F
		private const int BuildingOrientationShift = CursorStateBits;   // 6
		private const int DragModeShift = BuildingOrientationShift + 3; // 9

		private const int BuildingAllowedBit = 1 << 11;
		private const int DraggingBit = 1 << 12;
		private const int HasUtilityPathBit = 1 << 13;
		private const int HasBrushPreviewBit = 1 << 14;
		private const int PointerOverUIBit = 1 << 15;

		public ulong PlayerID;
		public string PlayerName;
		public Vector3 Position;
		public Color Color;
		public CursorState CursorState;

		// Building visualizer
		public string BuildingPrefabId;
		public Orientation BuildingOrientation = Orientation.Neutral;
		public bool BuildingAllowed;

		// Build area display (The <number> x <numer> display area)
		public bool Dragging = false;
		public Vector3 AreaDownPos;
		public DragTool.Mode DragMode = DragTool.Mode.Box;
		public Vector2 LengthLimit = Vector2.zero;
		public bool HasBrushPreview;
		public byte BrushRadius;
		public bool PointerOverUI;

        // Utility path visualizer
        public bool HasUtilityPath = false;
        public uint[] UtilityPathData;

        // Viewport for targeted sync
        public int ViewMinX, ViewMinY, ViewMaxX, ViewMaxY;

        public void Serialize(BinaryWriter writer)
		{
		    using var _ = Profiler.Scope();

		    writer.Write(PlayerID);
		    writer.Write(PlayerName);
		    writer.Write(Position);
		    writer.Write(Color);

		    ushort flags = 0;
		    flags |= (ushort)((int)CursorState & CursorStateMask);
		    flags |= (ushort)(((int)BuildingOrientation & 0x7) << BuildingOrientationShift);
		    flags |= (ushort)(((int)DragMode & 0x3) << DragModeShift);

		    if (BuildingAllowed)
		        flags |= BuildingAllowedBit;

		    if (Dragging)
		        flags |= DraggingBit;

		    if (HasUtilityPath)
		        flags |= HasUtilityPathBit;

		    if (HasBrushPreview)
		        flags |= HasBrushPreviewBit;

		    if (PointerOverUI)
		        flags |= PointerOverUIBit;

		    writer.Write(flags);

		    uint viewMin = ((uint)(ushort)ViewMinX << 16) | (ushort)ViewMinY;
		    uint viewMax = ((uint)(ushort)ViewMaxX << 16) | (ushort)ViewMaxY;

		    writer.Write(viewMin);
		    writer.Write(viewMax);

		    writer.Write(BuildingPrefabId);

		    if (Dragging)
		    {
		        writer.Write(AreaDownPos);
		        writer.Write(LengthLimit);
		    }

		    if (HasBrushPreview)
		        writer.Write(BrushRadius);

		    if (HasUtilityPath)
		    {
		        writer.Write(UtilityPathData.Length);
		        for (int i = 0; i < UtilityPathData.Length; i++)
		            writer.Write(UtilityPathData[i]);
		    }
		}

		public void Deserialize(BinaryReader reader)
		{
		    using var _ = Profiler.Scope();

		    PlayerID = reader.ReadUInt64();
		    PlayerName = reader.ReadString();
		    Position = reader.ReadVector3();
		    Color = reader.ReadColor();

		    ushort flags = reader.ReadUInt16();
		    CursorState = (CursorState)(flags & CursorStateMask);
		    BuildingOrientation = (Orientation)((flags >> BuildingOrientationShift) & 0x7);
		    DragMode = (DragTool.Mode)((flags >> DragModeShift) & 0x3);
		    BuildingAllowed = (flags & BuildingAllowedBit) != 0;
		    Dragging = (flags & DraggingBit) != 0;
		    HasUtilityPath = (flags & HasUtilityPathBit) != 0;
		    HasBrushPreview = (flags & HasBrushPreviewBit) != 0;
		    PointerOverUI = (flags & PointerOverUIBit) != 0;

		    uint viewMin = reader.ReadUInt32();
		    uint viewMax = reader.ReadUInt32();

		    ViewMinX = (short)(viewMin >> 16);
		    ViewMinY = (short)(viewMin & 0xFFFF);

		    ViewMaxX = (short)(viewMax >> 16);
		    ViewMaxY = (short)(viewMax & 0xFFFF);

		    BuildingPrefabId = reader.ReadString();

		    if (Dragging)
		    {
		        AreaDownPos = reader.ReadVector3();
		        LengthLimit = reader.ReadVector2();
		    }

		    if (HasBrushPreview)
		        BrushRadius = reader.ReadByte();
		    else
		        BrushRadius = 0;

		    if (HasUtilityPath)
		    {
		        int count = reader.ReadInt32();
		        UtilityPathData = new uint[count];
		        for (int i = 0; i < count; i++)
		            UtilityPathData[i] = reader.ReadUInt32();
		    }
		    else
		        UtilityPathData = null;
		}
        public void OnDispatched()
		{
			using var _ = Profiler.Scope();

			if (PlayerID == MultiplayerSession.LocalUserID)
				return;

			bool hasCursor = MultiplayerSession.TryGetCursorObject(PlayerID, out PlayerCursor cursor);
			if (!hasCursor && Utils.IsInGame())
			{
				MultiplayerSession.CreateNewPlayerCursor(PlayerID, CursorState, Color); // Create a cursor if one doesn't exist.
				hasCursor = MultiplayerSession.TryGetCursorObject(PlayerID, out cursor);
			}

			if (hasCursor)
			{
				cursor.SetPlayerName(PlayerName);
				cursor.SetState(CursorState);
				cursor.SetColor(Color);
				cursor.SetVisibility(true);
				cursor.StopCoroutine("InterpolateCursorPosition");
				cursor.StartCoroutine(InterpolateCursorPosition(cursor, Position));

				cursor.ViewMinX = ViewMinX;
				cursor.ViewMinY = ViewMinY;
				cursor.ViewMaxX = ViewMaxX;
				cursor.ViewMaxY = ViewMaxY;
			}


			// Forward to others if host
			if (MultiplayerSession.IsHost)
			{
				// Update Viewport in Syncer
				if (WorldStateSyncer.Instance != null)
				{
					WorldStateSyncer.Instance.UpdateClientView(PlayerID, ViewMinX, ViewMinY, ViewMaxX, ViewMaxY);
				}

				// Subscribe player to viewport chunk groups
				if (hasCursor)
				{
					int worldId = cursor.GetMyWorldId();
					if (worldId >= 0)
						UpdateChunkSubscriptions(PlayerID, cursor, worldId);
				}

				// Forward cursor updates unreliably only to OTHER clients (never echo back to sender or send Reliable)
				if (MultiplayerSession.ConnectedPlayers.Count > 1)
				{
					var excluded = new HashSet<ulong> { MultiplayerSession.HostUserID, PlayerID };
					PacketSender.SendToAllExcluding(this, excluded, PacketSendMode.Unreliable);
				}
			}
		}

		private IEnumerator InterpolateCursorPosition(PlayerCursor cursor, Vector3 targetPos)
		{
			using var _ = Profiler.Scope();

			Vector3 start = cursor.HasAnchoredPosition ? cursor.AnchoredWorldPosition : targetPos;
			float duration = CursorManager.SendInterval;
			float elapsed = 0f;

			while (elapsed < duration)
			{
				elapsed += Time.unscaledDeltaTime;
				float t = elapsed / duration;
				cursor.SetAnchoredWorldPosition(Vector3.Lerp(start, targetPos, t));
				UpdateVisualizers(cursor, cursor.AnchoredWorldPosition);
				yield return null;
			}

			cursor.SetAnchoredWorldPosition(targetPos);
			UpdateVisualizers(cursor, targetPos);
		}

		private void UpdateVisualizers(PlayerCursor cursor, Vector3 position)
		{
			cursor.buildingVisualiser.UpdateVisualizer(BuildingPrefabId, position, BuildingOrientation, Color, BuildingAllowed);
			cursor.areaVisualizer.UpdateArea(Color, AreaDownPos, position, Dragging, DragMode, LengthLimit, HasBrushPreview, BrushRadius);
			cursor.utilityVisualizer.UpdatePath(BuildingPrefabId, UtilityPathData, Color);

			bool hasOtherVisualizer = !string.IsNullOrEmpty(BuildingPrefabId)
				|| Dragging
				|| HasBrushPreview
				|| (HasUtilityPath && UtilityPathData != null && UtilityPathData.Length > 0);
			cursor.tileVisualizer.UpdateTile(Color, position, !PointerOverUI && !hasOtherVisualizer && !IsMenuState(CursorState));

			// Dynamically adjust the player's chunk subscriptions based off their cursor position
			if (MultiplayerSession.IsHost)
			{
				int currentWorld = cursor.GetMyWorldId();
				if (currentWorld >= 0 && currentWorld != cursor.InterestGroup)
				{
					cursor.InterestGroup = currentWorld;
					UpdateChunkSubscriptions(PlayerID, cursor, currentWorld);
				}
			}
		}

		private static bool IsMenuState(CursorState state)
		{
			return state == CursorState.NONE
				|| state == CursorState.MENU_RESEARCH
				|| state == CursorState.MENU_SKILLS
				|| state == CursorState.MENU_STARMAP
				|| state == CursorState.MENU_PRINTING_POD;
		}

		private void UpdateChunkSubscriptions(ulong playerId, PlayerCursor cursor, int worldId)
		{
			var newChunks = new HashSet<int>();
			foreach (var g in WorldChunkHelper.GetChunkGroupIdsInRect(
				worldId, cursor.ViewMinX, cursor.ViewMinY,
				cursor.ViewMaxX, cursor.ViewMaxY))
			{
				if (!WorldChunkHelper.IsGroupFullyFogged(g))
					newChunks.Add(g);
			}

			foreach (var g in newChunks)
				if (!cursor.SubscribedChunks.Contains(g))
				{
					InterestGroupManager.AddPlayerToGroup(playerId, g);
					OxySyncManager.SendFullStateToPlayerForGroup(playerId, g);
				}

			foreach (var g in cursor.SubscribedChunks)
				if (!newChunks.Contains(g))
					InterestGroupManager.RemovePlayerFromGroup(playerId, g);

			cursor.SubscribedChunks = newChunks;
		}

	}
}
