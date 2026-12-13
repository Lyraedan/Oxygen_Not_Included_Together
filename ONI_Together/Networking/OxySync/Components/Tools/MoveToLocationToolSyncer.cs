using ONI_Together.DebugTools;
using ONI_Together.Networking.Components;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components.Tools
{
    [SkipSaveFileSerialization]
    [FixedInterestGroup]
    public class MoveToLocationToolSyncer : NetworkBehaviour
    {
        internal enum MoveTargetKind
        {
            None,
            Navigator,
            Movable,
        }

        public static bool GetTargetNetIdFromMoveToLocationTool(MoveToLocationTool tool, out int netId)
        {
            netId = 0;
            if (tool == null || tool.gameObject == null || tool.gameObject.IsNullOrDestroyed())
            {
                DebugConsole.LogWarning("[MoveToLocationToolSyncer] MoveToLocationTool instance is null or destroyed.");
                return false;
            }

            var go = tool.targetNavigator?.gameObject ?? tool.targetMovable?.gameObject;
            if (go != null)
            {
                var identity = go.GetNetIdentity();
                if (identity != null && identity.NetId != 0)
                {
                    netId = identity.NetId;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Mirrors MoveToLocationTool.SetMoveToLocation: a Navigator only takes the move when it owns
        /// a MoveToLocationMonitor (duplicants, fetch drones). Capturable critters also get a Movable
        /// (EntityTemplates.CreateAndRegisterCreaturePrefab) but never a monitor, so a Navigator
        /// without one has to fall through instead of swallowing the move.
        /// </summary>
        internal static MoveTargetKind ResolveMoveTargetKind(Navigator navigator, Movable movable, out MoveToLocationMonitor.Instance moveMonitor)
        {
            moveMonitor = null;
            if (navigator != null)
            {
                moveMonitor = navigator.GetSMI<MoveToLocationMonitor.Instance>();
                if (moveMonitor != null)
                    return MoveTargetKind.Navigator;
            }

            if (movable != null)
                return MoveTargetKind.Movable;

            return MoveTargetKind.None;
        }

        private void MoveToLocation(int targetNetId, int targetCell)
        {
            DebugConsole.Log($"[MoveToLocationToolSyncer] Applying move for NetId {targetNetId} to cell {targetCell}");

            if (!NetworkIdentityRegistry.TryGet(targetNetId, out var go) || go == null)
            {
                DebugConsole.LogWarning($"[MoveToLocationToolSyncer] NetId {targetNetId} not found; move to {targetCell} dropped.");
                return;
            }

            go.TryGetComponent(out Navigator navigator);
            go.TryGetComponent(out Movable movable);

            switch (ResolveMoveTargetKind(navigator, movable, out var moveMonitor))
            {
                case MoveTargetKind.Navigator:
                    moveMonitor?.MoveToLocation(targetCell);
                    DebugConsole.Log($"[MoveToLocationToolSyncer] Navigator with NetId {targetNetId} moved to {targetCell}");
                    return;

                case MoveTargetKind.Movable:
                    movable?.MoveToLocation(targetCell);
                    DebugConsole.Log($"[MoveToLocationToolSyncer] Movable with NetId {targetNetId} moved to {targetCell}");
                    return;

                default:
                    DebugConsole.LogWarning($"[MoveToLocationToolSyncer] NetId {targetNetId} has no MoveToLocationMonitor or Movable; move to {targetCell} dropped.");
                    return;
            }
        }

        public static MoveToLocationToolSyncer Instance { get; private set; }

        public override void OnSpawn()
        {
            NetId = nameof(MoveToLocationToolSyncer).GetHashCode();
            InterestGroup = -1;
            base.OnSpawn();
            Instance = this;
        }

        public override void OnCleanUp()
        {
            if (Instance == this)
                Instance = null;
            base.OnCleanUp();
        }

        public static void RegisterNetId(GameObject parent = null) {
            var root = parent == null ? Game.Instance.gameObject : parent;
            if (Instance == null)
            {
                DebugConsole.LogWarning("[MoveToLocationToolSyncer] Initializing MoveToLocationToolSyncer instance.");
                var syncerRoot = new GameObject("MoveToLocationToolSyncer");
                syncerRoot.transform.SetParent(root.transform);
                Instance = syncerRoot.AddComponent<MoveToLocationToolSyncer>();
            }

            Instance.NetId = nameof(MoveToLocationToolSyncer).GetHashCode();
        }

        public static void RequestMoveToLocationHost(int targetNetId, int targetCell)
        {
            var syncer = Instance;
            if (syncer == null)
            {
                DebugConsole.LogWarning($"[MoveToLocationToolSyncer] Cannot send move request, syncer missing. IsHostInSession={MultiplayerSession.IsHostInSession}");
                return;
            }

            try
            {
                // Name is historical: CmdHostMoveToLocation is the command a client sends.
                // The host applies the move, then broadcasts it back to every client.
                syncer.CallCommand(nameof(CmdHostMoveToLocation), targetNetId, targetCell);
            }
            catch (System.Exception ex)
            {
                DebugConsole.LogWarning($"[MoveToLocationToolSyncer] Failed to request moving NetId {targetNetId} to {targetCell}. Error: {ex}");
            }
        }

        public static void BroadcastMoveToLocation(int targetNetId, int targetCell)
        {
            var syncer = Instance;
            if (syncer == null)
            {
                DebugConsole.LogWarning($"[MoveToLocationToolSyncer] Cannot broadcast move, syncer missing. IsHostInSession={MultiplayerSession.IsHostInSession}");
                return;
            }

            try
            {
                // Name is historical: CmdClientMoveToLocation is invoked locally by the host and
                // only broadcasts. The host applies its own move through SetMoveToLocation itself.
                syncer.CallCommand(nameof(CmdClientMoveToLocation), targetNetId, targetCell);
            }
            catch (System.Exception ex)
            {
                DebugConsole.LogWarning($"[MoveToLocationToolSyncer] Failed to broadcast moving NetId {targetNetId} to {targetCell}. Error: {ex}");
            }
        }

        [Command]
        private void CmdClientMoveToLocation(int targetNetId, int targetCell)
        {
            CallClientRpc(nameof(RpcMoveToLocation), targetNetId, targetCell);
        }

        [Command]
        private void CmdHostMoveToLocation(int targetNetId, int targetCell)
        {
            MoveToLocation(targetNetId, targetCell);
            CallClientRpc(nameof(RpcMoveToLocation), targetNetId, targetCell);
        }

        [ClientRpc]
        private void RpcMoveToLocation(int targetNetId, int targetCell)
        {
            MoveToLocation(targetNetId, targetCell);
        }
    }
}
