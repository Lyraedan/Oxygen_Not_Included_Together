using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using ONI_Together.DebugTools;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Profiling;
using ONI_Together.Networking.States;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.UI;
using Steamworks;

namespace ONI_Together.Networking.Transport.Steam
{
    public class SteamworksServer : TransportServer
    {
        public static HSteamListenSocket ListenSocket { get; private set; }
        public static HSteamNetPollGroup PollGroup { get; private set; }
        private static Callback<SteamNetConnectionStatusChangedCallback_t> _connectionStatusChangedCallback;

        public override ulong LocalPlayerId => SteamUser.GetSteamID().m_SteamID;

        public override IReadOnlyList<ulong> GetConnectedPlayerIds()
        {
            var result = new List<ulong>(MultiplayerSession.ConnectedPlayers.Keys);
            ulong hostId = LocalPlayerId;
            if (hostId != 0 && !result.Contains(hostId))
                result.Add(hostId);
            return result;
        }

        // Bandwidth tracking via per-connection GetConnectionRealTimeStatus
        private float _srvInBw, _srvOutBw;
        private int _srvInPps, _srvOutPps;
        private float _lastBwUpdateTime = -1f;
        private const float BW_UPDATE_INTERVAL = 0.25f;
        private static IntPtr[] _receiveBuffer = new IntPtr[256];
        private const int MAX_MESSAGES_PER_POLL_TICK = 512;
        private const double MAX_POLL_MS_PER_TICK = 6.0;
        private const int STEAM_SEND_BUFFER_BYTES = 4 * 1024 * 1024;
        private const int STEAM_SEND_RATE_MIN = 512 * 1024;
        private const int STEAM_SEND_RATE_MAX = 4 * 1024 * 1024;

        public override void Prepare()
        {
            using var _ = Profiler.Scope();

            if (!SteamManager.Initialized)
            {
                OnError.Invoke();
                DebugConsole.LogError("[GameServer] SteamManager not initialized! Cannot start listen server.");
                return;
            }
        }

        public override void Start()
        {
            using var _ = Profiler.Scope();

            OxySyncChat.AddSystemMessage(string.Format(STRINGS.UI.MP_CHATWINDOW.CHAT_SERVER_STARTED, "Steam"));

            // Create listen socket for P2P
            var options = new SteamNetworkingConfigValue_t[5];
            options[0].m_eValue = ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_TimeoutInitial;
            options[0].m_eDataType = ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32;
            options[0].m_val.m_int32 = Configuration.Instance.Host.TimeoutSeconds * 1000;

            options[1].m_eValue = ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_TimeoutConnected;
            options[1].m_eDataType = ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32;
            options[1].m_val.m_int32 = Configuration.Instance.Host.TimeoutSeconds * 1000;

            options[2].m_eValue = ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_SendBufferSize;
            options[2].m_eDataType = ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32;
            options[2].m_val.m_int32 = STEAM_SEND_BUFFER_BYTES;

            options[3].m_eValue = ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_SendRateMin;
            options[3].m_eDataType = ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32;
            options[3].m_val.m_int32 = STEAM_SEND_RATE_MIN;

            options[4].m_eValue = ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_SendRateMax;
            options[4].m_eDataType = ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32;
            options[4].m_val.m_int32 = STEAM_SEND_RATE_MAX;

            ListenSocket = SteamNetworkingSockets.CreateListenSocketP2P(
                    0, // Virtual port
                    options.Length,
                    options
            );

            if (ListenSocket.m_HSteamListenSocket == 0)
            {
                OnError.Invoke();
                DebugConsole.LogError("[GameServer] Failed to create ListenSocket!");
                return;
            }

            PollGroup = SteamNetworkingSockets.CreatePollGroup();

            if (PollGroup.m_HSteamNetPollGroup == 0)
            {
                OnError.Invoke();
                DebugConsole.LogError("[GameServer] Failed to create PollGroup!");
                SteamNetworkingSockets.CloseListenSocket(ListenSocket);
                return;
            }

            _connectionStatusChangedCallback = Callback<SteamNetConnectionStatusChangedCallback_t>.Create(OnConnectionStatusChanged);

            MultiplayerSession.InActiveSession = true;
        }

        public override void Stop()
        {
            using var _ = Profiler.Scope();

            OxySyncChat.AddSystemMessage(string.Format(STRINGS.UI.MP_CHATWINDOW.CHAT_SERVER_STOPPED, "Steam"));

            if (PollGroup.m_HSteamNetPollGroup != 0)
                SteamNetworkingSockets.DestroyPollGroup(PollGroup);

            if (ListenSocket.m_HSteamListenSocket != 0)
                SteamNetworkingSockets.CloseListenSocket(ListenSocket);

            MultiplayerSession.InActiveSession = false;
        }

