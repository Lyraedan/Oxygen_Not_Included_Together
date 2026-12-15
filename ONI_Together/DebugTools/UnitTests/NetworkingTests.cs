using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Networking.Transport.External;
using ONI_Together.Networking.Transport.Lan;

namespace ONI_Together.DebugTools.UnitTests
{
    public static class NetworkingTests
    {
        [UnitTest(name: "Server is running", category: "Networking")]
        public static UnitTestResult ServerStarts()
        {
            if (NetworkConfig.TransportServer == null)
                return UnitTestResult.Fail("TransportServer is null");

            if (!MultiplayerSession.IsHost && !MultiplayerSession.IsClient)
                return UnitTestResult.Fail("Server not running yet");

            return UnitTestResult.Pass("Server is running");
        }

        [UnitTest(name: "Using Steamworks Transport", category: "Networking")]
        public static UnitTestResult IsSteamTransport()
        {
            if (NetworkConfig.transport != NetworkConfig.NetworkTransport.STEAMWORKS)
                return UnitTestResult.Fail("Transport is not Steamworks");
            return UnitTestResult.Pass("Transport is Steamworks");
        }

        [UnitTest(name: "Using LiteNetLib Transport", category: "Networking")]
        public static UnitTestResult IsLiteNetLibTransport()
        {
            if (NetworkConfig.transport != NetworkConfig.NetworkTransport.LITENETLIB)
                return UnitTestResult.Fail("Transport is not LiteNetLib");
            return UnitTestResult.Pass("Transport is LiteNetLib");
        }

        [UnitTest(name: "Rich presence party sizes are valid", category: "Networking")]
        public static UnitTestResult RichPresencePartySizesAreValid()
        {
            NetworkConfig.GetPartySizes(out int current, out int max);

            if (current < 1)
                return UnitTestResult.Fail($"Current party size is {current}; expected at least 1");

            if (max < current)
                return UnitTestResult.Fail($"Party max {max} is smaller than current size {current}");

            return UnitTestResult.Pass($"Party size {current}/{max} is valid");
        }

        [UnitTest(name: "Check for duplicate network identities", category: "Networking")]
        public static UnitTestResult CheckForDuplicateNetworkIdentities()
        {
            var identities = NetworkIdentityRegistry.AllIdentities;
            foreach(var identity in identities)
            {
                int id = identity.NetId;
                var matches = identities.Where(x => x.NetId == id).ToList();
                if (matches.Count > 1)
                    return UnitTestResult.Fail($"NetId {identity.NetId} has {matches.Count} identities");
            }
            return UnitTestResult.Pass("No duplicate network identities found");
        }

        [UnitTest(name: "TCP file transfer server ready (host)", category: "Networking")]
        public static UnitTestResult TcpTransferServerReady()
        {
            if (!MultiplayerSession.IsHost)
                return UnitTestResult.Fail("Not host, TCP transfer server only runs on the host");

            switch (NetworkConfig.TransportServer)
            {
                case LiteNetLibServer lanServer:
                    if (lanServer.TcpTransfer == null)
                        return UnitTestResult.Fail("LiteNetLib TcpTransfer is null (listener failed to start, UDP fallback in use)");
                    return UnitTestResult.Pass($"LiteNetLib TcpFileTransferServer running on port {lanServer.TcpTransfer.Port}");

                case ExternalTransportServer externalServer:
                    if (externalServer.Provider == null || !externalServer.Provider.SupportsFileTransfer)
                        return UnitTestResult.Pass("Custom transport does not advertise TCP file transfer; packet transfer is expected");

                    if (externalServer.TcpTransfer == null)
                        return UnitTestResult.Fail("Custom transport advertises TCP file transfer but its listener failed to start");

                    return UnitTestResult.Pass(
                        $"{externalServer.Provider.Id} TcpFileTransferServer running on port {externalServer.TcpTransfer.Port}");

                default:
                    return UnitTestResult.Pass("Active transport does not use a direct TCP save path");
            }
        }

        [UnitTest(name: "UDP save-transfer fallback pipeline registered", category: "Networking")]
        public static UnitTestResult UdpFallbackAvailable()
        {
            if (!PacketRegistry.HasRegisteredPacket(typeof(SaveFileRequestPacket)))
                return UnitTestResult.Fail("SaveFileRequestPacket not registered");

            if (!PacketRegistry.HasRegisteredPacket(typeof(SaveFileChunkPacket)))
                return UnitTestResult.Fail("SaveFileChunkPacket not registered");

            return UnitTestResult.Pass("Save-transfer UDP fallback packets are registered");
        }

        [UnitTest(name: "TCP transfer start packet roundtrip", category: "Networking")]
        public static UnitTestResult TcpTransferStartPacketRoundtrip()
        {
            var original = new TcpTransferStartPacket
            {
                TcpPort = 7778,
                FileName = "Colony.sav",
                FileSize = 123456,
                ClientId = 42,
                Token = "0123456789abcdef0123456789abcdef"
            };

            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
                original.Serialize(writer);

            stream.Position = 0;

            var copy = new TcpTransferStartPacket();
            using (var reader = new BinaryReader(stream, Encoding.UTF8, true))
                copy.Deserialize(reader);

            if (copy.TcpPort != original.TcpPort
                || copy.FileName != original.FileName
                || copy.FileSize != original.FileSize
                || copy.ClientId != original.ClientId
                || copy.Token != original.Token)
                return UnitTestResult.Fail("TcpTransferStartPacket did not roundtrip");

            return UnitTestResult.Pass("TCP transfer start packet and token roundtrip");
        }

