using System;
using System.Collections;
using System.IO;
using System.Linq;
using HarmonyLib;
using LiteNetLib;
using ONI_Together.DebugTools;
using ONI_Together.Menus;
using ONI_Together.Misc;
using ONI_Together.Misc.World;
using ONI_Together.Networking.States;
using ONI_Together.Networking.Transport.Lan;
using ONI_Together.Patches.ToolPatches;
using Shared;
using Shared.Networking.Dedicated;
using Shared.Profiling;
using UnityEngine;

using RejectText = ONI_Together.STRINGS.UI.MP_OVERLAY.CLIENT.RELAY.REJECT;

namespace ONI_Together.Networking.Transport.Relay
{
	public static class RelaySession
	{
		private const string HostedSaveSuffix = " (Dedicated)";

		private const int MaxSaveBytes = 512 * 1024 * 1024;
		private const float PlayersBackTimeout = 20f;

		private static readonly ulong InstanceToken = CreateInstanceToken();

		private static RelaySaveAssembler _download;
		private static RelaySaveAssembler _delivery;
		private static bool _preloaded;
		private static bool _keepWorld;
		private static bool _handedOver;
		private static bool _wasRunning;
		private static bool _waiting;

		public static bool WaitingForHost => _waiting;
		private static bool _waitingForPlayers;
		private static int _lastUploadFrame = -1;

		private const float CheckpointSeconds = 300f;
		private const float LeaveTimeoutSeconds = 5f;

		private static int _uploadsSent;
		private static int _uploadsStored;
		private static float _lastUpload;
		private static bool _leaving;
		private static bool _quitHooked;

		public static bool IsMaster { get; private set; }

		public static bool MustReloadWorld { get; private set; }
		public static bool IsHosting { get; private set; }

		public static ulong ServerSessionId { get; private set; }
		public static int ServerPlayers { get; private set; }
		public static int ServerMaxPlayers { get; private set; }
		public static bool OnDedicatedServer => ServerSessionId != 0;

		public static bool HostAfterLoad { get; private set; }

		internal static void ForgetPendingHost()
		{
			HostAfterLoad = _preloaded = false;
			RelayLoadingSignal.Stop();
		}

		public static bool Crashed { get; private set; }

		[HarmonyPatch(typeof(KCrashReporter), nameof(KCrashReporter.ShowDialog))]
		private static class KCrashReporter_ShowDialog_Patch
		{
			private static void Postfix(bool __result)
			{
				if (!__result || !IsHosting || !KCrashReporter.terminateOnError)
					return;

				Crashed = true;
				IsHosting = false;
				SendFrame(RelayProtocol.Signal(RelayFrameType.HostCrashed));
				LiteNetLibClient.Client?.TriggerUpdate();
			}
		}

		internal static void ForgetPreload() => _preloaded = false;

		private static ulong CreateInstanceToken()
		{
			byte[] bytes = Guid.NewGuid().ToByteArray();
			return BitConverter.ToUInt64(bytes, 0) | 1UL;
		}

		public static string DescribeRejection(RelayRejectCode code, string english, string[] args)
		{
			switch (code)
			{
				case RelayRejectCode.ServerFull: return RejectText.SERVER_FULL;
				case RelayRejectCode.HostLoading: return RejectText.HOST_LOADING;
				case RelayRejectCode.EnableSpacedOut: return RejectText.ENABLE_SPACED_OUT;
				case RelayRejectCode.NeedsSpacedOut: return RejectText.NEEDS_SPACED_OUT;
				case RelayRejectCode.DisableSpacedOut: return RejectText.DISABLE_SPACED_OUT;
				case RelayRejectCode.MissingDlc:
					string names = string.Join(", ", Array.ConvertAll(args ?? Array.Empty<string>(), DlcName));
					return string.Format(RejectText.MISSING_DLC, names);
				case RelayRejectCode.Mods:
					return string.Format(RejectText.MODS, string.Join("\n", args ?? Array.Empty<string>()));
				case RelayRejectCode.Kicked: return RejectText.KICKED;
				case RelayRejectCode.Restored: return RejectText.RESTORED;
				case RelayRejectCode.ServerStopped: return RejectText.SERVER_STOPPED;
				case RelayRejectCode.Version: return RejectText.VERSION;
				default:
					return english;
			}
		}

