using Shared.OxySync;
using Shared.OxySync.Attributes;
using TUNING;

namespace ONI_Together.Networking.OxySync.Components
{
    [SkipSaveFileSerialization]
    [FixedInterestGroup]
    [SyncPriority(0)]
    public class ClusterTelescopeSyncer : NetworkBehaviour
    {
        public void SendRevealed(AxialI hex)
        {
            CallClientRpc(nameof(RpcRevealed), hex.r, hex.q);
        }

        // Runs the game's own reveal chain; it does nothing if the hex is already revealed.
        [ClientRpc]
        private void RpcRevealed(int r, int q)
        {
            var hex = new AxialI(r, q);
            if (!ClusterGrid.Instance.IsValidCell(hex))
                return;

            SaveGame.Instance.GetSMI<ClusterFogOfWarManager.Instance>().EarnRevealPointsForLocation(hex, ROCKETRY.CLUSTER_FOW.POINTS_TO_REVEAL);
        }
    }
}
