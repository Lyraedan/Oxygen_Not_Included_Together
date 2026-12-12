using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading.Tasks;
using LiteNetLib;
using LiteNetLib.Utils;
using Newtonsoft.Json.Linq;
using ONI_Together.DebugTools;
using Shared.Networking.Dedicated;

namespace ONI_Together.Networking.Transport.Relay
{
	internal sealed class RelayManageConnection
	{
		// Answers that take longer than the ping interval are not counted, so nothing above this can be measured
		internal const int SlowPing = 500;
		private const int MaxSaveBytes = 256 * 1024 * 1024;

		private readonly EventBasedNetListener _listener = new();
		private NetManager _net;
		private NetPeer _peer;
		private RelayTunnel _tunnel;
		private bool _closed;
		private int _pings;
		private System.DateTime _infoUtc;
		private byte[] _upload;
		private string _uploadName;
		private int _uploads;
		private RelaySaveAssembler _download;
		private RelaySaveAssembler _mods;
		private string _address;
		private int _port;
		private string _downloadName;
		private string _downloadHash;

		public bool Proxy { get; set; }
		public ManageInfoFrame Info { get; private set; }
		public bool Failed { get; private set; }

		// It answered, but too many status questions come from this address right now
		public bool Busy { get; private set; }

		// The protocol of a server that refused this one, 0 = it did not say (before 10 servers did not). -1 = not refused
		public int OtherVersion { get; private set; } = -1;
		public int Ping => _pings > 0 && _peer != null ? _peer.RoundTripTime : -1;

		public bool PingKnown => Info != null && (_pings > 0 || System.DateTime.UtcNow - _infoUtc > TimeSpan.FromSeconds(1.5));
		public string Transfer { get; private set; }

		// How much of the current upload has left, 0 to 1
		public float UploadProgress { get; private set; }

		public System.Action Changed;
		public System.Action Lost;
		public System.Action<string, byte[]> Downloaded;

		// The zipped mods from the host, null if it sent none
		public System.Action<byte[]> ModsReceived;

		// The colony's mods for the player view; NeedsPassword when the join password is not known
		public System.Action<ColonyModsFrame> ModListReceived;
		public bool NeedsPassword { get; private set; }

		public async void Connect(string host, int port)
		{
			(_address, _port) = (host, port);
			try
			{
				_tunnel = RelayTunnel.Open(ref host, ref port);
				IPAddress address = IPAddress.TryParse(host, out IPAddress parsed)
					? parsed
					: (await Dns.GetHostAddressesAsync(host)).OrderBy(a => a.AddressFamily != AddressFamily.InterNetwork).First();
				if (_closed)
					return;

				_listener.NetworkReceiveEvent += (_, reader, _, _) => OnFrame(reader.GetRemainingBytes());
				_listener.NetworkLatencyUpdateEvent += (_, _) => _pings++;
				_listener.PeerDisconnectedEvent += (_, info) =>
				{
					NetDataReader data = info.AdditionalData;
					if (info.Reason == DisconnectReason.ConnectionRejected && data != null && data.TryGetString(out string key) && key == RelayProtocol.RejectKey && data.TryGetInt(out int code))
					{
						Busy = code == (int)RelayRejectCode.ServerFull;
						if (code == (int)RelayRejectCode.Version)
							OtherVersion = data.TryGetString(out string _) && data.TryGetStringArray(out string[] args) && args.Length > 0 && int.TryParse(args[0], out int version) ? Math.Max(0, version) : 0;
					}
					OnLost(info.Reason);
				};
				_net = new NetManager(_listener)
				{
					AutoRecycle = true,
					ChannelsCount = RelayProtocol.ChannelCount,
					MtuDiscovery = true,
					PingInterval = SlowPing,
					UpdateTime = 5,
					ReconnectDelay = 250,
					MaxConnectAttempts = 10,
				};
				var hello = new NetDataWriter();
				hello.Put(RelayProtocol.ManageKey);
				hello.Put(RelayProtocol.Version);
				if (!_net.Start())
					throw new InvalidOperationException("no free port");
				_peer = _net.Connect(new IPEndPoint(address, port), hello);
			}
			catch (Exception ex)
			{
				DebugConsole.LogWarning($"[RelayManage] {ex.Message}");
				OnLost(DisconnectReason.HostUnreachable);
			}
		}

		public void Poll()
		{
			if (_closed)
				return;
			_net?.PollEvents();
			if (_upload != null && _peer != null && Transfer != null)
				ShowProgress();
		}

		public bool Send(byte[] frame)
		{
			if (_closed || _peer == null || _peer.ConnectionState != ConnectionState.Connected)
				return false;
			_peer.Send(frame, 0, DeliveryMethod.ReliableOrdered);
			return true;
		}

		public void Close()
		{
			if (_closed)
				return;
			_closed = true;
			NetManager net = _net;
			_net = null;
			RelayTunnel tunnel = _tunnel;
			Task.Run(() =>
			{
				net?.Stop();
				tunnel?.Dispose();
			});
		}

		public async void Upload(string name, string path)
		{
			if (_upload != null)
				return;

			try
			{
				Transfer = string.Empty;
				_uploadName = name;
				_upload = Array.Empty<byte>();
				Changed?.Invoke();
				string hash = null;
				byte[] data = await Task.Run(() =>
				{
					byte[] bytes = System.IO.File.ReadAllBytes(path);
					hash = Hash(bytes);
					return bytes;
				});
				if (_closed)
					return;
				_upload = data;
				RelayAdminClient.Request("upload", name, $"{data.Length}:{hash}");
			}
			catch (Exception ex)
			{
				DebugConsole.LogWarning($"[RelayManage] Upload: {ex.Message}");
				StopTransfer();
			}
		}

