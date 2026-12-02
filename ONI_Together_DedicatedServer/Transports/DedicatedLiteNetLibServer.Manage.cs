using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using LiteNetLib;
using Newtonsoft.Json.Linq;
using ONI_Together_DedicatedServer.Logging;
using ONI_Together_DedicatedServer.ONI;
using Shared.Networking.Dedicated;

namespace ONI_Together_DedicatedServer.Transports
{
    public partial class DedicatedLiteNetLibServer
    {
        private const int MaxManagers = 64;
        private const int MaxManagersPerAddress = 16;

        private sealed class Manager
        {
            public DateTime DeadlineUtc = DateTime.MaxValue;
            public IPAddress Address = IPAddress.None;
            public bool LoggedIn;
            public RelaySaveAssembler? Upload;
            public DateTime UploadSinceUtc;
            public string UploadName = string.Empty;
            public byte[] UploadHash = Array.Empty<byte>();
            public bool Joined, AskedMods;
            public List<string>? WantedMods;
        }

        private readonly Dictionary<int, Manager> _managers = new();
        private int _sentDownloads;
        private static readonly TimeSpan ModTransferTime = TimeSpan.FromMinutes(5);

        internal TimeSpan ManagerLoginTime { get; set; } = TimeSpan.FromSeconds(60);
        internal TimeSpan UploadTimeout { get; set; } = TimeSpan.FromSeconds(30);
        internal int ManagerCount => _managers.Count;

        public Func<string, byte[], string>? StoreUpload { get; set; }
        public Func<string, SaveFile?>? ReadStored { get; set; }

        private void AcceptManager(ConnectionRequest request)
        {
            var address = AddressOf(request.RemoteEndPoint);
            if (request.Data.AvailableBytes != sizeof(int) || request.Data.GetInt() != RelayProtocol.Version)
            {
                Refuse(request, RelayRejectCode.Version, "Your ONI Together version does not fit this server. Update the older one.", new[] { RelayProtocol.Version.ToString() });
                return;
            }

            if (_managers.Count >= MaxManagers || _managers.Values.Count(m => m.Address.Equals(address)) >= MaxManagersPerAddress)
            {
                Refuse(request, RelayRejectCode.ServerFull, "Too many management connections.");
                return;
            }

            var peer = request.Accept();
            if (peer != null)
                _managers[peer.Id] = new Manager { Address = address, DeadlineUtc = DateTime.UtcNow + ManagerLoginTime };
        }

        private void OnManagerConnected(NetPeer peer)
        {
            var config = ServerConfiguration.Instance.Config;
            var colony = ColonyProvider?.Invoke();
            Forward(peer, new ManageInfoFrame
            {
                ServerName = config.ServerName,
                Colony = colony == null ? string.Empty : System.IO.Path.GetFileNameWithoutExtension(colony.Name),
                Cycle = colony == null ? 0 : SaveHeader.TryRead(colony.Data)?.DisplayCycle ?? 0,
                Players = _connectedPlayers.Count,
                MaxPlayers = config.MaxLobbySize,
                HasPassword = Admin.Enabled,
                NeedsJoinPassword = Join.Enabled
            }.ToBytes(), 0, DeliveryMethod.ReliableOrdered);
        }

        private bool RemoveManager(NetPeer peer)
        {
            if (!_managers.Remove(peer.Id))
                return false;
            Admin.Forget(peer.Id);
            Join.Forget(peer.Id);
            _floodLimiter.Reset(peer.Id.ToString());
            return true;
        }

        private void CheckManagers()
        {
            if (_managers.Count == 0)
                return;

            var now = DateTime.UtcNow;
            foreach (var (id, manager) in _managers.ToList())
            {
                if (!manager.LoggedIn && now >= manager.DeadlineUtc)
                    _server?.GetPeerById(id)?.Disconnect();
                else if (manager.Upload != null && now - (manager.Upload.LastProgressUtc > manager.UploadSinceUtc ? manager.Upload.LastProgressUtc : manager.UploadSinceUtc) > UploadTimeout)
                    manager.Upload = null;
            }
        }

