using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using LiteNetLib;
using LiteNetLib.Utils;
using ONI_Together_DedicatedServer.Logging;
using ONI_Together_DedicatedServer.ONI;
using ONI_Together_DedicatedServer.Security;
using Shared.Networking.Dedicated;

namespace ONI_Together_DedicatedServer.Transports
{
    /// <summary>
    /// </summary>
    public partial class DedicatedLiteNetLibServer : DedicatedTransportServer
    {
        internal const ulong MasterClientId = 1;


        private const int MaxMasterMessageBytes = 1024 * 1024;
        private const int ReliableBurstFactor = 10;
        private const string DiscoveryRequestKey = "ONI_DISCOVERY_REQ";
        private const string DiscoveryResponseKey = "ONI_DISCOVERY_RESP";

        private NetManager? _server;
        private EventBasedNetListener? _listener;
        private readonly Dictionary<ulong, Player> _connectedPlayers = new();
        private readonly Dictionary<int, ulong> _clientIdByPeerId = new();

        private string _worldName = "Dedicated World";
        private int _cycle = 1;

        private RateLimiter _unreliableLimiter = new(600, 600);
        private RateLimiter _floodLimiter = new(6000, 1200);
        private volatile bool _paused;

        private NetPeer? _masterPeer;
        private ulong _masterToken;
        private bool _hostReady;
        private bool _masterFetchedColony;
        private ulong _reservedToken;
        private DateTime _reservedUntilUtc;
        private RelaySaveAssembler _upload = new(1);
        private const double HandoverAdvantage = 1.25;

        private readonly Dictionary<int, ulong> _tokenByPeerId = new();
        private readonly Dictionary<int, int> _scoreByPeerId = new();
        private readonly Dictionary<int, string> _nameByPeerId = new();
        private readonly Dictionary<int, (ulong id, string name)> _discordByPeerId = new();
        private int _chosenHostPeerId = -1;
        private readonly ulong _sessionId = BitConverter.ToUInt64(RelayAdmin.RandomBytes(8)) | 1UL;
        private string _announced = string.Empty;
        private int _sentSaves;
        private int _storedUpload;
        private readonly Dictionary<ulong, (int id, DateTime sinceUtc)> _deliveries = new();
        private readonly HashSet<ulong> _preloading = new();
        private readonly HashSet<ulong> _late = new();
        private bool _waitForPlayers;
        private DateTime _storedUtc = DateTime.MinValue;

        internal TimeSpan FreshSave { get; set; } = TimeSpan.FromSeconds(3);

        internal TimeSpan DeliveryTimeout { get; set; } = TimeSpan.FromSeconds(10);
        internal TimeSpan PreloadTime { get; set; } = TimeSpan.FromSeconds(15);

        public event Action? HostStarted;

        public AdminAccess Admin { get; } = new();
        public AdminAccess Join { get; } = new();
        private readonly HashSet<int> _owesPassword = new();
        private readonly Dictionary<int, (int parts, DateTime firstUtc)> _uploadTests = new();
        // By game, so that a player keeps its value when it connects again after loading
        private readonly Dictionary<ulong, double> _uploadByToken = new();
        private DateTime _uploadBeganUtc;
        public Func<ulong, string, string>? AdminCommand { get; set; }
        private const int MaxBufferedPackets = 256;

        private readonly Dictionary<int, List<RelayMod>> _modsByPeerId = new();
        private readonly Dictionary<int, (DateTime deadlineUtc, List<(byte[] data, byte channel, DeliveryMethod method)> packets)> _arriving = new();
        private DateTime _hostReadySinceUtc = DateTime.MaxValue;
        private DateTime _nextHandoverUtc = DateTime.MinValue;

        internal TimeSpan HandoverDelay { get; set; } = TimeSpan.FromSeconds(30);
        internal TimeSpan HandoverPause { get; set; } = TimeSpan.FromMinutes(5);
        private DateTime _takeoverDeadlineUtc = DateTime.MaxValue;

        internal TimeSpan LoadingSilence { get; set; } = TimeSpan.FromSeconds(15);
        internal TimeSpan TakeoverTime { get; set; } = TimeSpan.FromMinutes(5);

        public Func<SaveFile?>? ColonyProvider { get; set; }

        public event Action<SaveFile>? ColonyReceived;

        public Func<IReadOnlyList<RelayMod>?>? ModsProvider { get; set; }
        public ModLibrary? ModLibrary { get; set; }

        internal TimeSpan ModsReplyTime { get; set; } = TimeSpan.FromSeconds(20);

        public IReadOnlyList<RelayMod> HostMods =>
            _masterPeer != null && _modsByPeerId.TryGetValue(_masterPeer.Id, out var mods) ? mods : Array.Empty<RelayMod>();

        internal bool HostReady => _hostReady;

        public string HostStatus =>
            _masterPeer == null
                ? (_reservedToken != 0 && DateTime.UtcNow < _reservedUntilUtc ? "loading the colony (slot reserved)" : "none - the next player to join hosts")
                : (_hostReady ? "ready" : "connected, loading");

        public override void SetWorldInfo(string worldName, int cycle = 1)
        {
            if (!string.IsNullOrWhiteSpace(worldName))
                _worldName = worldName;
            if (cycle > 0)
                _cycle = cycle;
        }

        public override bool Start()
        {
            if (IsRunning())
                return true;

            var config = ServerConfiguration.Instance.Config;
            config.Sanitize();

            string ip = config.Ip?.Trim() ?? "0.0.0.0";
            int port = config.Port;
            int timeoutMs = Math.Max(5, config.TimeoutSeconds) * 1000;

            _listener = new EventBasedNetListener();
            _listener.ConnectionRequestEvent += OnConnectionRequest;
            _listener.PeerConnectedEvent += OnPeerConnected;
            _listener.PeerDisconnectedEvent += OnPeerDisconnected;
            _listener.NetworkReceiveEvent += OnNetworkReceive;
            _listener.NetworkReceiveUnconnectedEvent += OnNetworkReceiveUnconnected;
            _listener.NetworkErrorEvent += OnNetworkError;

            _server = new NetManager(_listener)
            {
                AutoRecycle = true,
                DisconnectTimeout = timeoutMs,
                UnsyncedEvents = false,
                UpdateTime = 2,
                ChannelsCount = RelayProtocol.ChannelCount,
                MtuDiscovery = true,
                PingInterval = 500,
                BroadcastReceiveEnabled = config.DiscoveryEnabled,
                UnconnectedMessagesEnabled = true,
                EnableStatistics = true
            };

            CreateLimiters(config.RateLimitMessagesPerSecond);

            bool started = StartBoundSocket(_server, ip, port);
            if (!started)
            {
                ServerLogger.Current.Warn($"[DedicatedServer] Failed to start LiteNetLib server on {ip}:{port}");
                _server = null;
                _listener = null;
                return false;
            }

            StartWebTunnel(ip, config);

            ServerLogger.Current.Info($"[DedicatedServer] LiteNetLib server listening on {ip}:{port} (MaxPlayers={config.MaxLobbySize}, Timeout={config.TimeoutSeconds}s, MaxPacketSize={config.MaxPacketSize}, RateLimit={config.RateLimitMessagesPerSecond}/s)");
            return true;
        }