		private static string DlcName(string dlcId)
		{
			try
			{
				string name = DlcManager.GetDlcTitleNoFormatting(dlcId);
				return string.IsNullOrEmpty(name) ? dlcId : name;
			}
			catch (Exception)
			{
				return dlcId;
			}
		}

		public static byte[] BuildHello()
		{
			using var _ = Profiler.Scope();

			var hello = new RelayProtocol.Hello { InstanceToken = InstanceToken, Score = RelayBenchmark.Score, Name = Utils.GetLocalPlayerName() };
			hello.ActiveDlcIds.AddRange(DlcManager.GetActiveDLCIds());
			hello.OwnedDlcIds.AddRange(DlcManager.GetOwnedDLCIds());
			return hello.ToBytes();
		}

		public static void Reset()
		{
			IsMaster = false;
			IsHosting = false;
			MustReloadWorld = false;
			_download = _delivery = null;
			_waitingForPlayers = _keepWorld = _waiting = false;
			ServerSessionId = 0;
			RelayModSync.Reset();
			RelayAdminClient.Reset();
		}

		private static bool OnWantsToQuit()
		{
			SaveBeforeLeaving();
			return true;
		}

		public static void LeaveWithoutSaving()
		{
			if (!IsHosting)
				return;

			IsHosting = false;
			LiteNetLibClient.ServerPeer?.Disconnect(RelayProtocol.Signal(RelayFrameType.HostAborted));
			DebugConsole.Log("[Relay] Leaving without saving.");
		}

		public static void SaveBeforeLeaving(bool pause = true)
		{
			using var _ = Profiler.Scope();

			if (!IsHosting || _leaving || !Utils.IsInGame())
				return;

			_leaving = true;
			try
			{
				SaveHelper.CaptureWorldSnapshot();

				float deadline = Time.realtimeSinceStartup + LeaveTimeoutSeconds;
				while (_uploadsStored != _uploadsSent && Time.realtimeSinceStartup < deadline && LiteNetLibClient.Client != null)
				{
					LiteNetLibClient.Client.PollEvents();
					System.Threading.Thread.Sleep(5);
				}
				DebugConsole.Log($"[Relay] Saved before leaving. Stored by the server: {_uploadsStored == _uploadsSent}");
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[Relay] Could not save before leaving: {ex}");
			}
			finally
			{
				if (pause && SpeedControlScreen.Instance != null && !SpeedControlScreen.Instance.IsPaused)
					SpeedControlScreen.Instance.Pause(false);
				_leaving = false;
			}
		}

		public static void Checkpoint()
		{
			if (!IsHosting || _leaving || MultiplayerSession.ConnectedPlayers.Count < 2)
				return;
			if (SpeedControlScreen.Instance == null || SpeedControlScreen.Instance.IsPaused)
				return;
			if (Time.realtimeSinceStartup - _lastUpload < CheckpointSeconds || GameServerHardSync.IsHardSyncInProgress)
				return;

			_lastUpload = Time.realtimeSinceStartup;
			SaveHelper.CaptureWorldSnapshot();
		}

		public static bool TryHandleImmediately(byte[] frame)
		{
			if (!RelayProtocol.IsFrame(frame) || RelayProtocol.TypeOf(frame) != RelayFrameType.SaveStored)
				return false;

			if (frame.Length == RelayProtocol.HeaderSize + 4)
				_uploadsStored = Math.Max(_uploadsStored, BitConverter.ToInt32(frame, RelayProtocol.HeaderSize));
			return true;
		}

		public static void RequestReloadFromHost()
		{
			using var _ = Profiler.Scope();

			DebugConsole.Log("[Relay] Requesting the world from the new host.");
			Packets.Architecture.PacketHandler.readyToProcess = true;
			PacketSender.SendToHost(new Packets.World.SaveFileRequestPacket { Requester = MultiplayerSession.LocalUserID });
		}

