using ONI_Together.DebugTools;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.World;
using Steamworks;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Shared.Profiling;

namespace ONI_Together.Networking
{
    /// <summary>
    /// Manages transfers with ACK system
    /// Tracks sent chunks and received ACKs to detect losses and resend specific chunks
    /// </summary>
    public static class SaveFileTransferManager
    {
        private class ClientTransfer
        {
            public ulong ClientID;
            public string TransferId;
            public string FileName;
            public byte[] FileData;
            public int TotalChunks;
            public int ChunkSize;

            public bool[] ChunkSent;           // [true, true, false] - which were sent
            public bool[] ChunkAcked;          // [true, false, false] - which were confirmed
            public System.DateTime[] ChunkSentTime;   // When each chunk was sent

            public int HighestAckReceived = -1; // Last sequential ACK received
            public System.DateTime LastActivity = System.DateTime.Now;

            public ClientTransfer(ulong clientID, string transferId, string fileName, byte[] data, int chunkSize)
            {
                using var _ = Profiler.Scope();

                ClientID = clientID;
                TransferId = transferId;
                FileName = fileName;
                FileData = data;
                ChunkSize = chunkSize;
                TotalChunks = (int)Math.Ceiling((double)data.Length / chunkSize);

                ChunkSent = new bool[TotalChunks];
                ChunkAcked = new bool[TotalChunks];
                ChunkSentTime = new System.DateTime[TotalChunks];
            }
        }

        private const double LOST_CHUNK_TIMEOUT_SECONDS = 20.0;
        private const int LOST_CHUNK_SCAN_AHEAD = 16;

        private static readonly Dictionary<string, ClientTransfer> ActiveTransfers = new Dictionary<string, ClientTransfer>();
        private static readonly ConcurrentDictionary<ulong, byte> TransferringClients = new ConcurrentDictionary<ulong, byte>();

        public static bool HasActiveTransfers => !TransferringClients.IsEmpty;

        public static bool IsTransferActive(ulong clientID) => TransferringClients.ContainsKey(clientID);

        public static bool HasTransfer(ulong clientID, string transferId)
        {
            return ActiveTransfers.ContainsKey(GetTransferKey(clientID, transferId));
        }

        public static int GetUnackedChunkCount(ulong clientID, string transferId)
        {
            if (!ActiveTransfers.TryGetValue(GetTransferKey(clientID, transferId), out var transfer))
                return 0;

            int count = 0;
            for (int i = 0; i < transfer.TotalChunks; i++)
            {
                if (transfer.ChunkSent[i] && !transfer.ChunkAcked[i])
                    count++;
            }
            return count;
        }

        public static bool IsAllowedDuringTransfer(IPacket packet)
        {
            return packet is SecureTransferPacket
                || packet is SaveFileChunkPacket
                || packet is TcpTransferStartPacket;
        }

        public static bool BlocksOutbound(ulong clientID, IPacket packet)
        {
            return HasActiveTransfers
                && IsTransferActive(clientID)
                && !IsAllowedDuringTransfer(packet);
        }

        public static void BeginTransfer(ulong clientID)
        {
            if (!TransferringClients.TryAdd(clientID, 0))
                return;

            DebugConsole.Log($"[TransferManager] Outbound gate active for {clientID}");
            if (MultiplayerSession.ConnectedPlayers.TryGetValue(clientID, out var player) && player.Connection != null)
                PacketSender.DropPendingPacketsForConnection(player.Connection);
        }

        public static void EndTransfer(ulong clientID)
        {
            if (TransferringClients.TryRemove(clientID, out _))
                DebugConsole.Log($"[TransferManager] Outbound gate cleared for {clientID}");
        }

        public static void CancelTransfersForClient(ulong clientID)
        {
            EndTransfer(clientID);

            List<string> keys = null;
            foreach (var kvp in ActiveTransfers)
            {
                if (kvp.Value.ClientID == clientID)
                    (keys ??= new List<string>()).Add(kvp.Key);
            }
            if (keys == null)
                return;
            for (int i = 0; i < keys.Count; i++)
                ActiveTransfers.Remove(keys[i]);
        }

        public static void Clear()
        {
            ActiveTransfers.Clear();
            TransferringClients.Clear();
        }

        private static string GetTransferKey(ulong clientID, string transferId)
        {
            using var _ = Profiler.Scope();

            return $"{clientID}_{transferId}";
        }

        /// <summary>
        /// Register new transfer and track chunks
        /// </summary>
        public static void StartTransfer(ulong clientID, string transferId, string fileName, byte[] data, int chunkSize)
        {
            using var _ = Profiler.Scope();

            BeginTransfer(clientID);
            string key = GetTransferKey(clientID, transferId);
            var transfer = new ClientTransfer(clientID, transferId, fileName, data, chunkSize);
            ActiveTransfers[key] = transfer;

            DebugConsole.Log($"[TransferManager] Started transfer {transferId} to {clientID} - {transfer.TotalChunks} chunks");
        }