        private WebTunnel? _web;

        private void StartWebTunnel(string ip, DedicatedConfig config)
        {
            if (!config.WebSocketEnabled)
                return;

            var listen = IPAddress.TryParse(ip, out var parsed) ? parsed : IPAddress.Any;
            try
            {
                _web = new WebTunnel(listen, config.Port, new IPEndPoint(listen.Equals(IPAddress.Any) ? IPAddress.Loopback : listen, config.Port), config.TrustedProxies);
                ServerLogger.Current.Info($"[WebTunnel] Listening on TCP {config.Port} for reverse proxies (WebSocket).");
            }
            catch (SocketException ex)
            {
                ServerLogger.Current.Warn($"[WebTunnel] TCP {config.Port} is not available, reverse proxies do not work: {ex.Message}");
            }
        }

        private IPAddress AddressOf(IPEndPoint peer) => _web?.ClientOf(peer) ?? peer.Address;

        private static bool StartBoundSocket(NetManager server, string ip, int port)
        {
            if (string.IsNullOrEmpty(ip) || ip == "0.0.0.0" || ip == "*")
                return server.Start(port);

            if (IPAddress.TryParse(ip, out var parsed))
            {
                if (parsed.AddressFamily == AddressFamily.InterNetwork)
                    return server.Start(parsed, IPAddress.IPv6Any, port);
                if (parsed.AddressFamily == AddressFamily.InterNetworkV6)
                    return server.Start(IPAddress.Any, parsed, port);
            }

            return server.Start(ip, "::", port);
        }

        private void OnConnectionRequest(ConnectionRequest request)
        {
            var config = ServerConfiguration.Instance.Config;
            if (_server == null)
            {
                request.Reject();
                return;
            }

            try
            {
                // Reject absurdly large connection payloads.
                if (request.Data == null || request.Data.AvailableBytes > config.MaxPacketSize)
                {
                    request.Reject();
                    return;
                }

                string key = request.Data.GetString();
                if (key == RelayProtocol.ManageKey)
                {
                    AcceptManager(request);
                    return;
                }

                if (key != RelayProtocol.ConnectionKey)
                {
                    request.Reject();
                    return;
                }

                if (!RelayProtocol.Hello.TryParse(request.Data.GetRemainingBytes(), out var hello)
                    || hello.ProtocolVersion != RelayProtocol.Version)
                {
                    ServerLogger.Current.Warn($"[DedicatedServer] Connection rejected: {request.RemoteEndPoint} sent no matching relay hello (mod version too old or too new).");
                    Refuse(request, RelayRejectCode.Version, "Your ONI Together version does not fit this server. Update the older one.", new[] { RelayProtocol.Version.ToString() });
                    return;
                }

                if (config.Refuses(hello.DiscordId) is { } refusal)
                {
                    ServerLogger.Current.Info($"[DedicatedServer] Connection rejected ({refusal}): {hello.Name}, Discord {hello.DiscordId}");
                    Refuse(request, refusal, RefusalText(refusal));
                    return;
                }

                // Its goodbye got lost, without this it would stay as a ghost until the timeout
                foreach (var lost in _connectedPlayers.Values.Where(p => _tokenByPeerId.GetValueOrDefault(p.Connection.Id) == hello.InstanceToken).ToList())
                    Drop(lost.Connection);

                if (_server.ConnectedPeersCount - _managers.Count >= config.MaxLobbySize)
                {
                    Refuse(request, RelayRejectCode.ServerFull, "The server is full.");
                    return;
                }

                var verifier = new DeclaredDlcOwnershipVerifier(new DlcPolicy
                {
                    Mode = config.RequireDlcDeclaration && config.DlcCheckMode == DlcCheckMode.Off
                        ? DlcCheckMode.Required
                        : config.DlcCheckMode,
                    RequiredDlcIds = config.RequiredDlcIds,
                    ForbiddenDlcIds = config.ForbiddenDlcIds,
                    ServerActiveDlcIds = config.ServerActiveDlcIds
                });

                var dlcResult = verifier.Verify(new ClientDlcInfo
                {
                    Declared = true,
                    ActiveDlcIds = hello.ActiveDlcIds,
                    OwnedDlcIds = hello.OwnedDlcIds
                });
                if (!dlcResult.Allowed)
                {
                    ServerLogger.Current.Warn($"[DedicatedServer] Connection rejected (DLC): {dlcResult.Reason}");
                    Refuse(request, RelayRejectCode.DlcPolicy, dlcResult.Reason);
                    return;
                }

                if (ColonyDlcIds() is { } colonyDlc)
                {
                    var colonyResult = ColonyDlcCheck.Check(colonyDlc, hello.ActiveDlcIds, hello.OwnedDlcIds);
                    if (!colonyResult.Allowed)
                    {
                        ServerLogger.Current.Warn($"[DedicatedServer] Connection rejected (colony DLC): {colonyResult.Reason}");
                        Refuse(request, colonyResult.Code, colonyResult.Reason, colonyResult.Args);
                        return;
                    }
                }

                bool preloading = _preloading.Contains(hello.InstanceToken);
                bool becomesMaster = _masterPeer == null && !(preloading && IsReservedForSomeoneElse(hello.InstanceToken));
                if (becomesMaster && IsReservedForSomeoneElse(hello.InstanceToken))
                {
                    ServerLogger.Current.Info("[DedicatedServer] Connection rejected: the host is still loading the colony.");
                    Refuse(request, RelayRejectCode.HostLoading, "The host is loading the colony. Try again in a few seconds.");
                    return;
                }

                if (!becomesMaster && !_hostReady && !preloading)
                {
                    ServerLogger.Current.Info("[DedicatedServer] Connection rejected: the host has not loaded the colony yet.");
                    Refuse(request, RelayRejectCode.HostLoading, "The host is loading the colony. Try again in a few seconds.");
                    return;
                }

                var peer = request.Accept();
                if (peer == null)
                    return;

                if (becomesMaster)
                {
                    _masterPeer = peer;
                    _masterToken = hello.InstanceToken;
                    _hostReady = false;
                    _masterFetchedColony = false;
                    _reservedToken = 0;
                    NewUpload();
                }

                _clientIdByPeerId[peer.Id] = becomesMaster ? MasterClientId : (ulong)peer.Id + 2;
                _tokenByPeerId[peer.Id] = hello.InstanceToken;
                _scoreByPeerId[peer.Id] = hello.Score;
                _nameByPeerId[peer.Id] = hello.Name;
                _discordByPeerId[peer.Id] = (hello.DiscordId, hello.DiscordName);
                RememberDiscordName(hello.DiscordId, hello.DiscordName);
                return;
            }
            catch (Exception ex)
            {
                ServerLogger.Current.Warn($"[DedicatedServer] Invalid connection request: {ex.Message}");
            }

            request.Reject();
        }