		public static void OnConnectionLost()
		{
			using var _ = Profiler.Scope();

			bool wasHosting = IsHosting;
			Reset();

			if (!wasHosting || !Utils.IsInGame())
				return;

			try
			{
				SaveHelper.CaptureWorldSnapshot();
				DebugConsole.LogWarning("[Relay] Lost the dedicated server while hosting. The colony was saved locally.");
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[Relay] Lost the dedicated server and the local save failed: {ex}");
			}
		}

		public static bool SendFrame(byte[] frame, byte channel = 0, DeliveryMethod deliveryMethod = DeliveryMethod.ReliableOrdered)
		{
			NetPeer relay = LiteNetLibClient.ServerPeer;
			if (relay == null || relay.ConnectionState != ConnectionState.Connected)
				return false;

			if (deliveryMethod == DeliveryMethod.Unreliable && frame.Length > relay.GetMaxSinglePacketSize(DeliveryMethod.Unreliable))
				deliveryMethod = DeliveryMethod.ReliableUnordered;

			try
			{
				relay.Send(frame, channel, deliveryMethod);
				return true;
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[Relay] Failed to send {RelayProtocol.TypeOf(frame)} ({frame.Length} bytes): {ex.Message}");
				return false;
			}
		}

		public static void HandleFrame(byte[] frame)
		{
			using var _ = Profiler.Scope();

			var host = NetworkConfig.TransportServer as RelayHostTransport;

			switch (RelayProtocol.TypeOf(frame))
			{
				case RelayFrameType.MasterAssigned:
					OnMasterAssigned(frame);
					break;

				case RelayFrameType.SaveBegin:
				case RelayFrameType.SaveData:
					if (!IsMaster)
					{
						OnDelivery(frame);
						break;
					}

					if (_download != null && _download.Accept(frame, out string name, out byte[] data))
					{
						_download = null;
						DebugConsole.Log($"[Relay] Received the server's colony '{name}' ({Utils.FormatBytes(data.Length)}). Loading it.");

						if (!SaveHelper.SavegameDlcListValid(data, out string dlcError))
						{
							DebugConsole.LogWarning($"[Relay] This game cannot load the server's colony: {dlcError}");
							IsMaster = false;
							LiteNetLibClient.ServerPeer?.Disconnect(RelayProtocol.Signal(RelayFrameType.HostAborted));
							LeaveWithMessage(dlcError);
							break;
						}

						if (!RelayModSync.MayLoad(data))
							break;

						RelayModSync.BeforeLoad();
						HostAfterLoad = true;
						RelayLoadingSignal.Start(MultiplayerSession.ServerIp, MultiplayerSession.ServerPort, InstanceToken);
						MultiplayerSession.InActiveSession = false;
						SaveHelper.RequestWorldLoad(new WorldSave(HostedSaveName(name) + ".sav", data));
					}
					break;

				case RelayFrameType.ColonyMods:
					RelayModSync.OnColonyMods(frame);
					break;

				case RelayFrameType.ServerInfo:
					if (RelayProtocol.TryReadServerInfo(frame, out ulong sessionId, out int players, out int maxPlayers))
						(ServerSessionId, ServerPlayers, ServerMaxPlayers) = (sessionId, players, Math.Max(players, maxPlayers));
					break;

				case RelayFrameType.AdminChallenge:
					RelayAdminClient.OnChallenge(frame);
					break;

				case RelayFrameType.AdminResult:
					RelayAdminClient.OnResult(frame);
					break;

				case RelayFrameType.AdminReply:
					RelayAdminClient.OnReply(frame);
					break;

				case RelayFrameType.SaveNow:
					if (IsHosting && Utils.IsInGame() && !GameServerHardSync.IsHardSyncInProgress)
						SaveHelper.CaptureWorldSnapshot();
					break;

				case RelayFrameType.PeerJoined:
				case RelayFrameType.PeerLeft:
					if (host != null && frame.Length >= RelayProtocol.PeerHeaderSize)
					{
						ulong clientId = BitConverter.ToUInt64(frame, RelayProtocol.HeaderSize);
						if (RelayProtocol.TypeOf(frame) == RelayFrameType.PeerJoined)
							host.PeerJoined(clientId);
						else
							host.PeerLeft(clientId);
					}
					break;

				case RelayFrameType.HostLost:
					DebugConsole.Log("[Relay] The host left; waiting for the new one.");
					_keepWorld = RelayProtocol.KeepsWorld(frame) && Utils.IsInGame() && (GameClient.State == ClientState.InGame || _handedOver);
					if (_keepWorld && RelayProtocol.IsLive(frame))
					{
						MustReloadWorld = false;
						MP_Timer.Instance.Abort();
						MultiplayerOverlay.Close();
						if (_handedOver)
						{
							RelayLiveSwitch.BecomeClient();
							if (_wasRunning && SpeedControlScreen.Instance.IsPaused)
								SpeedControlScreen.Instance.Unpause(false);
						}
						_handedOver = false;
						break;
					}
					_handedOver = false;
					WaitForNewHost();
					break;

				case RelayFrameType.HandOver:
					HandOver();
					break;

				case RelayFrameType.DeliverFailed:
					if (host != null && frame.Length >= RelayProtocol.PeerHeaderSize)
						Packets.World.SaveFileRequestPacket.SendSaveFileViaUdp(BitConverter.ToUInt64(frame, RelayProtocol.HeaderSize));
					break;

				case RelayFrameType.PlayersBack:
					_waitingForPlayers = false;
					break;

				case RelayFrameType.ReloadRequired:
					DebugConsole.Log("[Relay] The new host already went on; reloading its world.");
					_preloaded = false;
					MustReloadWorld = true;
					break;

				case RelayFrameType.HostChanged:
					DebugConsole.Log("[Relay] The new host is ready.");
					_waiting = false;
					MustReloadWorld = !_preloaded && !_keepWorld;
					_preloaded = _keepWorld = false;
					NetworkConfig.TransportClient.OnRequestStateOrReturn?.Invoke();
					break;

				case RelayFrameType.FromPeer:
					if (host != null && RelayProtocol.TryReadPeerData(frame, out ulong _, out byte[] payload))
						Packets.Architecture.PacketHandler.HandleIncoming(payload);
					break;

				default:
					DebugConsole.LogWarning($"[Relay] Unexpected frame: {RelayProtocol.TypeOf(frame)}");
					break;
			}
		}

