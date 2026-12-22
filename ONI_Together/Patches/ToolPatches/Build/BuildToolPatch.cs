using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.Tools.Build;
using System;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.ToolPatches.Build
{
    /// <summary>
    /// TryBuild runs on every mouse move and returns at once on the cell it handled last (lastDragCell), so a packet
    /// goes out only when this call placed something: BuildingDef.Instantiate ran (a queued build or a tile
    /// replacement), or the cell's Grid.Objects changed (instant build).
    /// </summary>
    [HarmonyPatch(typeof(BuildTool), nameof(BuildTool.TryBuild))]
    public static class BuildToolPatch
    {
        public struct Snapshot
        {
            public GameObject OnLayer;
            public GameObject OnReplacementLayer;
        }

        private static bool _inTryBuild;
        private static int _instantiated;

        /// <summary>Called by BuildingDefPatches.BuildingDef_Instantiate_Patch while TryBuild runs.</summary>
        public static void NoteInstantiated()
        {
            if (_inTryBuild)
                _instantiated++;
        }

        static void Prefix(BuildTool __instance, int cell, out Snapshot __state)
        {
            using var _ = Profiler.Scope();

            __state = default;
            _inTryBuild = true;
            _instantiated = 0;
            try
            {
                var def = __instance.def;
                if (def != null && Grid.IsValidCell(cell))
                    __state = Capture(def, cell);
            }
            catch (Exception ex)
            {
                DebugConsole.LogError($"[BuildToolPatch.Prefix] {ex}");
            }
        }

        static void Finalizer()
        {
            _inTryBuild = false;
        }

        static void Postfix(BuildTool __instance, int cell, Snapshot __state)
        {
            using var _ = Profiler.Scope();

            _inTryBuild = false;
            try
            {
                if (!MultiplayerSession.InActiveSession || __instance == null)
                    return;

                var def = __instance.def;
                var selectedElements = __instance.selectedElements;
                var orientation = __instance.GetBuildingOrientation;

                if (def == null || selectedElements == null || !Grid.IsValidCell(cell))
                    return;

                var after = Capture(def, cell);
                bool gridChanged =
                    (after.OnLayer != null && after.OnLayer != __state.OnLayer) ||
                    (after.OnReplacementLayer != null && after.OnReplacementLayer != __state.OnReplacementLayer);

                if (_instantiated == 0 && !gridChanged)
                    return;

                DebugConsole.Log($"[BuildTool] Placed {def.PrefabID} at cell {cell}");

                bool instantBuild = DebugHandler.InstantBuildMode || (Game.Instance.SandboxModeActive && SandboxToolParameterMenu.instance.settings.InstantBuild);
                var packet = new BuildPacket(
                    def.PrefabID,
                    cell,
                    orientation,
                    selectedElements,
                    def.ObjectLayer,
                    instantBuild
                );

                PacketSender.SendToAllOtherPeers(packet);
            }
            catch (Exception ex)
            {
                DebugConsole.LogError($"[BuildToolPatch.Postfix] {ex}");
            }
        }

        private static Snapshot Capture(BuildingDef def, int cell)
        {
            var snapshot = new Snapshot { OnLayer = Grid.Objects[cell, (int)def.ObjectLayer] };
            if (def.ReplacementLayer != ObjectLayer.NumLayers)
                snapshot.OnReplacementLayer = Grid.Objects[cell, (int)def.ReplacementLayer];
            return snapshot;
        }
    }
}