        /// <summary>
        /// Mark chunk as sent when server sends it
        /// </summary>
        public static void MarkChunkSent(ulong clientID, string transferId, int chunkIndex)
        {
            using var _ = Profiler.Scope();

            string key = GetTransferKey(clientID, transferId);
            if (ActiveTransfers.TryGetValue(key, out var transfer))
            {
                transfer.ChunkSent[chunkIndex] = true;
                transfer.ChunkSentTime[chunkIndex] = System.DateTime.Now;
                transfer.LastActivity = System.DateTime.Now;
            }
        }

        /// <summary>
        /// Process ACK received from client
        /// </summary>
        public static void HandleChunkAck(ulong clientID, string transferId, int chunkIndex)
        {
            using var _ = Profiler.Scope();

            string key = GetTransferKey(clientID, transferId);
            if (!ActiveTransfers.TryGetValue(key, out var transfer))
            {
                DebugConsole.LogWarning($"[TransferManager] Received ACK {chunkIndex} for unknown transfer {transferId} from {clientID}");
                return;
            }

            if (chunkIndex >= 0 && chunkIndex < transfer.TotalChunks)
            {
                transfer.ChunkAcked[chunkIndex] = true;
                transfer.LastActivity = System.DateTime.Now;

                // TCP-like ACK processing - tolerant to out-of-order ACKs
                DebugConsole.Log($"[TransferManager] ACK {chunkIndex} received (highest sequential before: {transfer.HighestAckReceived})");

                // Always tries to advance HighestAckReceived based on confirmed contiguous chunks
                while (transfer.HighestAckReceived + 1 < transfer.TotalChunks &&
                       transfer.ChunkAcked[transfer.HighestAckReceived + 1])
                {
                    transfer.HighestAckReceived++;
                }

                DebugConsole.Log($"[TransferManager] Updated highest sequential ACK: {transfer.HighestAckReceived}/{transfer.TotalChunks}");

                // Check if transfer is complete
                if (transfer.HighestAckReceived + 1 == transfer.TotalChunks)
                {
                    DebugConsole.Log($"[TransferManager] ✅ Transfer {transferId} to {clientID} COMPLETE - all chunks ACKed");
                    ActiveTransfers.Remove(key);
                    EndTransfer(clientID);
                }
            }
        }

        /// <summary>
        /// Detect lost chunks and resend only the necessary ones
        /// </summary>
        public static void CheckForLostChunks()
        {
            using var _ = Profiler.Scope();

            var now = System.DateTime.Now;

            foreach (var transfer in ActiveTransfers.Values.ToArray())
            {
                // Only flag chunks well beyond the transport queue window as lost. Reliable
                // transports will deliver queued chunks; a short timeout just creates duplicate
                // resends while the save is still draining through the send buffer.
                for (int i = 0; i <= Math.Min(transfer.HighestAckReceived + LOST_CHUNK_SCAN_AHEAD, transfer.TotalChunks - 1); i++)
                {
                    if (transfer.ChunkSent[i] && !transfer.ChunkAcked[i] &&
                        (now - transfer.ChunkSentTime[i]).TotalSeconds > LOST_CHUNK_TIMEOUT_SECONDS)
                    {
                        DebugConsole.LogWarning($"[TransferManager] Chunk {i} lost for {transfer.ClientID} - resending specific chunk");
                        ResendSpecificChunk(transfer, i);
                    }
                }

                // Remove old transfers
                if ((now - transfer.LastActivity).TotalMinutes > 2)
                {
                    DebugConsole.LogWarning($"[TransferManager] Transfer {transfer.TransferId} to {transfer.ClientID} timed out");
                    ActiveTransfers.Remove(GetTransferKey(transfer.ClientID, transfer.TransferId));
                    EndTransfer(transfer.ClientID);
                }
            }
        }

        /// <summary>
        /// Resend specific lost chunk
        /// </summary>
        private static void ResendSpecificChunk(ClientTransfer transfer, int chunkIndex)
        {
            using var _ = Profiler.Scope();

            try
            {
                int offset = chunkIndex * transfer.ChunkSize;
                int size = Math.Min(transfer.ChunkSize, transfer.FileData.Length - offset);
                byte[] chunkData = new byte[size];
                Buffer.BlockCopy(transfer.FileData, offset, chunkData, 0, size);

                var chunkPacket = new SaveFileChunkPacket
                {
                    FileName = transfer.FileName,
                    Offset = offset,
                    TotalSize = transfer.FileData.Length,
                    Chunk = chunkData
                };

                var securePacket = new SecureTransferPacket
                {
                    SequenceNumber = chunkIndex,
                    TransferId = transfer.TransferId,
                    PayloadBytes = SecureTransferPacket.SerializeSaveFileChunk(chunkPacket)
                };

                PacketSender.SendToPlayer(transfer.ClientID, securePacket);

                // Update send timestamp
                transfer.ChunkSentTime[chunkIndex] = System.DateTime.Now;
                transfer.LastActivity = System.DateTime.Now;

                DebugConsole.Log($"[TransferManager] Resent chunk {chunkIndex} to {transfer.ClientID}");
            }
            catch (Exception ex)
            {
                DebugConsole.LogError($"[TransferManager] Failed to resend chunk {chunkIndex}: {ex.Message}");
            }
        }
    }
}