        public override void CloseConnections()
        {
            using var _ = Profiler.Scope();

            // Close all client connections and clean up
            foreach (var player in MultiplayerSession.ConnectedPlayers.Values)
            {
                if (player.Connection != null)
                {
                    if (player.Connection is HSteamNetConnection)
                    {
                        var conn = (HSteamNetConnection) player.Connection;
                        SteamNetworkingSockets.CloseConnection(conn, 0, "Shutdown", false);
                    }
                    player.Connection = null;
                }
            }
        }

        public override void Update()
        {
            using var _ = Profiler.Scope();

            SteamAPI.RunCallbacks();
            SteamNetworkingSockets.RunCallbacks();
            float now = UnityEngine.Time.unscaledTime;
            if (now - _lastBwUpdateTime >= BW_UPDATE_INTERVAL)
            {
                _lastBwUpdateTime = now;
                UpdateServerBandwidth();
            }
        }

        private void UpdateServerBandwidth()
        {
            float totalIn = 0f, totalOut = 0f;
            float totalPpsIn = 0f, totalPpsOut = 0f;

            foreach (var kvp in MultiplayerSession.ConnectedPlayers)
            {
                if (kvp.Value.Connection is HSteamNetConnection conn)
                {
                    SteamNetConnectionRealTimeStatus_t status = default;
                    SteamNetConnectionRealTimeLaneStatus_t laneStatus = default;
                    var res = SteamNetworkingSockets.GetConnectionRealTimeStatus(conn, ref status, 0, ref laneStatus);
                    if (res == EResult.k_EResultOK)
                    {
                        totalIn += status.m_flInBytesPerSec;
                        totalOut += status.m_flOutBytesPerSec;
                        totalPpsIn += status.m_flInPacketsPerSec;
                        totalPpsOut += status.m_flOutPacketsPerSec;
                    }
                }
            }

            _srvInBw = totalIn;
            _srvOutBw = totalOut;
            _srvInPps = (int)totalPpsIn;
            _srvOutPps = (int)totalPpsOut;
        }

        public override float IncomingBandwidth => _srvInBw;
        public override float OutgoingBandwidth => _srvOutBw;
        public override int IncomingPps => _srvInPps;
        public override int OutgoingPps => _srvOutPps;

        public override void OnMessageRecieved()
        {
            using var _ = Profiler.Scope();

            var scope = Profiler.Scope();
            int totalBytes = 0;
            int totalMessages = 0;

            int configuredBatch = Configuration.Instance?.Host?.MaxMessagesPerPoll ?? 256;
            int batchSize = Math.Max(configuredBatch, 128);
            if (_receiveBuffer.Length < batchSize)
                _receiveBuffer = new IntPtr[batchSize];

            long startTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            double ticksToMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;

            while (totalMessages < MAX_MESSAGES_PER_POLL_TICK)
            {
                int remaining = MAX_MESSAGES_PER_POLL_TICK - totalMessages;
                int toReceive = Math.Min(batchSize, remaining);
                int msgCount = SteamNetworkingSockets.ReceiveMessagesOnPollGroup(PollGroup, _receiveBuffer, toReceive);
                if (msgCount <= 0)
                    break;

                for (int i = 0; i < msgCount; i++)
                {
                    var msg = Marshal.PtrToStructure<SteamNetworkingMessage_t>(_receiveBuffer[i]);
                    totalBytes += msg.m_cbSize;
                    byte[] bytes = new byte[msg.m_cbSize];
                    Marshal.Copy(msg.m_pData, bytes, 0, msg.m_cbSize);

                    try
                    {
                        PacketHandler.HandleIncoming(bytes);
                    }
                    catch (Exception ex)
                    {
                        DebugConsole.LogWarning($"[GameServer] Rejected invalid incoming packet: {ex}");
                    }

                    SteamNetworkingMessage_t.Release(_receiveBuffer[i]);
                }

                totalMessages += msgCount;

                if (msgCount < toReceive)
                    break;

                double elapsedMs = (System.Diagnostics.Stopwatch.GetTimestamp() - startTicks) * ticksToMs;
                if (elapsedMs >= MAX_POLL_MS_PER_TICK)
                    break;
            }

            scope.End(totalMessages, totalBytes);
        }

        private static void OnConnectionStatusChanged(SteamNetConnectionStatusChangedCallback_t data)
        {
            using var _ = Profiler.Scope();

            var conn = data.m_hConn;
            var clientId = data.m_info.m_identityRemote.GetSteamID();
            var state = data.m_info.m_eState;

            DebugConsole.Log($"[GameServer] OnConnectionStatusChanged: state={state} from {clientId}");

            switch (state)
            {
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting:
                    TryAcceptConnection(conn, clientId);
                    break;

                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected:
                    OnClientConnected(conn, clientId);
                    break;

                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer:
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally:
                    OnClientClosed(conn, clientId);
                    break;
            }
        }