        private static string RefusalText(RelayRejectCode code) => code switch
        {
            RelayRejectCode.Banned => "You are banned from this server.",
            RelayRejectCode.NotWhitelisted => "You are not on the whitelist of this server.",
            _ => "This server needs your Discord account. Start Discord and join again."
        };

        private static void Refuse(ConnectionRequest request, RelayRejectCode code, string englishReason, IReadOnlyList<string>? args = null)
        {
            request.Reject(Refusal(code, englishReason, args));
        }

        private static NetDataWriter Refusal(RelayRejectCode code, string englishReason, IReadOnlyList<string>? args = null)
        {
            var writer = new NetDataWriter();
            writer.Put(RelayProtocol.RejectKey);
            writer.Put((int)code);
            writer.Put(englishReason);
            writer.PutArray((args ?? Array.Empty<string>()).ToArray());
            return writer;
        }

        internal IReadOnlyList<string>? ColonyDlcIds()
        {
            var colony = ColonyProvider?.Invoke();
            return colony == null ? null : SaveHeader.TryRead(colony.Data)?.DlcIds;
        }

        private bool IsReservedForSomeoneElse(ulong token)
        {
            return _reservedToken != 0 && _reservedToken != token && DateTime.UtcNow < _reservedUntilUtc;
        }

        private void OnPeerConnected(NetPeer peer)
        {
            if (_managers.ContainsKey(peer.Id))
            {
                OnManagerConnected(peer);
                return;
            }

            if (!_clientIdByPeerId.TryGetValue(peer.Id, out ulong clientId))
            {
                peer.Disconnect();
                return;
            }

            bool isMaster = clientId == MasterClientId;
            _connectedPlayers[clientId] = NewPlayer(peer, isMaster, clientId);
            // Resume immediately on join so packets in the same PollEvents aren't dropped.
            _paused = false;

            ServerLogger.Current.Info($"[DedicatedServer] Player joined: ClientID={clientId}, Master={isMaster}, Endpoint={peer.Address}:{peer.Port}");

            _arriving[peer.Id] = (DateTime.UtcNow + ModsReplyTime, new());
            if (!Join.Enabled)
            {
                SendColonyMods(peer, isMaster);
                return;
            }

            byte[] challenge = Join.Challenge(peer.Id, AddressOf(peer));
            if (RelayProtocol.TypeOf(challenge) != RelayFrameType.AdminChallenge)
            {
                DisconnectForPassword(peer, AdminLoginResult.Locked);
                return;
            }
            _owesPassword.Add(peer.Id);
            Forward(peer, challenge.As(RelayFrameType.JoinChallenge), 0, DeliveryMethod.ReliableOrdered);
        }

        private static void DisconnectForPassword(NetPeer peer, AdminLoginResult result)
        {
            ServerLogger.Current.Info($"[DedicatedServer] Join password from {peer.Address}: {result}");
            peer.Disconnect(result == AdminLoginResult.Locked
                ? Refusal(RelayRejectCode.JoinLocked, "Too many wrong passwords. Try again in five minutes.")
                : Refusal(RelayRejectCode.JoinPassword, "Wrong join password."));
        }

        private void OnUploadTest(NetPeer peer, ulong clientId, int length)
        {
            if (!_uploadTests.TryGetValue(peer.Id, out var test) || length != RelayProtocol.HeaderSize + RelayProtocol.SaveChunkBytes)
                return;
            var now = DateTime.UtcNow;
            test = (test.parts + 1, test.parts == 0 ? now : test.firstUtc);
            _uploadTests[peer.Id] = test;
            if (test.parts < RelayProtocol.UploadTestParts)
                return;
            _uploadTests.Remove(peer.Id);
            StoreUploadRate(peer, (RelayProtocol.UploadTestParts - 1) * RelayProtocol.SaveChunkBytes, now - test.firstUtc);
        }

        private void StoreUploadRate(NetPeer peer, int bytes, TimeSpan time)
        {
            double rate = bytes / Math.Max(0.005, time.TotalSeconds);
            if (_uploadByToken.Count >= 1024)
                _uploadByToken.Clear();
            _uploadByToken[_tokenByPeerId.GetValueOrDefault(peer.Id)] = rate;
            foreach (var player in _connectedPlayers.Values.Where(p => p.Connection == peer))
            {
                player.Upload = rate;
                ServerLogger.Current.Info($"[DedicatedServer] Player {player.ClientID} uploads {rate / 1024:0} KB/s.");
            }
        }

        private void OnJoinProof(NetPeer peer, ulong clientId, byte[] data)
        {
            if (!_owesPassword.Contains(peer.Id))
                return;
            var result = Join.Login(peer.Id, AddressOf(peer), data);
            if (result != AdminLoginResult.Ok && result != AdminLoginResult.Disabled)
            {
                DisconnectForPassword(peer, result);
                return;
            }
            _owesPassword.Remove(peer.Id);
            SendColonyMods(peer, clientId == MasterClientId);
        }

        private void SendColonyMods(NetPeer peer, bool isMaster) => Forward(peer, ColonyMods(isMaster), 0, DeliveryMethod.ReliableOrdered);

        private byte[] ColonyMods(bool isMaster)
        {
            var config = ServerConfiguration.Instance.Config;
            var mods = ModsProvider?.Invoke();
            var offered = mods?.Where(m => ModLibrary?.Offers(m.StaticId) == true).Select(m => m.StaticId).ToList() ?? new();
            return new ColonyModsFrame
            {
                Mode = config.ModCheck,
                MustHost = isMaster,
                Known = mods != null,
                Ignored = config.IgnoredMods.ToList(),
                Mods = mods?.ToList() ?? new(),
                Offered = offered,
                OfferedSizes = offered.Select(id => ModLibrary?.Entries.FirstOrDefault(e => e.Mod.StaticId == id)?.Size ?? 0).ToList(),
                Strict = config.RequiredMods.ToList()
            }.ToBytes();
        }

        private RelayModDiff CompareMods(NetPeer peer)
        {
            var required = ModsProvider?.Invoke();
            if (required == null || !_modsByPeerId.TryGetValue(peer.Id, out var mods))
                return new RelayModDiff();
            return RelayMods.Compare(required, mods, ServerConfiguration.Instance.Config.IgnoredMods, ServerConfiguration.Instance.Config.RequiredMods);
        }