		public static bool TryDeliverSave(ulong clientId)
		{
			using var _ = Profiler.Scope();

			if (!IsHosting)
				return false;

			int before = _uploadsSent;
			if (_lastUploadFrame != Time.frameCount)
				SaveHelper.CaptureWorldSnapshot();
			return (_lastUploadFrame == Time.frameCount || _uploadsSent > before)
				&& SendFrame(RelayProtocol.DeliverSave(clientId, _uploadsSent));
		}

		private static void OnDelivery(byte[] frame)
		{
			_delivery ??= new RelaySaveAssembler(MaxSaveBytes);
			if (!_delivery.Accept(frame, out string name, out byte[] data))
				return;

			RelaySaveKind kind = _delivery.Kind;
			if (kind == RelaySaveKind.ForTakeover && !Utils.IsInGame())
				return;

			DebugConsole.Log($"[Relay] Received the colony '{name}' ({Utils.FormatBytes(data.Length)}, {kind}). Loading it.");
			RelayModSync.BeforeLoad();
			_preloaded = kind == RelaySaveKind.ForTakeover;
			SaveHelper.RequestWorldLoad(new WorldSave(HostedSaveName(name) + ".sav", data));
		}

		private static void WaitForNewHost()
		{
			MustReloadWorld = !_preloaded && !_keepWorld;
			MP_Timer.Instance.Abort();
			if (Utils.IsInGame() && !SpeedControlScreen.Instance.IsPaused)
				SpeedControlScreen.Instance.Pause(false);
			_waiting = true;
			MultiplayerOverlay.Show(STRINGS.UI.MP_OVERLAY.CLIENT.RELAY.HOST_LOST);
		}