		public async void UploadMod(KMod.Mod mod)
		{
			if (_upload != null)
				return;

			try
			{
				Transfer = string.Empty;
				_uploadName = mod.staticID;
				_upload = Array.Empty<byte>();
				Changed?.Invoke();
				byte[] data = await RelayModShare.Pack(mod);
				if (_closed)
					return;
				if (data == null || data.Length > RelayModShare.MaxZipBytes)
				{
					StopTransfer();
					return;
				}
				string hash = await Task.Run(() => Hash(data));
				_upload = data;
				ulong.TryParse(mod.label.distribution_platform == KMod.Label.DistributionPlatform.Steam ? mod.label.id : "0", out ulong steamId);
				RelayAdminClient.Request("modupload", mod.staticID, $"{data.Length}:{hash}:{steamId}:{(steamId == 0 ? 0 : mod.label.version)}:{(mod.packagedModInfo?.version ?? string.Empty).Replace(':', '.')}:{mod.label.title}".Replace("\n", " "));
			}
			catch (Exception ex)
			{
				DebugConsole.LogWarning($"[RelayManage] Mod upload: {ex.Message}");
				StopTransfer();
			}
		}

		public void RequestMods(List<string> staticIds)
		{
			_mods = new RelaySaveAssembler(RelayModShare.MaxZipBytes);
			if (!Send(RelayProtocol.ModRequest(0, staticIds)))
				ModsReceived?.Invoke(null);
		}

		public void RequestModList()
		{
			if (!Send(RelayProtocol.Signal(RelayFrameType.ModList)))
				ModListReceived?.Invoke(null);
		}

		public void Download(string name) => RelayAdminClient.Request("download", value: name);

		public void OnState(JObject state)
		{
			string result = (string)state["result"] ?? "ok";
			if (result == "upload" && _upload is { Length: > 0 })
			{
				int index = 0;
				foreach (byte[] frame in RelayProtocol.SaveFrames(_uploadName, _upload, ++_uploads, RelaySaveKind.Upload))
					_peer.Send(frame, RelayProtocol.SaveChannel(index++), DeliveryMethod.ReliableOrdered);
			}
			else if (result == "download" && state["transfer"] is JObject transfer)
			{
				int size = (int)transfer["size"];
				if (size <= 0 || size > MaxSaveBytes)
					return;
				_download = new RelaySaveAssembler(size);
				_downloadName = RelayProtocol.SanitizeColonyName((string)transfer["name"]);
				_downloadHash = (string)transfer["hash"];
				Transfer = _downloadName;
			}
			else if (result != "ok")
			{
				StopTransfer();
			}
		}

		private void OnFrame(byte[] frame)
		{
			if (_closed || !RelayProtocol.IsFrame(frame))
				return;

			switch (RelayProtocol.TypeOf(frame))
			{
				case RelayFrameType.ManageInfo:
					if (ManageInfoFrame.TryParse(frame, out ManageInfoFrame info))
						Info = info; _infoUtc = System.DateTime.UtcNow;
					Changed?.Invoke();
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
				case RelayFrameType.SaveBegin:
				case RelayFrameType.SaveData:
					if (_mods == null)
						OnSave(frame);
					else if (_mods.Accept(frame, out _, out byte[] zip))
						ModsReceived?.Invoke(zip);
					break;
				case RelayFrameType.ModData:
					ModsReceived?.Invoke(null);
					break;
				case RelayFrameType.JoinChallenge:
					RelayJoin.Answer(_address, _port, frame, proof => Send(proof), () =>
					{
						NeedsPassword = true;
						if (_mods != null)
							ModsReceived?.Invoke(null);
						else
							ModListReceived?.Invoke(null);
					});
					break;
				case RelayFrameType.ColonyMods:
					ModListReceived?.Invoke(ColonyModsFrame.TryParse(frame, out ColonyModsFrame colony) ? colony : null);
					break;
			}
		}

		private async void OnSave(byte[] frame)
		{
			if (_download == null || !_download.Accept(frame, out _, out byte[] data))
				return;

			string name = _downloadName, hash = _downloadHash;
			StopTransfer();
			bool valid = await Task.Run(() => string.Equals(Hash(data), hash, StringComparison.OrdinalIgnoreCase));
			if (valid && !_closed)
				Downloaded?.Invoke(name, data);
		}

		private void ShowProgress()
		{
			int waiting = 0;
			for (byte channel = 0; channel < RelayProtocol.SaveChannelCount; channel++)
				waiting += _peer.GetPacketsCountInReliableQueue((byte)(RelayProtocol.FirstSaveChannel + channel), true);
			float left = waiting * (float)_peer.Mtu / Math.Max(1, _upload.Length);
			UploadProgress = _uploads == 0 ? 0f : Math.Max(0f, Math.Min(1f, 1f - left));
			string text = _uploads == 0 ? string.Empty : $"{UploadProgress:P0}";
			if (text == Transfer)
				return;
			Transfer = text;
			Changed?.Invoke();
		}

		private void StopTransfer()
		{
			_upload = null;
			_download = null;
			Transfer = null;
			Changed?.Invoke();
		}

		private void OnLost(DisconnectReason reason)
		{
			if (_closed)
				return;
			DebugConsole.Log($"[RelayManage] Connection closed: {reason}");
			Failed = true;
			Close();
			Changed?.Invoke();
			Lost?.Invoke();
		}

		private static string Hash(byte[] data)
		{
			using var sha = SHA256.Create();
			return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", string.Empty);
		}
	}
}