        private bool MayHost(NetPeer peer) => CompareMods(peer).MayHost(ServerConfiguration.Instance.Config.ModCheck);

        private bool HasArrived(NetPeer peer) => _modsByPeerId.ContainsKey(peer.Id);

        private static void DisconnectForMods(NetPeer peer, string english, IEnumerable<RelayMod> mods)
        {
            var titles = mods.Take(8).Select(m => m.Title.Length <= 60 ? m.Title : m.Title[..60]).ToArray();
            peer.Disconnect(Refusal(RelayRejectCode.Mods, english, titles));
        }

        private void OnModsReply(NetPeer peer, ulong clientId, byte[] data)
        {
            if (!ModsReplyFrame.TryParse(data, out var mods))
            {
                peer.Disconnect();
                return;
            }

            _modsByPeerId[peer.Id] = mods;
            var diff = CompareMods(peer);
            var mode = ServerConfiguration.Instance.Config.ModCheck;
            bool isMaster = clientId == MasterClientId;
            if (isMaster ? !diff.MayHost(mode) : !diff.MayJoin(mode))
            {
                string list = string.Join(", ", diff.Missing.Select(m => m.Title).Concat(diff.Extra.Select(m => "not allowed: " + m.Title)));
                ServerLogger.Current.Warn($"[DedicatedServer] Player {clientId} refused (mods): {list}");
                _modsByPeerId.Remove(peer.Id);
                DisconnectForMods(peer, "Your mods differ from this server's colony.", diff.Missing.Concat(diff.Extra));
                return;
            }

            if (mode != ModCheckMode.Off && !diff.IsEmpty)
                ServerLogger.Current.Info($"[DedicatedServer] Player {clientId} plays with different mods ({diff.Missing.Count} missing, {diff.Extra.Count} additional).");

            _arriving.Remove(peer.Id, out var arriving);
            if (isMaster)
            {
                AssignMaster();
                return;
            }

            if (!_hostReady)
            {
                _preloading.Remove(_tokenByPeerId.GetValueOrDefault(peer.Id));
                Forward(peer, RelayProtocol.HostLost(false), 0, DeliveryMethod.ReliableOrdered);
                return;
            }

            ulong token = _tokenByPeerId.GetValueOrDefault(peer.Id);
            _preloading.Remove(token);
            if (_late.Remove(token))
                Forward(peer, RelayProtocol.Signal(RelayFrameType.ReloadRequired), 0, DeliveryMethod.ReliableOrdered);

            if (!_uploadByToken.ContainsKey(token))
            {
                _uploadTests[peer.Id] = (0, DateTime.MinValue);
                Forward(peer, RelayProtocol.Signal(RelayFrameType.UploadTest), 0, DeliveryMethod.ReliableOrdered);
            }

            SendToMaster(RelayProtocol.PeerEvent(RelayFrameType.PeerJoined, clientId));
            foreach (var (packet, channel, method) in arriving.packets)
                Forward(_masterPeer!, RelayProtocol.PeerData(RelayFrameType.FromPeer, clientId, packet), channel, method);
        }

        private void AnnounceServerInfo()
        {
            var arrived = _connectedPlayers.Values.Where(p => HasArrived(p.Connection)).ToList();
            int max = ServerConfiguration.Instance.Config.MaxLobbySize;
            string current = $"{max}:{string.Join(",", arrived.Select(p => p.Connection.Id).OrderBy(id => id))}";
            if (current == _announced)
                return;

            _announced = current;
            foreach (var player in arrived)
                Forward(player.Connection, RelayProtocol.ServerInfo(_sessionId, arrived.Count, max), 0, DeliveryMethod.ReliableOrdered);
        }

        private void CheckArrivals()
        {
            var now = DateTime.UtcNow;
            foreach (var player in _connectedPlayers.Values.ToList())
            {
                if (_arriving.TryGetValue(player.Connection.Id, out var arriving) && now >= arriving.deadlineUtc)
                {
                    ServerLogger.Current.Warn($"[DedicatedServer] Player {player.ClientID} did not report its mods in time.");
                    _arriving.Remove(player.Connection.Id);
                    player.Connection.Disconnect();
                }
            }
        }

        private void SendHostSettings()
        {
            var config = ServerConfiguration.Instance.Config;
            SendToMaster(RelayProtocol.HostSettings(config.HardSyncInterval, config.PauseOnDisconnect, config.GameTickRate));
        }

        private void AssignMaster()
        {
            SendHostSettings();
            var colony = ColonyProvider?.Invoke();
            SendToMaster(RelayProtocol.MasterAssigned(
                colony != null,
                colony == null ? string.Empty : Path.GetFileNameWithoutExtension(colony.Name),
                colony?.Data.Length ?? 0));

            if (colony == null)
                ServerLogger.Current.Warn("[DedicatedServer] The server holds no colony. Start it once with --save <file.sav>.");
        }

        private void OnPeerDisconnected(NetPeer peer, DisconnectInfo disconnectInfo)
        {
            if (RemoveManager(peer))
                return;
            if (!_clientIdByPeerId.TryGetValue(peer.Id, out ulong clientId))
                return;
            if (_connectedPlayers.TryGetValue(clientId, out var known) && known.Connection != peer)
                return;

            _clientIdByPeerId.Remove(peer.Id);
            _tokenByPeerId.Remove(peer.Id);
            _scoreByPeerId.Remove(peer.Id);
            _nameByPeerId.Remove(peer.Id);
            _discordByPeerId.Remove(peer.Id);
            _owesPassword.Remove(peer.Id);
            _uploadTests.Remove(peer.Id);
            Join.Forget(peer.Id);
            Admin.Forget(peer.Id);
            if (_chosenHostPeerId == peer.Id)
                _chosenHostPeerId = -1;
            bool arrived = _modsByPeerId.Remove(peer.Id);
            _arriving.Remove(peer.Id);
            _unreliableLimiter.Reset(peer.Id.ToString());
            _floodLimiter.Reset(peer.Id.ToString());
            _connectedPlayers.Remove(clientId);

            ServerLogger.Current.Info($"[DedicatedServer] Player left: ClientID={clientId}, Reason={disconnectInfo.Reason}");

            if (clientId != MasterClientId)
            {
                if (arrived)
                    SendToMaster(RelayProtocol.PeerEvent(RelayFrameType.PeerLeft, clientId));
                return;
            }

            byte[]? farewell = disconnectInfo.AdditionalData?.AvailableBytes > 0 ? disconnectInfo.AdditionalData.GetRemainingBytes() : null;
            bool aborted = RelayProtocol.IsFrame(farewell) && RelayProtocol.TypeOf(farewell!) == RelayFrameType.HostAborted;
            if (aborted)
            {
                ServerLogger.Current.Info(_hostReady ? "[DedicatedServer] The host left without saving." : "[DedicatedServer] The host could not load the colony; the slot is free again.");
                _masterFetchedColony = false;
            }

            ReleaseMaster(!aborted && disconnectInfo.Reason == DisconnectReason.RemoteConnectionClose && DateTime.UtcNow - _storedUtc < FreshSave);
        }