        private static void TryAcceptConnection(HSteamNetConnection conn, CSteamID clientId)
        {
            using var _ = Profiler.Scope();

            // Get connection info to check actual state
            SteamNetConnectionInfo_t info = default;
            if (!SteamNetworkingSockets.GetConnectionInfo(conn, out info))
            {
                DebugConsole.LogWarning($"[GameServer] TryAcceptConnection: Could not get connection info for {clientId}");
            }
            else
            {
                DebugConsole.Log($"[GameServer] TryAcceptConnection: Connection state for {clientId} is {info.m_eState}");
            }

            // Only accept if in Connecting state
            if (info.m_eState != ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting)
            {
                DebugConsole.LogWarning($"[GameServer] TryAcceptConnection: Connection {clientId} is not in Connecting state (actual: {info.m_eState}), skipping accept");
                return;
            }

            var result = SteamNetworkingSockets.AcceptConnection(conn);
            if (result == EResult.k_EResultOK)
            {
                SteamNetworkingSockets.SetConnectionPollGroup(conn, PollGroup);
                DebugConsole.Log($"[GameServer] Connection accepted from {clientId}");
            }
            else
            {
                // k_EResultInvalidState means the connection has already transitioned away
                if (result == EResult.k_EResultInvalidState)
                {
                    DebugConsole.LogWarning($"[GameServer] AcceptConnection returned InvalidState for {clientId} - connection may have already been handled or closed");
                }
                else
                {
                    RejectConnection(conn, clientId, $"Accept failed ({result})");
                }
            }
        }

        private static void RejectConnection(HSteamNetConnection conn, CSteamID clientId, string reason)
        {
            using var _ = Profiler.Scope();

            DebugConsole.LogError($"[GameServer] Rejecting connection from {clientId}: {reason}", false);
            SteamNetworkingSockets.CloseConnection(conn, 0, reason, false);
        }

        private static void OnClientConnected(HSteamNetConnection conn, CSteamID clientId)
        {
            using var _ = Profiler.Scope();

            MultiplayerPlayer player;
            if (!MultiplayerSession.ConnectedPlayers.TryGetValue(clientId.m_SteamID, out player))
            {
                player = new MultiplayerPlayer(clientId.m_SteamID);
                MultiplayerSession.ConnectedPlayers.Add(clientId.m_SteamID, player);
                //MultiplayerSession.ConnectedPlayers[clientId] = player;
            }
            player.Connection = conn;

            DebugConsole.Log($"[GameServer] Connection to {clientId} fully established!");
            //SaveFileRequestPacket.SendSaveFile(clientId); // Old method
            //GoogleDriveUtils.UploadAndSendToClient(clientId); // Upload to googledrive and send to the client
        }

        private static void OnClientClosed(HSteamNetConnection conn, CSteamID clientId)
        {
            using var _ = Profiler.Scope();

            SteamNetworkingSockets.CloseConnection(conn, 0, null, false);
            SaveFileTransferManager.CancelTransfersForClient(clientId.m_SteamID);

            if (MultiplayerSession.ConnectedPlayers.TryGetValue(clientId.m_SteamID, out var playerToRemove))
            {
                playerToRemove.Connection = null;
            }

            DebugConsole.Log($"[GameServer] Connection closed for {clientId}");

            ReadyManager.RefreshReadyState();
            // Do I wanna auto shutdown here? I don't think so
            // if (MultiplayerSession.ConnectedPlayers.Count == 0)
            // {
            //     SetState(ServerState.Stopped);
            //     Shutdown
            // }
        }

        public override void KickClient(ulong clientId)
        {
            if (!MultiplayerSession.ConnectedPlayers.TryGetValue(clientId, out var player))
            {
                DebugConsole.LogWarning($"[GameServer] KickClient: Client {clientId} not found.");
                return;
            }

            if (player.Connection == null)
            {
                DebugConsole.LogWarning($"[GameServer] KickClient: Client {clientId} has no active connection.");
                return;
            }

            if (player.Connection is HSteamNetConnection conn)
            {
                DebugConsole.Log($"[GameServer] Kicking client {clientId}");

                SteamNetworkingSockets.CloseConnection(conn, 0, "Kicked by host", false);
                // The connection closed callback will handle cleanup
            }
            else
            {
                DebugConsole.LogError($"[GameServer] KickClient: Invalid connection type for {clientId}");
            }
        }
    }
}
