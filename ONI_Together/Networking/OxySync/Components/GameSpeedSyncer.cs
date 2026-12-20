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

        internal static bool IsAtSpeedState(bool isPaused, int currentSpeed, SpeedState state)
        {
            return state == SpeedState.Paused
                ? isPaused
                : !isPaused && currentSpeed == (int)state;
        }

        private static void ApplySpeedState(SpeedState state)
        {
            var screen = SpeedControlScreen.Instance;
            if (screen == null)
                return;
            if (IsAtSpeedState(screen.IsPaused, screen.GetSpeed(), state))
                return;

            bool wasSyncing = SpeedControlScreen_SendSpeedPacketPatch.IsSyncing;
            SpeedControlScreen_SendSpeedPacketPatch.IsSyncing = true;
            try
            {
                if (state == SpeedState.Paused)
                {
                    if (!screen.IsPaused)
                        screen.TogglePause();
                }
                else
                {
                    if (screen.IsPaused)
                        screen.TogglePause();

                    screen.SetSpeed((int)state);
                }
            }
            finally
            {
                SpeedControlScreen_SendSpeedPacketPatch.IsSyncing = wasSyncing;
            }
        }

        private void ApplyAndBroadcast(SpeedState state, string sender)
        {
            if (SpeedControlScreen.Instance == null) return;

            ApplySpeedState(state);

            _pausedBy = state == SpeedState.Paused && SpeedControlScreen.Instance.IsPaused
                ? sender ?? string.Empty
                : string.Empty;
            _currentState = state;
            CallClientRpc(nameof(RpcApplySpeed), (int)state, _pausedBy);
        }

        // Priority lane: a pause or speed change that queues behind the world stream reaches
        // the client minutes late, and the client keeps simulating while the host stands still.
        [ClientRpc(SendMode = (int)PacketSendMode.ReliableImmediatePriority, IncludeHost = true)]
        private void RpcApplySpeed(int state, string sender)
        {
            var speedState = (SpeedState)state;
            if (SpeedControlScreen.Instance == null) return;

            ApplySpeedState(speedState);

            _currentState = speedState;
            _pausedBy = speedState == SpeedState.Paused
                ? sender ?? string.Empty
                : string.Empty;

            if (string.IsNullOrEmpty(_pausedBy))
                UIBanner.HideBanner();
            else
                UIBanner.ShowBanner(string.Format(STRINGS.UI.MP_HUD.PAUSED_BY, _pausedBy));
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