		private static void HandOver()
		{
			using var _ = Profiler.Scope();

			if (!IsHosting || !Utils.IsInGame() || GameServerHardSync.IsHardSyncInProgress)
				return;

			DebugConsole.Log("[Relay] A faster player takes over hosting.");
			_wasRunning = !SpeedControlScreen.Instance.IsPaused;
			SaveBeforeLeaving(false);
			if (_uploadsStored != _uploadsSent || LiteNetLibClient.ServerPeer == null)
			{
				DebugConsole.LogWarning("[Relay] The server did not confirm the save; keeping the host role.");
				return;
			}

			GameServer.StopForHandover();
			NetworkConfig.RestoreDirectLanHost();
			IsMaster = IsHosting = MustReloadWorld = false;
			_download = null;
			LiteNetLibClient.ResumeAsClient();
			_keepWorld = false;
			_handedOver = true;
			SendFrame(RelayProtocol.Signal(RelayFrameType.HandedOver));
			WaitForNewHost();
		}

		private static void OnMasterAssigned(byte[] frame)
		{
			int version;
			bool hasSave;
			bool live;
			using (var reader = RelayProtocol.ReadBody(frame))
			{
				version = reader.ReadInt32();
				hasSave = reader.ReadBoolean();
				reader.ReadString();
				reader.ReadInt32();
				live = reader.ReadBoolean();
			}

			MP_Timer.Instance.Abort();

			if (version != RelayProtocol.Version)
			{
				LeaveWithMessage(string.Format(STRINGS.UI.MP_OVERLAY.CLIENT.RELAY.VERSION_MISMATCH, version, RelayProtocol.Version));
				return;
			}

			IsMaster = true;
			_waiting = _keepWorld = false;
			MustReloadWorld = _preloaded = false;
			DebugConsole.Log($"[Relay] This game hosts for the dedicated server. In game: {Utils.IsInGame()}, server has a colony: {hasSave}.");

			if (live)
			{
				if (Utils.IsInGame() && !HostAfterLoad && GameClient.State == ClientState.InGame)
					CoroutineRunner.RunOne(StartHostingLive());
				else
					SendFrame(RelayProtocol.Signal(RelayFrameType.LiveFailed));
			}
			else if (Utils.IsInGame() && HostAfterLoad)
			{
				CoroutineRunner.RunOne(StartHosting());
			}
			else if (hasSave)
			{
				if (Utils.IsInGame())
					DebugConsole.Log("[Relay] This world was not loaded to host; loading the server's colony instead.");

				MultiplayerOverlay.Show(STRINGS.UI.MP_OVERLAY.CLIENT.RELAY.LOADING_COLONY);
				_download = new RelaySaveAssembler(MaxSaveBytes);
				SendFrame(RelayProtocol.Signal(RelayFrameType.SaveRequest));
			}
			else
			{
				LeaveWithMessage(STRINGS.UI.MP_OVERLAY.CLIENT.RELAY.NO_COLONY);
			}
		}

		private static void LeaveWithMessage(string message)
		{
			TransportClient link = NetworkConfig.TransportClient;
			link.Disconnect();
			link.OnReturnToMenu?.Invoke(string.Empty, message);
		}