        private void OnManagerMessage(NetPeer peer, Manager manager, byte[] data)
        {
            if (!RelayProtocol.IsFrame(data) || data.Length > MaxMasterMessageBytes)
            {
                peer.Disconnect();
                return;
            }

            var type = RelayProtocol.TypeOf(data);
            if (type == RelayFrameType.SaveBegin || type == RelayFrameType.SaveData)
            {
                if (manager.LoggedIn && manager.Upload != null && manager.Upload.Accept(data, out _, out byte[] save))
                    FinishUpload(peer, manager, save);
                return;
            }

            if (!_floodLimiter.TryAcquire(peer.Id.ToString()))
            {
                peer.Disconnect();
                return;
            }

            switch (type)
            {
                case RelayFrameType.AdminHello:
                    LogOut(manager);
                    Reply(Admin.Challenge(peer.Id, manager.Address));
                    break;

                case RelayFrameType.AdminLogin:
                    LogOut(manager);
                    var result = Admin.Login(peer.Id, manager.Address, data);
                    manager.LoggedIn = result == AdminLoginResult.Ok;
                    ServerLogger.Current.Info($"[Admin] Login from {manager.Address}: {result}");
                    Reply(RelayAdmin.Result(result));
                    break;

                case RelayFrameType.AdminRequest:
                    if (!manager.LoggedIn || !Admin.TryOpen(peer.Id, data, out string json))
                    {
                        Reply(RelayAdmin.Result(AdminLoginResult.WrongPassword));
                        break;
                    }
                    OnManagerRequest(peer, manager, json);
                    break;

                case RelayFrameType.ModRequest:
                    if (manager.AskedMods || manager.WantedMods != null || !RelayProtocol.TryReadModRequest(data, out _, out List<string> ids))
                        break;
                    if (!Join.Enabled || manager.Joined)
                    {
                        AskMods(peer, manager, ids);
                        break;
                    }
                    byte[] challenge = Join.Challenge(peer.Id, manager.Address);
                    if (RelayProtocol.TypeOf(challenge) != RelayFrameType.AdminChallenge)
                    {
                        peer.Disconnect(Refusal(RelayRejectCode.JoinLocked, "Too many wrong passwords. Try again in five minutes."));
                        break;
                    }
                    manager.WantedMods = ids;
                    Reply(challenge.As(RelayFrameType.JoinChallenge));
                    break;

                case RelayFrameType.JoinProof:
                    if (manager.WantedMods == null)
                        break;
                    var joined = Join.Login(peer.Id, manager.Address, data);
                    if (joined != AdminLoginResult.Ok && joined != AdminLoginResult.Disabled)
                    {
                        peer.Disconnect(Refusal(joined == AdminLoginResult.Locked ? RelayRejectCode.JoinLocked : RelayRejectCode.JoinPassword, "Wrong join password."));
                        break;
                    }
                    manager.Joined = true;
                    AskMods(peer, manager, manager.WantedMods);
                    break;
            }

            void Reply(byte[] frame) => Forward(peer, frame, 0, DeliveryMethod.ReliableOrdered);
        }

        // The host's game sends the files, the server only passes them on
        private void AskMods(NetPeer peer, Manager manager, List<string> ids)
        {
            manager.AskedMods = true;
            manager.WantedMods = null;
            manager.DeadlineUtc = DateTime.UtcNow + ModTransferTime;
            if (_masterPeer == null || !_hostReady || ids.Count == 0)
            {
                Forward(peer, RelayProtocol.PeerData(RelayFrameType.ModData, 0, Array.Empty<byte>()), 0, DeliveryMethod.ReliableOrdered);
                return;
            }
            ServerLogger.Current.Info($"[DedicatedServer] {manager.Address} asks the host for mods: {string.Join(", ", ids.Select(RelayProtocol.Plain))}");
            SendToMaster(RelayProtocol.ModRequest((ulong)peer.Id, ids));
        }