        [UnitTest(name: "Auto chunking: split and reassemble roundtrip", category: "Networking")]
        public static UnitTestResult AutoChunkingWorks()
        {
            const int payloadSize = 2500;
            const int chunkSize = 900;

            byte[] payload = new byte[payloadSize];
            var rnd = new Random(42);
            rnd.NextBytes(payload);

            int totalChunks = (payloadSize + chunkSize - 1) / chunkSize;
            int sequence = ChunkedPacket.GetNextSequenceId();

            var roundtripped = new List<byte[]>(totalChunks);
            for (int i = 0; i < totalChunks; i++)
            {
                int offset = i * chunkSize;
                int length = Math.Min(chunkSize, payloadSize - offset);
                byte[] slice = new byte[length];
                Array.Copy(payload, offset, slice, 0, length);

                var chunk = new ChunkedPacket
                {
                    SequenceId = sequence,
                    ChunkIndex = i,
                    TotalChunks = totalChunks,
                    ChunkData = slice
                };

                using var ms = new MemoryStream();
                using (var w = new BinaryWriter(ms, Encoding.UTF8, true))
                    chunk.Serialize(w);
                ms.Position = 0;
                var copy = new ChunkedPacket();
                using (var r = new BinaryReader(ms, Encoding.UTF8, true))
                    copy.Deserialize(r);

                if (copy.SequenceId != sequence || copy.ChunkIndex != i || copy.TotalChunks != totalChunks)
                    return UnitTestResult.Fail($"Chunk {i} header did not roundtrip");

                if (copy.ChunkData.Length != length)
                    return UnitTestResult.Fail($"Chunk {i} data length mismatch: got {copy.ChunkData.Length}, expected {length}");

                roundtripped.Add(copy.ChunkData);
            }

            byte[] reassembled = new byte[payloadSize];
            int writeOffset = 0;
            foreach (var part in roundtripped)
            {
                Array.Copy(part, 0, reassembled, writeOffset, part.Length);
                writeOffset += part.Length;
            }

            if (writeOffset != payloadSize)
                return UnitTestResult.Fail($"Reassembled size {writeOffset} != original {payloadSize}");

            for (int i = 0; i < payloadSize; i++)
            {
                if (reassembled[i] != payload[i])
                    return UnitTestResult.Fail($"Reassembled byte {i} differs from original");
            }

            return UnitTestResult.Pass($"Chunked {payloadSize} bytes into {totalChunks} chunks and reassembled byte-identical");
        }

        [UnitTest(name: "All expected clients connected", category: "Networking")]
        public static UnitTestResult AllClientsConnected()
        {
            if (!MultiplayerSession.InActiveSession)
                return UnitTestResult.Fail("Not in a multiplayer session");

            var transportClients = NetworkConfig.GetConnectedClients();
            if (transportClients.Count == 0)
                return UnitTestResult.Fail("Transport reports zero connected clients");

            int sessionCount = MultiplayerSession.ConnectedPlayers.Count;
            if (sessionCount != transportClients.Count)
                return UnitTestResult.Fail($"Session has {sessionCount} players but transport reports {transportClients.Count}");

            foreach (var clientId in transportClients)
            {
                if (!MultiplayerSession.ConnectedPlayers.ContainsKey(clientId))
                    return UnitTestResult.Fail($"Transport client {clientId} is missing from ConnectedPlayers");
            }

            return UnitTestResult.Pass($"{transportClients.Count} clients connected and tracked in session");
        }

        [UnitTest(name: "Packet routing: host never sends to itself", category: "Networking")]
        public static UnitTestResult PacketRouting()
        {
            if (!MultiplayerSession.InActiveSession)
                return UnitTestResult.Fail("Not in a multiplayer session");

            if (!MultiplayerSession.HostUserID.IsValid())
                return UnitTestResult.Fail("HostUserID is not valid");

            if (MultiplayerSession.IsHost && MultiplayerSession.LocalUserID != MultiplayerSession.HostUserID)
                return UnitTestResult.Fail($"IsHost but LocalUserID {MultiplayerSession.LocalUserID} != HostUserID {MultiplayerSession.HostUserID}");

            foreach (var kvp in MultiplayerSession.ConnectedPlayers)
            {
                var player = kvp.Value;
                if (player == null)
                    return UnitTestResult.Fail($"Player {kvp.Key} entry is null");
                if (player.PlayerId != kvp.Key)
                    return UnitTestResult.Fail($"ConnectedPlayers key {kvp.Key} != PlayerId {player.PlayerId}");
            }

            if (MultiplayerSession.IsClient)
            {
                if (MultiplayerSession.ConnectedPlayers.ContainsKey(MultiplayerSession.LocalUserID))
                    return UnitTestResult.Fail("Client's own LocalUserID is listed in ConnectedPlayers (only host should be there)");
            }

            return UnitTestResult.Pass("Session routing state is consistent; host self-send guard can function");
        }

    }
}
