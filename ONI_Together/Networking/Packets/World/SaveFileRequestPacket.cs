using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Transfer;
using ONI_Together.Networking.Transport.External;
using ONI_Together.Networking.Transport.Lan;
using ONI_Together.Networking.Transport.Steamworks;
using Steamworks;
using System;
using System.Collections;
using System.IO;
using Shared.Profiling;
using ONI_Together.Menus;

namespace ONI_Together.Networking.Packets.World
{
	public class SaveFileRequestPacket : IPacket, IPriorityPacket, IAllowedWithoutWorldPacket
	{
		public ulong Requester;

		public const float SAVE_DATA_SEND_DELAY = 0.05f;

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();

			writer.Write(Requester);
		}

		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();

			Requester = reader.ReadUInt64();
		}

		public void OnDispatched()
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.IsHost)
				return;

			DebugConsole.Log($"[Packets/SaveFileRequest] Received request from {Requester}");
			SpeedControlScreen.Instance?.Pause(false);
			MultiplayerOverlay.Show(STRINGS.UI.MP_OVERLAY.HOST.SEND_SAVE_FILE);
			SendSaveFile(Requester);
		}

		public static void SendSaveFile(ulong requester)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.IsHost)
				return;

			if (MultiplayerSession.ConnectedPlayers.TryGetValue(requester, out var player))
			{
				ReadyManager.SetPlayerReadyState(player, Networking.States.ClientReadyState.Loading);
				NetworkConfig.TransportServer?.MarkClientLoading(requester, player.PlayerName);
			}

			SaveFileTransferManager.BeginTransfer(requester);
			try
			{
				string name = SaveHelper.WorldName;
				byte[] data = SaveHelper.GetWorldSave();
				string fileName = name + ".sav";

				// The active transport decides whether it offers a direct TCP save
				// path by returning a valid GetFileTransferPort(). Otherwise the save
				// uses the normal chunked packet path.
				if (TrySendViaTcp(requester, fileName, data))
				{
					return;
				}

				CoroutineRunner.RunOne(StreamChunks(data, fileName, requester));
			}
			catch (Exception ex)
			{
				SaveFileTransferManager.EndTransfer(requester);
				DebugConsole.LogError($"[SaveFileRequest] Failed to send save file: {ex}");
			}
		}

		public static void SendSaveFileViaUdp(ulong requester)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.IsHost)
				return;

			SaveFileTransferManager.BeginTransfer(requester);
			try
			{
				string name = SaveHelper.WorldName;
				byte[] data = SaveHelper.GetWorldSave();
				string fileName = name + ".sav";

				DebugConsole.Log($"[SaveFileRequest] Starting UDP fallback transfer for '{fileName}' to {requester}");
				CoroutineRunner.RunOne(StreamChunks(data, fileName, requester));
			}
			catch (Exception ex)
			{
				SaveFileTransferManager.EndTransfer(requester);
				DebugConsole.LogError($"[SaveFileRequest] Failed to send save file via UDP fallback: {ex}");
			}
		}

        public static void SendSaveFileToAll()
        {
	        using var _ = Profiler.Scope();

            if (!MultiplayerSession.IsHost)
                return;

            foreach(var player in MultiplayerSession.ConnectedPlayers)
			{
				if (player.Key != MultiplayerSession.HostUserID) {
                    SendSaveFile(player.Key);
                }
            }
        }


        private static TcpFileTransferServer GetTcpTransferServer()
        {
            switch (NetworkConfig.TransportServer)
            {
                case LiteNetLibServer lanServer:
                    return lanServer.TcpTransfer;
                case ExternalTransportServer externalServer:
                    return externalServer.TcpTransfer;
                default:
                    return null;
            }
        }

        private static bool TrySendViaTcp(ulong requester, string fileName, byte[] data)
        {
            using var _ = Profiler.Scope();

            TcpFileTransferServer server = GetTcpTransferServer();
            if (server == null || server.Port <= 0)
                return false;

            string token = server.QueueTransfer(requester, fileName, data);
            var startPacket = new TcpTransferStartPacket
            {
                TcpPort = server.Port,
                FileName = fileName,
                FileSize = data.Length,
                ClientId = requester,
                Token = token
            };

            if (!PacketSender.SendToPlayer(requester, startPacket))
            {
                server.CancelTransfer(requester);
                DebugConsole.LogWarning(
                    $"[SaveFileRequest] Could not send TCP start packet to {requester}. Falling back to packets.");
                return false;
            }

            DebugConsole.Log(
                $"[SaveFileRequest] Initiated TCP transfer for '{fileName}' to {requester} on port {server.Port}.");
            return true;
        }


        private static IEnumerator StreamChunks(byte[] data, string fileName, ulong steamID)
		{
			using var _ = Profiler.Scope();

			int chunkSize = SaveHelper.SAVEFILE_CHUNKSIZE_KB * 1024;
			int totalChunks = (int)Math.Ceiling((double)data.Length / chunkSize);

			// Optimization: Send multiple chunks per frame up to a bounded in-flight window.
			// 2 chunks * 256KB = 512KB per frame. At 60FPS -> ~30MB/s theoretical max.
			const int maxInFlightChunks = 8;
			int chunksPerFrame = 2;
			int chunksSentThisFrame = 0;

			DebugConsole.Log($"[SaveFileRequest] Starting SECURE transfer of '{fileName}' ({Utils.FormatBytes(data.Length)}) to {steamID} in {totalChunks} chunks.");

			// SUA IDEIA: Registra transferência no manager para rastrear ACKs
			string transferId = fileName.Replace(" ", "_").Replace(".sav", "");
			SaveFileTransferManager.StartTransfer(steamID, transferId, fileName, data, chunkSize);

			for (int offset = 0; offset < data.Length; /* increments manually */)
			{
				while (SaveFileTransferManager.GetUnackedChunkCount(steamID, transferId) >= maxInFlightChunks)
				{
					if (!SaveFileTransferManager.HasTransfer(steamID, transferId))
					{
						DebugConsole.LogWarning($"[SaveFileRequest] Transfer {transferId} to {steamID} ended before all chunks were sent");
						yield break;
					}
					chunksSentThisFrame = 0;
					yield return null;
				}

				int size = Math.Min(chunkSize, data.Length - offset);
				byte[] chunk = new byte[size];
				Buffer.BlockCopy(data, offset, chunk, 0, size);

				var chunkPacket = new SaveFileChunkPacket
				{
					FileName = fileName,
					Offset = offset,
					TotalSize = data.Length,
					Chunk = chunk
				};

				// Wrap in secure transfer packet for integrity validation
				var securePacket = new SecureTransferPacket
				{
					SequenceNumber = offset / chunkSize,  // Calculate chunk index from offset
					TransferId = fileName.Replace(" ", "_").Replace(".sav", ""),
					PayloadBytes = SecureTransferPacket.SerializeSaveFileChunk(chunkPacket)
				};

				bool success = PacketSender.SendToPlayer(steamID, securePacket);

				if (success)
				{
					// SUA IDEIA: Marca chunk como enviado no sistema ACK
					int chunkIndex = offset / chunkSize;
					SaveFileTransferManager.MarkChunkSent(steamID, transferId, chunkIndex);

					offset += chunkSize; // Only advance if sent successfully
					chunksSentThisFrame++;
					if (chunksSentThisFrame >= chunksPerFrame)
					{
						chunksSentThisFrame = 0;
						yield return null; // Wait for next frame
					}
				}
				else
				{
					// Backpressure: Failed to send (buffer likely full). Wait and retry same offset.
					//DebugConsole.LogWarning($"[SaveFileRequest] Buffer full/Send failed. Retrying...");
					chunksSentThisFrame = 0;
					yield return null;
				}
			}

			DebugConsole.Log($"[SaveFileRequest] SECURE transfer complete. Sent {totalChunks} chunks to {steamID}. Client will validate integrity.");
		}

    }
}