        private void PassModData(byte[] data, byte channelNumber)
        {
            if (!RelayProtocol.TryReadPeerData(data, out ulong target, out byte[] payload) || target > int.MaxValue || !_managers.TryGetValue((int)target, out var manager) || !manager.AskedMods)
                return;
            if (payload.Length > 0 && (!RelayProtocol.IsFrame(payload) || RelayProtocol.TypeOf(payload) is not (RelayFrameType.SaveBegin or RelayFrameType.SaveData)))
                return;
            if (_server?.GetPeerById((int)target) is { } peer)
                Forward(peer, payload.Length > 0 ? payload : data, channelNumber, DeliveryMethod.ReliableOrdered);
        }

        private void LogOut(Manager manager)
        {
            if (!manager.LoggedIn)
                return;
            manager.LoggedIn = false;
            manager.Upload = null;
            manager.DeadlineUtc = DateTime.UtcNow + ManagerLoginTime;
        }

        private void OnManagerRequest(NetPeer peer, Manager manager, string json)
        {
            JObject? request = null;
            try { request = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { }

            string value = request?["value"]?.ToString() ?? string.Empty;
            switch (request?["cmd"]?.ToString())
            {
                case "upload":
                    ReplySealed(peer, BeginUpload(manager, request["key"]?.ToString() ?? string.Empty, value));
                    break;

                case "download":
                    var save = ReadStored?.Invoke(value);
                    if (save == null)
                    {
                        ReplySealed(peer, "invalid");
                        break;
                    }
                    ServerLogger.Current.Info($"[Admin] {manager.Address} downloads {value}");
                    ReplySealed(peer, "download", new JObject
                    {
                        ["name"] = System.IO.Path.GetFileNameWithoutExtension(save.Name),
                        ["size"] = save.Data.Length,
                        ["hash"] = Convert.ToHexString(SHA256.HashData(save.Data)),
                    });
                    int index = 0;
                    foreach (byte[] frame in RelayProtocol.SaveFrames(save.Name, save.Data, ++_sentDownloads, RelaySaveKind.Download))
                        peer.Send(frame, RelayProtocol.SaveChannel(index++), DeliveryMethod.ReliableOrdered);
                    break;

                default:
                    if (Admin.Seal(peer.Id, AdminCommand?.Invoke(0, json) ?? "{}") is { } reply)
                        Forward(peer, reply, 0, DeliveryMethod.ReliableOrdered);
                    break;
            }
        }

        private string BeginUpload(Manager manager, string name, string value)
        {
            string[] parts = value.Split(':');
            if (parts.Length != 2 || !int.TryParse(parts[0], out int size) || size <= 0 || size > SaveFile.MaxSaveBytes || parts[1].Length != 64)
                return "invalid";

            byte[] hash;
            try { hash = Convert.FromHexString(parts[1]); }
            catch (FormatException) { return "invalid"; }

            if (_managers.Values.Any(m => m.Upload != null))
                return "busy";

            manager.Upload = new RelaySaveAssembler(size);
            manager.UploadSinceUtc = DateTime.UtcNow;
            manager.UploadName = RelayProtocol.SanitizeColonyName(name);
            manager.UploadHash = hash;
            return "upload";
        }

        private void FinishUpload(NetPeer peer, Manager manager, byte[] save)
        {
            manager.Upload = null;
            string result = "invalid";
            if (CryptographicOperations.FixedTimeEquals(SHA256.HashData(save), manager.UploadHash) && SaveHeader.TryRead(save) != null)
            {
                result = StoreUpload?.Invoke(manager.UploadName, save) ?? "failed";
                ServerLogger.Current.Info($"[Admin] {manager.Address} uploaded {manager.UploadName} ({save.Length} B): {result}");
            }
            ReplySealed(peer, result);
        }

        private void ReplySealed(NetPeer peer, string result, JObject? transfer = null)
        {
            var state = JObject.Parse(AdminCommand?.Invoke(0, new JObject { ["cmd"] = "refresh" }.ToString()) ?? "{}");
            state["result"] = result;
            if (transfer != null)
                state["transfer"] = transfer;
            if (Admin.Seal(peer.Id, state.ToString(Newtonsoft.Json.Formatting.None)) is { } frame)
                Forward(peer, frame, 0, DeliveryMethod.ReliableOrdered);
        }
    }
}