        private void Drop(NetPeer peer)
        {
            OnPeerDisconnected(peer, new DisconnectInfo { Reason = DisconnectReason.RemoteConnectionClose });
            peer.Disconnect();
        }

        private void DropClosedTunnels()
        {
            while (_web != null && _web.Closed.TryDequeue(out var end))
            {
                foreach (var player in _connectedPlayers.Values.Where(p => p.Connection.Port == end.Port && p.Connection.Address.Equals(end.Address)).ToList())
                    Drop(player.Connection);
            }
        }

        private void ReleaseMaster(bool savedBefore)
        {
            savedBefore &= _hostReady;
            bool loading = !_hostReady && _masterFetchedColony;

            _masterPeer = null;
            _hostReady = false;
            _masterFetchedColony = false;
            _upload.Reset();

            if (loading)
            {
                _reservedToken = _masterToken;
                _reservedUntilUtc = DateTime.UtcNow + LoadingSilence;
                ServerLogger.Current.Info("[DedicatedServer] Host is loading the colony; its slot is reserved.");
                return;
            }

            ElectHost(null, savedBefore);
        }

        private void ElectHost(NetPeer? except = null, bool savedBefore = false)
        {
            _reservedToken = 0;
            _takeoverDeadlineUtc = DateTime.MaxValue;

            if (ColonyProvider?.Invoke() == null)
            {
                foreach (var player in _connectedPlayers.Values.ToList())
                    player.Connection.Disconnect();
                return;
            }

            var successor = _connectedPlayers.Values
                .Where(p => p.Connection != except && p.Connection.ConnectionState == ConnectionState.Connected && HasArrived(p.Connection) && MayHost(p.Connection))
                .OrderByDescending(p => p.Connection.Id == _chosenHostPeerId)
                .ThenByDescending(p => p.Rank)
                .ThenBy(p => p.PingMs)
                .ThenBy(p => p.ClientID)
                .FirstOrDefault();
            if (successor == null)
            {
                if (except == null)
                    ReleasePlayersWhoCannotHost();
                return;
            }

            var peer = successor.Connection;
            _chosenHostPeerId = -1;
            _connectedPlayers.Remove(successor.ClientID);
            _connectedPlayers[MasterClientId] = NewPlayer(peer, true, MasterClientId);
            _clientIdByPeerId[peer.Id] = MasterClientId;
            _masterPeer = peer;
            _masterToken = _tokenByPeerId.GetValueOrDefault(peer.Id);
            _masterFetchedColony = false;
            NewUpload();
            _takeoverDeadlineUtc = DateTime.UtcNow + TakeoverTime;

            ServerLogger.Current.Info($"[DedicatedServer] Host left; player {successor.ClientID} takes over (score {successor.Score}), {_connectedPlayers.Count - 1} waiting.");

            bool keepWorld = savedBefore && ServerConfiguration.Instance.Config.KeepWorldOnTakeover;
            TakeOver(player => keepWorld && player.Connection != except);
        }

        private void TakeOver(Func<Player, bool> keep)
        {
            _preloading.Clear();
            _late.Clear();
            foreach (var player in Waiting())
            {
                if (!keep(player))
                    _preloading.Add(_tokenByPeerId.GetValueOrDefault(player.Connection.Id));
                Forward(player.Connection, RelayProtocol.HostLost(keep(player)), 0, DeliveryMethod.ReliableOrdered);
            }
            AssignMaster();
            foreach (var player in Waiting().Where(p => !keep(p)))
                SendColony(player.Connection, RelaySaveKind.ForTakeover);
        }

        private void ReleasePlayersWhoCannotHost()
        {
            foreach (var player in _connectedPlayers.Values.ToList())
            {
                if (!HasArrived(player.Connection) || MayHost(player.Connection))
                    continue;
                ServerLogger.Current.Warn($"[DedicatedServer] The host left and player {player.ClientID} cannot take over: mods are missing.");
                DisconnectForMods(player.Connection, "The host left and nobody has all mods of this colony.", CompareMods(player.Connection).Missing);
            }
        }

        private Player NewPlayer(NetPeer peer, bool isMaster, ulong clientId) =>
            new(peer, isMaster, clientId) { Score = _scoreByPeerId.GetValueOrDefault(peer.Id), Name = _nameByPeerId.GetValueOrDefault(peer.Id) ?? string.Empty, Upload = _uploadByToken.GetValueOrDefault(_tokenByPeerId.GetValueOrDefault(peer.Id)) };

        private void CheckHandover()
        {
            var now = DateTime.UtcNow;
            if (!ServerConfiguration.Instance.Config.PreferFastestHost || !_hostReady || _masterPeer == null
                || now < _nextHandoverUtc || now - _hostReadySinceUtc < HandoverDelay
                || !_connectedPlayers.TryGetValue(MasterClientId, out var master) || master.Score <= 0)
                return;

            var best = Waiting()
                .Where(p => now - p.ConnectedAtUtc >= HandoverDelay && p.Connection.ConnectionState == ConnectionState.Connected && MayHost(p.Connection))
                .OrderByDescending(p => p.Rank)
                .FirstOrDefault();
            if (best == null || best.Rank < master.Rank * HandoverAdvantage)
                return;

            _nextHandoverUtc = now + HandoverPause;
            ServerLogger.Current.Info($"[DedicatedServer] Player {best.ClientID} is faster (score {best.Score}, host {master.Score}); asking the host to hand over.");
            SendToMaster(RelayProtocol.Signal(RelayFrameType.HandOver));
        }

        private void OnHandedOver()
        {
            var peer = _masterPeer;
            if (peer == null || !_hostReady || _connectedPlayers.Count < 2)
                return;

            ulong clientId = (ulong)peer.Id + 2;
            _connectedPlayers.Remove(MasterClientId);
            _clientIdByPeerId[peer.Id] = clientId;
            _connectedPlayers[clientId] = NewPlayer(peer, false, clientId);
            _masterPeer = null;
            _hostReady = false;
            _upload.Reset();
            ElectHost(peer, DateTime.UtcNow - _storedUtc < FreshSave);
        }

        private IEnumerable<Player> Waiting() => _connectedPlayers.Values.Where(p => p.ClientID != MasterClientId && HasArrived(p.Connection)).ToList();

        private void CheckTakeover()
        {
            if (_connectedPlayers.Count == 0)
                return;

            if (_masterPeer == null)
            {
                if (_reservedToken == 0 || DateTime.UtcNow >= _reservedUntilUtc)
                    ElectHost();
            }
            else if (!_hostReady && DateTime.UtcNow >= _takeoverDeadlineUtc && _connectedPlayers.Count > 1)
            {
                ServerLogger.Current.Warn("[DedicatedServer] The new host did not become ready in time.");
                _takeoverDeadlineUtc = DateTime.MaxValue;
                _masterFetchedColony = false;
                _masterPeer.Disconnect();
            }
        }

