using KSerialization;
using ONI_Together.Misc;
using ONI_Together.Patches;
using ONI_Together.UI;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
    [SkipSaveFileSerialization]
    [FixedInterestGroup]
    public class GameSpeedSyncer : NetworkBehaviour
    {
        public enum SpeedState
        {
            Paused = -1,
            Normal = 0,
            Double = 1,
            Triple = 2
        }

        public static GameSpeedSyncer? Instance { get; private set; }

        private SpeedState _currentState;
        private float _lastForceSyncTime;
        private int _lastPlayerCount;
        private const float FORCE_SYNC_INTERVAL = 2f;
        
        private string _pausedBy = string.Empty;

        public override void OnSpawn()
        {
            // Set NetId and InterestGroup BEFORE base.OnSpawn() so OxySyncManager registers
            // this behaviour under the deterministic SpeedControlScreen NetId instead of 0.
            NetId = nameof(SpeedControlScreen).GetHashCode();
            InterestGroup = -1;
            base.OnSpawn();
            Instance = this;

            if (SpeedControlScreen.Instance != null)
            {
                _currentState = SpeedControlScreen.Instance.IsPaused
                    ? SpeedState.Paused
                    : (SpeedState)SpeedControlScreen.Instance.GetSpeed();
            }
        }

        public override void OnCleanUp()
        {
            UIBanner.HideBanner();
            if (Instance == this)
                Instance = null;
            base.OnCleanUp();
        }

        public void RequestSetSpeed(int speed)
        {
            string sender = Utils.GetPlayerDisplayName(MultiplayerSession.LocalUserID);
            CallCommand(nameof(CmdSetSpeed), speed, sender);
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
        private void CmdSetSpeed(int speed, string sender)
        {
            ApplyAndBroadcast((SpeedState)speed, sender);
        }

        private void ApplyAndBroadcast(SpeedState state, string sender)
        {
            SpeedControlScreen_SendSpeedPacketPatch.IsSyncing = true;
            try
            {
                if (SpeedControlScreen.Instance == null) return;

                if (state == SpeedState.Paused)
                {
                    if (!SpeedControlScreen.Instance.IsPaused)
                        SpeedControlScreen.Instance.TogglePause();
                }
                else
                {
                    if (SpeedControlScreen.Instance.IsPaused)
                        SpeedControlScreen.Instance.TogglePause();

                    SpeedControlScreen.Instance.SetSpeed((int)state);
                }

                _pausedBy = state == SpeedState.Paused && SpeedControlScreen.Instance.IsPaused
                    ? sender ?? string.Empty
                    : string.Empty;
                _currentState = state;
                CallClientRpc(nameof(RpcApplySpeed), (int)state, _pausedBy);
            }
            finally
            {
                SpeedControlScreen_SendSpeedPacketPatch.IsSyncing = false;
            }
        }

        // Priority lane: a pause or speed change that queues behind the world stream reaches
        // the client minutes late, and the client keeps simulating while the host stands still.
        [ClientRpc(SendMode = (int)PacketSendMode.ReliableImmediatePriority, IncludeHost = true)]
        private void RpcApplySpeed(int state, string sender)
        {
            SpeedControlScreen_SendSpeedPacketPatch.IsSyncing = true;
            try
            {
                var speedState = (SpeedState)state;
                if (SpeedControlScreen.Instance == null) return;

                if (speedState == SpeedState.Paused)
                {
                    if (!SpeedControlScreen.Instance.IsPaused)
                        SpeedControlScreen.Instance.TogglePause();
                }
                else
                {
                    if (SpeedControlScreen.Instance.IsPaused)
                        SpeedControlScreen.Instance.TogglePause();
                    SpeedControlScreen.Instance.SetSpeed((int)speedState);
                }

                _currentState = speedState;
                _pausedBy = speedState == SpeedState.Paused
                    ? sender ?? string.Empty
                    : string.Empty;

                if (string.IsNullOrEmpty(_pausedBy))
                    UIBanner.HideBanner();
                else
                    UIBanner.ShowBanner(string.Format(STRINGS.UI.MP_HUD.PAUSED_BY, _pausedBy));
            }
            finally
            {
                SpeedControlScreen_SendSpeedPacketPatch.IsSyncing = false;
            }
        }

        private void Update()
        {
            if (!isServer) return;

            int playerCount = MultiplayerSession.ConnectedPlayers.Count;
            bool playerJoined = playerCount > _lastPlayerCount;
            _lastPlayerCount = playerCount;

            if (playerJoined || Time.unscaledTime - _lastForceSyncTime >= FORCE_SYNC_INTERVAL)
            {
                _lastForceSyncTime = Time.unscaledTime;
                if (SpeedControlScreen.Instance != null)
                {
                    _currentState = SpeedControlScreen.Instance.IsPaused
                        ? SpeedState.Paused
                        : (SpeedState)SpeedControlScreen.Instance.GetSpeed();
                }
                CallClientRpc(nameof(RpcApplySpeed), (int)_currentState, _pausedBy);
            }
        }
    }
}