		private static IEnumerator StartHostingLive()
		{
			float started = Time.realtimeSinceStartup;
			bool running = SpeedControlScreen.Instance != null && !SpeedControlScreen.Instance.IsPaused;
			TakeHostRole();
			yield return RelayLiveSwitch.BecomeHost();
			if (!IsHosting)
				yield break;

			if (RelayLiveSwitch.Failed)
			{
				DebugConsole.LogWarning("[Relay] The live takeover failed; another player loads the stored colony.");
				LeaveWithMessage(STRINGS.UI.MP_OVERLAY.CLIENT.RELAY.LIVE_FAILED);
				yield break;
			}

			SendFrame(RelayProtocol.Signal(RelayFrameType.HostReady));
			_waitingForPlayers = false;
			MultiplayerOverlay.Close();
			if (running && SpeedControlScreen.Instance.IsPaused)
				SpeedControlScreen.Instance.Unpause(false);
			DebugConsole.Log($"[Relay] Took over live in {(Time.realtimeSinceStartup - started) * 1000f:0} ms.");

			float deadline = Time.realtimeSinceStartup + PlayersBackTimeout;
			var back = new System.Collections.Generic.HashSet<ulong>();
			while (Time.realtimeSinceStartup < deadline)
			{
				yield return new WaitForSecondsRealtime(0.2f);
				if (!IsHosting || !Utils.IsInGame())
					yield break;
				var ready = MultiplayerSession.ConnectedPlayers.Values.Where(p => p.PlayerId != MultiplayerSession.HostUserID && p.ProtocolVerified && p.readyState == ClientReadyState.Ready).Select(p => p.PlayerId).ToList();
				if (ready.Count(back.Add) > 0)
					RelayLiveSwitch.SendItems();
			}
		}

		private static IEnumerator StartHosting()
		{
			yield return null;
			yield return null;

			if (!IsMaster || IsHosting || !Utils.IsInGame())
				yield break;

			TakeHostRole();
			SpeedControlScreen.Instance.Pause(true);
			_waitingForPlayers = true;
			SendFrame(RelayProtocol.Signal(RelayFrameType.HostReady));

			MultiplayerOverlay.Show(STRINGS.UI.MP_OVERLAY.CLIENT.RELAY.WAITING_FOR_PLAYERS);
			float deadline = Time.realtimeSinceStartup + PlayersBackTimeout;
			while (_waitingForPlayers && IsHosting && Time.realtimeSinceStartup < deadline)
				yield return null;
			_waitingForPlayers = false;
			MultiplayerOverlay.Close();
		}

		private static void TakeHostRole()
		{
			TransportClient link = NetworkConfig.TransportClient;

			GameClient.ClearCachedConnection();
			GameClient.ResetReconnectState();
			GameClient.SetState(ClientState.Disconnected);
			MultiplayerSession.Clear();

			NetworkConfig.UseRelayHost(link);
			GameServer.Start();
			IsHosting = true;
			HostAfterLoad = false;
			RelayLoadingSignal.Stop();
			_uploadsSent = _uploadsStored = 0;
			_lastUpload = Time.realtimeSinceStartup;
			if (!_quitHooked)
			{
				_quitHooked = true;
				Application.wantsToQuit += OnWantsToQuit;
			}

			SelectToolPatch.UpdateColor();
			Game.Instance.Trigger(MP_HASHES.OnMultiplayerGameSessionInitialized);
		}

		private static string HostedSaveName(string colonyName)
		{
			return colonyName.EndsWith(HostedSaveSuffix, StringComparison.Ordinal)
				? colonyName
				: colonyName + HostedSaveSuffix;
		}

		private static void UploadSave(string path)
		{
			using var _ = Profiler.Scope();

			byte[] data = File.ReadAllBytes(path);
			string colonyName = SaveGame.Instance != null ? SaveGame.Instance.BaseName : Path.GetFileNameWithoutExtension(path);

			int index = 0;
			foreach (byte[] frame in RelayProtocol.SaveFrames(colonyName, data, _uploadsSent + 1))
			{
				if (!SendFrame(frame, RelayProtocol.SaveChannel(index++)))
					return;
			}

			_uploadsSent++;
			_lastUploadFrame = Time.frameCount;
			_lastUpload = Time.realtimeSinceStartup;
			DebugConsole.Log($"[Relay] Sent the colony '{colonyName}' to the dedicated server ({Utils.FormatBytes(data.Length)}).");
		}

		[HarmonyPatch(typeof(SaveLoader), nameof(SaveLoader.Save), new[] { typeof(string), typeof(bool), typeof(bool) })]
		private static class SaveLoader_Save_Patch
		{
			private static void Postfix(string filename)
			{
				if (!IsHosting)
					return;

				try
				{
					UploadSave(filename);
				}
				catch (Exception ex)
				{
					DebugConsole.LogError($"[Relay] Could not send the save to the dedicated server: {ex}");
				}
			}
		}
	}
}