        private void OnNetworkReceive(NetPeer peer, NetPacketReader reader, byte channelNumber, DeliveryMethod deliveryMethod)
        {
            if (_managers.TryGetValue(peer.Id, out var manager))
            {
                OnManagerMessage(peer, manager, reader.GetRemainingBytes());
                return;
            }

            if (!_clientIdByPeerId.TryGetValue(peer.Id, out ulong senderId) ||
                !_connectedPlayers.ContainsKey(senderId) ||
                !RelayAllowed)
            {
                return;
            }

            var config = ServerConfiguration.Instance.Config;
            bool fromMaster = senderId == MasterClientId;

            byte[] rawData = reader.GetRemainingBytes();
            if (rawData.Length == 0)
                return;

            int sizeCap = fromMaster
                ? MaxMasterMessageBytes
                : Math.Min(config.MaxPacketSize, config.MaxMessageSize);
            if (rawData.Length > sizeCap)
            {
                ServerLogger.Current.Warn($"[DedicatedServer] Disconnecting {senderId}: oversized packet ({rawData.Length}B).");
                peer.Disconnect();
                return;
            }

            if (config.VerbosePacketLogging)
                ServerLogger.Current.Info($"[DedicatedServer] Packet from {senderId}: Size={rawData.Length}B, Channel={channelNumber}, Method={deliveryMethod}");

            if (RelayProtocol.IsFrame(rawData) && RelayProtocol.TypeOf(rawData) == RelayFrameType.UploadTest)
            {
                OnUploadTest(peer, senderId, rawData.Length);
                return;
            }

            if (RelayProtocol.IsFrame(rawData) && RelayProtocol.TypeOf(rawData) == RelayFrameType.JoinProof)
            {
                OnJoinProof(peer, senderId, rawData);
                return;
            }

            if (RelayProtocol.IsFrame(rawData) && RelayProtocol.TypeOf(rawData) == RelayFrameType.ModsReply)
            {
                if (!_owesPassword.Contains(peer.Id) && _arriving.ContainsKey(peer.Id) && !HasArrived(peer))
                    OnModsReply(peer, senderId, rawData);
                return;
            }

            if (RelayProtocol.IsFrame(rawData) && HandleAdmin(peer, senderId, rawData))
                return;

            if (fromMaster && HasArrived(peer))
            {
                HandleMasterMessage(rawData, channelNumber, deliveryMethod);
                return;
            }

            if (deliveryMethod == DeliveryMethod.Unreliable)
            {
                if (!_unreliableLimiter.TryAcquire(peer.Id.ToString()))
                    return;
            }
            else if (!_floodLimiter.TryAcquire(peer.Id.ToString()))
            {
                ServerLogger.Current.Warn($"[DedicatedServer] Disconnecting {senderId}: reliable packet flood.");
                peer.Disconnect();
                return;
            }

            if (!HasArrived(peer))
            {
                if (!fromMaster && _arriving.TryGetValue(peer.Id, out var arriving) && arriving.packets.Count < MaxBufferedPackets)
                    arriving.packets.Add((rawData, channelNumber, deliveryMethod));
                return;
            }

            if (_masterPeer == null || !_hostReady)
                return;

            Forward(_masterPeer, RelayProtocol.PeerData(RelayFrameType.FromPeer, senderId, rawData), channelNumber, deliveryMethod);
        }

        private bool HandleAdmin(NetPeer peer, ulong clientId, byte[] frame)
        {
            var type = RelayProtocol.TypeOf(frame);
            if (type != RelayFrameType.AdminHello && type != RelayFrameType.AdminLogin && type != RelayFrameType.AdminRequest)
                return false;
            if (!HasArrived(peer) || !_floodLimiter.TryAcquire(peer.Id.ToString()))
                return true;

            switch (type)
            {
                case RelayFrameType.AdminHello:
                    Reply(Admin.Challenge(peer.Id, AddressOf(peer)));
                    break;

                case RelayFrameType.AdminLogin:
                    var result = Admin.Login(peer.Id, AddressOf(peer), frame);
                    ServerLogger.Current.Info($"[Admin] Login by player {clientId} from {peer.Address}: {result}");
                    Reply(RelayAdmin.Result(result));
                    break;

                case RelayFrameType.AdminRequest:
                    if (!Admin.TryOpen(peer.Id, frame, out string json))
                    {
                        ServerLogger.Current.Warn($"[Admin] Ignored an invalid request by player {clientId}.");
                        Reply(RelayAdmin.Result(AdminLoginResult.WrongPassword));
                        break;
                    }
                    if (Admin.Seal(peer.Id, AdminCommand?.Invoke(clientId, json) ?? "{}") is { } reply)
                        Reply(reply);
                    break;
            }
            return true;

            void Reply(byte[] data) => Forward(peer, data, 0, DeliveryMethod.ReliableOrdered);
        }

        public bool Kick(ulong clientId)
        {
            if (clientId == MasterClientId || !_connectedPlayers.TryGetValue(clientId, out var player))
                return false;
            player.Connection.Disconnect(Refusal(RelayRejectCode.Kicked, "You were removed from the server."));
            return true;
        }

        public ulong DiscordIdOf(Player player) => _discordByPeerId.GetValueOrDefault(player.Connection.Id).id;

        public string DiscordNameOf(Player player) => _discordByPeerId.GetValueOrDefault(player.Connection.Id).name ?? string.Empty;

        // Ids that were added by hand get their name when the player joins
        private static void RememberDiscordName(ulong id, string name)
        {
            var list = ServerConfiguration.Instance.Config.Whitelist;
            if (name.Length == 0 || !list.TryGetValue(id.ToString(), out string? known) || known == name)
                return;
            list[id.ToString()] = name;
            try { ServerConfiguration.Instance.SaveValues("Whitelist"); }
            catch (Exception ex) { ServerLogger.Current.Warn($"[DedicatedServer] Could not store a Discord name: {ex.Message}"); }
        }

        public void DisconnectBanned()
        {
            foreach (var player in _connectedPlayers.Values.ToList())
            {
                if (ServerConfiguration.Instance.Config.Banlist.ContainsKey(DiscordIdOf(player).ToString()))
                    player.Connection.Disconnect(Refusal(RelayRejectCode.Banned, RefusalText(RelayRejectCode.Banned)));
            }
        }

