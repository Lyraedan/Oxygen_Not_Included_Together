using System;
using LiteNetLib;

namespace ONI_Together_DedicatedServer.ONI
{
    public class Player
    {
        public NetPeer Connection { get; private set; }
        public bool IsMaster { get; private set; }
        public ulong ClientID { get; private set; }
        public int Score { get; init; }
        public string Name { get; init; } = string.Empty;

        // The host sends the world to everyone, below this a fast PC does not help
        internal const double GoodUpload = 1024 * 1024;

        // Bytes per second, 0 = not measured yet
        public double Upload { get; set; }

        public double Rank => Score * Quality(PingMs, Connection?.Statistics.PacketLossPercent ?? 0, Upload);

        internal static double Quality(int pingMs, long lossPercent, double upload) =>
            (pingMs > 300 ? 0.4 : pingMs > 150 ? 0.7 : 1.0)
            * (lossPercent >= 10 ? 0.4 : lossPercent >= 3 ? 0.7 : 1.0)
            * (upload <= 0 ? 1.0 : Math.Clamp(upload / GoodUpload, 0.1, 1.0));
        public DateTime ConnectedAtUtc { get; }

        /// <summary>
        /// Round-trip time in milliseconds (LiteNetLib exposes one-way Ping).
        /// </summary>
        public int PingMs => Connection != null ? Connection.Ping * 2 : -1;

        public Player(NetPeer conn, bool isMaster, ulong clientId)
        {
            Connection = conn;
            ClientID = clientId;
            ConnectedAtUtc = DateTime.UtcNow;
            UpdateMasterState(isMaster);
        }

        public void UpdateMasterState(bool state)
        {
            IsMaster = state;
        }
    }
}
