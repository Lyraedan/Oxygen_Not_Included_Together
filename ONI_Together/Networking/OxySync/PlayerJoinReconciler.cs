using ONI_Together.Networking.States;
using UnityEngine;

namespace ONI_Together.Networking.OxySync
{
    internal readonly struct PlayerRosterSnapshot
    {
        public readonly int PlayerCount;
        public readonly int ReadyClientCount;
        public readonly int RemotePlayerCount;

        public PlayerRosterSnapshot(int playerCount, int readyClientCount, int remotePlayerCount)
        {
            PlayerCount = playerCount;
            ReadyClientCount = readyClientCount;
            RemotePlayerCount = remotePlayerCount;
        }

        public bool HasRemotePlayers => RemotePlayerCount > 0;
    }

    internal static class PlayerRosterCache
    {
        private static bool _hasCached;
        private static int _cachedFrame = -1;
        private static PlayerRosterSnapshot _cached;

        public static PlayerRosterSnapshot Current
        {
            get
            {
                int frame = Time.frameCount;
                if (!_hasCached || frame != _cachedFrame)
                {
                    _cached = Capture();
                    _cachedFrame = frame;
                    _hasCached = true;
                }
                return _cached;
            }
        }

        private static PlayerRosterSnapshot Capture()
        {
            int playerCount = 0;
            int readyClientCount = 0;
            int remotePlayerCount = 0;

            var players = MultiplayerSession.ConnectedPlayers;
            if (players != null)
            {
                foreach (var player in players.Values)
                {
                    if (player == null)
                        continue;

                    playerCount++;
                    if (player.PlayerId == MultiplayerSession.HostUserID)
                        continue;

                    remotePlayerCount++;
                    if (player.readyState == ClientReadyState.Ready)
                        readyClientCount++;
                }
            }

            return new PlayerRosterSnapshot(playerCount, readyClientCount, remotePlayerCount);
        }
    }

    internal struct PlayerJoinReconciler
    {
        private bool _hasBaseline;
        private int _lastPlayerCount;
        private int _lastReadyClientCount;
        private int _remotePlayerCount;

        public int RemotePlayerCount => _remotePlayerCount;
        public bool HasRemotePlayers => _remotePlayerCount > 0;

        public bool Poll()
        {
            return Poll(PlayerRosterCache.Current);
        }

        internal bool Poll(PlayerRosterSnapshot roster)
        {
            bool joined = _hasBaseline
                && (roster.PlayerCount > _lastPlayerCount
                    || roster.ReadyClientCount > _lastReadyClientCount);

            _hasBaseline = true;
            _lastPlayerCount = roster.PlayerCount;
            _lastReadyClientCount = roster.ReadyClientCount;
            _remotePlayerCount = roster.RemotePlayerCount;
            return joined;
        }

        public void Reset()
        {
            _hasBaseline = false;
            _lastPlayerCount = 0;
            _lastReadyClientCount = 0;
            _remotePlayerCount = 0;
        }
    }
}