        public bool RequestHandover(ulong clientId)
        {
            if (!_hostReady || clientId == MasterClientId || !_connectedPlayers.TryGetValue(clientId, out var player)
                || !HasArrived(player.Connection) || !MayHost(player.Connection))
                return false;

            _chosenHostPeerId = player.Connection.Id;
            _nextHandoverUtc = DateTime.UtcNow + HandoverPause;
            SendToMaster(RelayProtocol.Signal(RelayFrameType.HandOver));
            return true;
        }

        public void WarnOfRestart(int minutes)
        {
            foreach (var player in _connectedPlayers.Values.Where(p => HasArrived(p.Connection)))
                Forward(player.Connection, RelayProtocol.RestartWarning(minutes), 0, DeliveryMethod.ReliableOrdered);
        }

        public bool RequestSave()
        {
            if (!_hostReady || _masterPeer == null)
                return false;
            SendToMaster(RelayProtocol.Signal(RelayFrameType.SaveNow));
            return true;
        }

        public void DisconnectEveryone(RelayRejectCode code, string english)
        {
            _hostReady = false;
            _masterFetchedColony = false;
            foreach (var player in _connectedPlayers.Values.ToList())
            {
                _modsByPeerId.Remove(player.Connection.Id);
                player.Connection.Disconnect(Refusal(code, english));
            }
        }

        private void HandleMasterMessage(byte[] data, byte channelNumber, DeliveryMethod deliveryMethod)
        {
            if (!RelayProtocol.IsFrame(data))
                return;

            switch (RelayProtocol.TypeOf(data))
            {
                case RelayFrameType.ToPeer:
                    if (RelayProtocol.TryReadPeerData(data, out ulong target, out byte[] payload)
                        && target != MasterClientId
                        && _connectedPlayers.TryGetValue(target, out var player))
                    {
                        Forward(player.Connection, payload, channelNumber, deliveryMethod);
                    }
                    break;

                case RelayFrameType.KickPeer:
                    if (data.Length >= RelayProtocol.PeerHeaderSize)
                    {
                        ulong kicked = BitConverter.ToUInt64(data, RelayProtocol.HeaderSize);
                        if (kicked != MasterClientId && _connectedPlayers.TryGetValue(kicked, out var victim))
                            victim.Connection.Disconnect();
                    }
                    break;

                case RelayFrameType.HostReady:
                    _hostReady = true;
                    _reservedToken = 0;
                    _takeoverDeadlineUtc = DateTime.MaxValue;
                    _hostReadySinceUtc = DateTime.UtcNow;
                    _waitForPlayers = true;
                    HostStarted?.Invoke();
                    foreach (var waiting in Waiting())
                    {
                        if (!_preloading.Contains(_tokenByPeerId.GetValueOrDefault(waiting.Connection.Id)))
                            Forward(waiting.Connection, RelayProtocol.Signal(RelayFrameType.HostChanged), 0, DeliveryMethod.ReliableOrdered);
                        SendToMaster(RelayProtocol.PeerEvent(RelayFrameType.PeerJoined, waiting.ClientID));
                    }
                    ServerLogger.Current.Info("[DedicatedServer] Host is ready; players can join.");
                    break;

                case RelayFrameType.HostCrashed:
                    ServerLogger.Current.Warn("[DedicatedServer] The host's game crashed.");
                    _storedUtc = DateTime.MinValue;
                    _masterPeer?.Disconnect();
                    break;

                case RelayFrameType.HandedOver:
                    OnHandedOver();
                    break;

                case RelayFrameType.SaveRequest:
                    SendColonyToMaster();
                    break;

                case RelayFrameType.SaveBegin:
                case RelayFrameType.SaveData:
                    if (!_upload.InProgress)
                        _uploadBeganUtc = DateTime.UtcNow;
                    if (_hostReady && _upload.Accept(data, out string name, out byte[] save))
                    {
                        if (save.Length >= 8 * RelayProtocol.SaveChunkBytes)
                            StoreUploadRate(_masterPeer!, save.Length - RelayProtocol.SaveChunkBytes, DateTime.UtcNow - _uploadBeganUtc);
                        if (SaveHeader.TryRead(save) == null)
                        {
                            ServerLogger.Current.Warn($"[DedicatedServer] Ignored an upload by the host that is no save ({save.Length} bytes).");
                            break;
                        }
                        ServerLogger.Current.Info($"[DedicatedServer] Received colony '{name}' from the host ({save.Length} bytes).");
                        ColonyReceived?.Invoke(new SaveFile(name + ".sav", save));
                        SendToMaster(RelayProtocol.SaveStored(_upload.Id));
                        _storedUpload = _upload.Id;
                        _storedUtc = DateTime.UtcNow;
                        foreach (ulong waiting in _deliveries.Keys.ToList())
                            Deliver(waiting);
                    }
                    break;

                case RelayFrameType.DeliverSave:
                    if (data.Length == RelayProtocol.PeerHeaderSize + 4)
                    {
                        ulong receiver = BitConverter.ToUInt64(data, RelayProtocol.HeaderSize);
                        int id = BitConverter.ToInt32(data, RelayProtocol.PeerHeaderSize);
                        _deliveries[receiver] = (id, DateTime.UtcNow);
                        if (_storedUpload >= id)
                            Deliver(receiver);
                    }
                    break;

                default:
                    ServerLogger.Current.Warn($"[DedicatedServer] Unknown frame from the host: {RelayProtocol.TypeOf(data)}");
                    break;
            }
        }

        private void NewUpload()
        {
            _upload = new RelaySaveAssembler((int)Math.Min(ServerConfiguration.Instance.Config.MaxSaveBytes, int.MaxValue / 2));
            _storedUpload = 0;
            _deliveries.Clear();
        }

        private void SendColonyToMaster()
        {
            if (_masterPeer == null || !SendColony(_masterPeer, RelaySaveKind.Colony))
                return;
            _masterFetchedColony = true;
            ServerLogger.Current.Info("[DedicatedServer] Sending the colony to the host.");
        }

        private bool SendColony(NetPeer peer, RelaySaveKind kind)
        {
            var colony = ColonyProvider?.Invoke();
            if (colony == null || peer.ConnectionState != ConnectionState.Connected)
                return false;

            int index = 0;
            foreach (byte[] frame in RelayProtocol.SaveFrames(Path.GetFileNameWithoutExtension(colony.Name), colony.Data, ++_sentSaves, kind))
                peer.Send(frame, RelayProtocol.SaveChannel(index++), DeliveryMethod.ReliableOrdered);
            return true;
        }

        private void Deliver(ulong clientId)
        {
            _deliveries.Remove(clientId);
            if (clientId != MasterClientId && _connectedPlayers.TryGetValue(clientId, out var player))
                SendColony(player.Connection, RelaySaveKind.FromHost);
        }

