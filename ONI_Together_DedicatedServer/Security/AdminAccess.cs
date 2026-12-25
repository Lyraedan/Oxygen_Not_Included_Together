using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using Shared.Networking.Dedicated;

namespace ONI_Together_DedicatedServer.Security
{
    public sealed class AdminAccess
    {
        private const int MaxFailures = 5;
        private const int MaxTrackedAddresses = 4096;
        private static readonly TimeSpan LockTime = TimeSpan.FromMinutes(5);

        private sealed class Session
        {
            public byte[] Nonce = Array.Empty<byte>();
            public byte[]? Key;
            public long LastCounter;
            public long Sent;
        }

        private readonly Dictionary<int, Session> _sessions = new();
        private readonly Dictionary<IPAddress, (int count, DateTime untilUtc)> _failures = new();
        private byte[]? _salt;
        private byte[]? _key;

        internal Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;

        public bool Enabled => _key != null;

        public static bool IsAcceptable(string? password) => password != null && password.Length >= RelayAdmin.MinPasswordLength;

        public static (string salt, string key) Create(string password)
        {
            byte[] salt = RelayAdmin.RandomBytes(RelayAdmin.SaltBytes);
            return (Convert.ToBase64String(salt), Convert.ToBase64String(RelayAdmin.DeriveKey(password, salt, RelayAdmin.Iterations)));
        }

        public void Configure(string? salt, string? key)
        {
            _salt = _key = null;
            _sessions.Clear();
            if (string.IsNullOrWhiteSpace(salt) || string.IsNullOrWhiteSpace(key))
                return;

            try
            {
                byte[] saltBytes = Convert.FromBase64String(salt);
                byte[] keyBytes = Convert.FromBase64String(key);
                if (saltBytes.Length != RelayAdmin.SaltBytes || keyBytes.Length != RelayAdmin.MacBytes)
                    return;
                _salt = saltBytes;
                _key = keyBytes;
            }
            catch (FormatException)
            {
            }
        }

        public byte[] Challenge(int peerId, IPAddress address)
        {
            if (!Enabled)
                return RelayAdmin.Result(AdminLoginResult.Disabled);
            if (IsLocked(address))
                return RelayAdmin.Result(AdminLoginResult.Locked);

            var session = new Session { Nonce = RelayAdmin.RandomBytes(RelayAdmin.NonceBytes) };
            _sessions[peerId] = session;
            return RelayAdmin.Challenge(_salt!, RelayAdmin.Iterations, session.Nonce);
        }

        public AdminLoginResult Login(int peerId, IPAddress address, byte[] frame)
        {
            if (!Enabled)
                return AdminLoginResult.Disabled;
            if (IsLocked(address))
                return AdminLoginResult.Locked;

            bool known = _sessions.Remove(peerId, out var session) && session!.Key == null;
            if (known && RelayAdmin.TryReadLogin(frame, out byte[] clientNonce, out byte[] proof)
                && RelayAdmin.Same(proof, RelayAdmin.Proof(_key!, "login", session!.Nonce, clientNonce)))
            {
                session.Key = RelayAdmin.SessionKey(_key!, session.Nonce, clientNonce);
                _sessions[peerId] = session;
                _failures.Remove(address);
                return AdminLoginResult.Ok;
            }

            return RecordFailure(address) ? AdminLoginResult.Locked : AdminLoginResult.WrongPassword;
        }

        public bool TryOpen(int peerId, byte[] frame, out string json)
        {
            json = string.Empty;
            if (!_sessions.TryGetValue(peerId, out var session) || session.Key == null
                || !RelayAdmin.TryOpen(frame, session.Key, session.LastCounter, out long counter, out json))
                return false;
            session.LastCounter = counter;
            return true;
        }

        public byte[]? Seal(int peerId, string json)
        {
            return _sessions.TryGetValue(peerId, out var session) && session.Key != null
                ? RelayAdmin.Sealed(RelayFrameType.AdminReply, session.Key, ++session.Sent, json)
                : null;
        }

        public void Forget(int peerId) => _sessions.Remove(peerId);

        private bool IsLocked(IPAddress address) =>
            _failures.TryGetValue(address, out var entry) && entry.count >= MaxFailures && Now() < entry.untilUtc;

        private bool RecordFailure(IPAddress address)
        {
            if (_failures.Count >= MaxTrackedAddresses)
            {
                foreach (var old in new List<IPAddress>(_failures.Keys))
                    if (Now() >= _failures[old].untilUtc)
                        _failures.Remove(old);
            }

            int count = _failures.TryGetValue(address, out var entry) && Now() < entry.untilUtc ? entry.count + 1 : 1;
            _failures[address] = (count, Now() + LockTime);
            return count >= MaxFailures;
        }
    }
}