        private void CheckHostAlive()
        {
            if (_masterPeer == null || !_hostReady)
                return;

            int limit = ServerConfiguration.Instance.Config.HostTimeoutSeconds * 1000;
            if (_masterPeer.TimeSinceLastPacket < limit)
                return;

            ServerLogger.Current.Warn($"[DedicatedServer] No sign of life from the host for {_masterPeer.TimeSinceLastPacket / 1000:0.0} s.");
            _masterPeer.Disconnect();
        }

        private void CheckDeliveries()
        {
            var now = DateTime.UtcNow;
            foreach (var (clientId, entry) in _deliveries.ToList())
            {
                if (now - entry.sinceUtc < DeliveryTimeout || (_upload.InProgress && now - _upload.LastProgressUtc < DeliveryTimeout))
                    continue;
                _deliveries.Remove(clientId);
                ServerLogger.Current.Warn($"[DedicatedServer] No save arrived for player {clientId}; the host sends it directly.");
                SendToMaster(RelayProtocol.PeerEvent(RelayFrameType.DeliverFailed, clientId));
            }

            if (!_waitForPlayers || !_hostReady)
                return;
            bool timeUp = now - _hostReadySinceUtc >= PreloadTime;
            if (_preloading.Count > 0 && !timeUp)
                return;

            _waitForPlayers = false;
            foreach (var player in Waiting())
                if (_preloading.Remove(_tokenByPeerId.GetValueOrDefault(player.Connection.Id)))
                    Forward(player.Connection, RelayProtocol.Signal(RelayFrameType.HostChanged), 0, DeliveryMethod.ReliableOrdered);
            _late.UnionWith(_preloading);
            _preloading.Clear();
            SendToMaster(RelayProtocol.Signal(RelayFrameType.PlayersBack));
        }

        private void SendToMaster(byte[] frame)
        {
            if (_masterPeer != null)
                Forward(_masterPeer, frame, 0, DeliveryMethod.ReliableOrdered);
        }

        private static void Forward(NetPeer to, byte[] data, byte channelNumber, DeliveryMethod deliveryMethod)
        {
            if (to.ConnectionState != ConnectionState.Connected)
                return;

            if (deliveryMethod == DeliveryMethod.Unreliable && data.Length > to.GetMaxSinglePacketSize(DeliveryMethod.Unreliable))
                deliveryMethod = DeliveryMethod.ReliableUnordered;

            to.Send(data, channelNumber, deliveryMethod);
        }

        private void CreateLimiters(int perSecond)
        {
            int rate = Math.Max(1, perSecond);
            _unreliableLimiter = new RateLimiter(capacity: rate, refillPerSecond: rate);
            _floodLimiter = new RateLimiter(capacity: rate * ReliableBurstFactor, refillPerSecond: rate * 2);
        }

        private void OnNetworkReceiveUnconnected(IPEndPoint remoteEndPoint, NetPacketReader reader, UnconnectedMessageType messageType)
        {
            if (_server == null) return;
            var config = ServerConfiguration.Instance.Config;
            try
            {
                if (reader.AvailableBytes > config.MaxPacketSize) return;
                string req = reader.GetString();
                if (req == RelayProtocol.LoadingKey)
                {
                    if (_reservedToken != 0 && reader.AvailableBytes == sizeof(ulong) && reader.GetULong() == _reservedToken)
                        _reservedUntilUtc = DateTime.UtcNow + LoadingSilence;
                }
                else if (req == DiscoveryRequestKey && config.DiscoveryEnabled)
                {
                    // Optional discovery token.
                    if (!string.IsNullOrEmpty(config.DiscoveryToken))
                    {
                        if (reader.AvailableBytes <= 0) return;
                        string token = reader.GetString();
                        if (token != config.DiscoveryToken) return;
                    }

                    var writer = new NetDataWriter();
                    writer.Put(DiscoveryResponseKey);
                    writer.Put(config.ServerName);
                    writer.Put(_worldName);
                    writer.Put(_cycle);
                    writer.Put(_connectedPlayers.Count);
                    writer.Put(config.MaxLobbySize);
                    writer.Put(config.Port);
                    _server.SendUnconnectedMessage(writer, remoteEndPoint);
                }
            }
            catch
            {
                // Ignore malformed unconnected UDP probes
            }
        }

        private void OnNetworkError(IPEndPoint endPoint, SocketError socketError)
        {
            ServerLogger.Current.Warn($"[DedicatedServer] Network error from {endPoint}: {socketError}");
        }

        public override void Update()
        {
            if (_server == null)
                return;

            _server.PollEvents();
            DropClosedTunnels();
            _server.TriggerUpdate();
            CheckManagers();
            CheckArrivals();
            AnnounceServerInfo();
            CheckHostAlive();
            CheckDeliveries();
            CheckTakeover();
            CheckHandover();
        }

        public override void Stop()
        {
            if (_server == null)
                return;

            _server.DisconnectAll();
            _web?.Dispose();
            _web = null;
            _server.Stop();
            _server = null;
            _listener = null;
            _managers.Clear();
            _connectedPlayers.Clear();
            _clientIdByPeerId.Clear();
            _tokenByPeerId.Clear();
            _scoreByPeerId.Clear();
            _modsByPeerId.Clear();
            _nameByPeerId.Clear();
            _discordByPeerId.Clear();
            _owesPassword.Clear();
            _uploadTests.Clear();
            _deliveries.Clear();
            _preloading.Clear();
            _late.Clear();
            _arriving.Clear();
            _masterPeer = null;
            _hostReady = false;
            _reservedToken = 0;
            ServerLogger.Current.Info("[DedicatedServer] LiteNetLib server stopped.");
        }

        public override bool IsRunning()
        {
            return _server != null && _server.IsRunning;
        }

        public override bool IsPaused => _paused;

        /// <summary>Packet processing disabled while paused. Internal for tests.</summary>
        internal bool RelayAllowed => !_paused;

        /// <summary>Pause packet processing while empty. Still poll events so a join can resume.</summary>
        public override void SetPaused(bool paused) => _paused = paused;

        /// <summary>PauseWhenEmpty && no players => paused. Internal for tests.</summary>
        internal static bool ComputePaused(bool pauseWhenEmpty, int playerCount) => pauseWhenEmpty && playerCount <= 0;

        /// <summary>Re-read live config without restarting socket or dropping players.</summary>
        public override void ReloadConfiguration()
        {
            if (_server == null) return;
            var config = ServerConfiguration.Instance.Config;
            config.Sanitize();

            int timeoutMs = Math.Max(5, config.TimeoutSeconds) * 1000;
            _server.DisconnectTimeout = timeoutMs;
            _server.BroadcastReceiveEnabled = config.DiscoveryEnabled;
            CreateLimiters(config.RateLimitMessagesPerSecond);
            SendHostSettings();
            // Ip/Port/Transport require Stop+Start (not preserving players) — not applied here.
        }

        public override Dictionary<ulong, Player> GetPlayers()
        {
            return _connectedPlayers;
        }
    }
}
