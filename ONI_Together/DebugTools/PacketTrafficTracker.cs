using System;
using System.Collections.Generic;
using System.Reflection;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.OxySync.OxyRecon;
using ONI_Together.Networking.OxySync.Packets;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using Shared.Interfaces.Networking;
using Shared.OxySync;
using UnityEngine;

namespace ONI_Together.DebugTools
{
    /// <summary>
    /// Counts logical packets (after unwrapping bulk/host-broadcast transport wrappers)
    /// per source, packet type and send mode, with a rolling one-second window.
    /// </summary>
    internal sealed class PacketTrafficTracker
    {
        internal enum SourceCategory : byte
        {
            Packet = 0,
            OxySync = 1,
            OxyRecon = 2,
        }

        internal enum TrafficModeKind : byte
        {
            Unknown = 0,
            Exact = 1,
            Inferred = 2,
            Bulk = 3,
        }

        internal readonly struct TrafficModeValue : IEquatable<TrafficModeValue>
        {
            public readonly TrafficModeKind Kind;
            public readonly int Value;

            private TrafficModeValue(TrafficModeKind kind, int value)
            {
                Kind = kind;
                Value = value;
            }

            public static readonly TrafficModeValue Unknown = new TrafficModeValue(TrafficModeKind.Unknown, 0);

            public static TrafficModeValue Exact(PacketSendMode mode)
                => new TrafficModeValue(TrafficModeKind.Exact, (int)mode);

            public static TrafficModeValue Inferred(PacketSendMode mode)
                => new TrafficModeValue(TrafficModeKind.Inferred, (int)mode);

            public static TrafficModeValue Bulk(uint intervalMs)
                => new TrafficModeValue(TrafficModeKind.Bulk, intervalMs > int.MaxValue ? int.MaxValue : (int)intervalMs);

            public bool IsInferred => Kind == TrafficModeKind.Inferred;

            public bool Equals(TrafficModeValue other)
                => Kind == other.Kind && Value == other.Value;

            public override bool Equals(object obj)
                => obj is TrafficModeValue other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    return (int)Kind * 397 ^ Value;
                }
            }
        }

        private const byte RpcNone = 0;
        private const byte RpcSyncVar = 1;
        private const byte RpcSyncVarBatch = 2;
        private const byte RpcCommand = 3;
        private const byte RpcClientRpc = 4;
        private const byte RpcTargetRpc = 5;

        private readonly struct TrafficKey : IEquatable<TrafficKey>
        {
            public readonly SourceCategory Category;
            public readonly Type BehaviourType;
            public readonly Type PacketType;
            public readonly byte RpcKind;
            public readonly int MethodHash;
            public readonly int UnresolvedNetId;
            public readonly int UnresolvedBehaviourId;
            public readonly TrafficModeValue Mode;

            public TrafficKey(SourceCategory category, Type behaviourType, Type packetType,
                byte rpcKind, int methodHash, int unresolvedNetId, int unresolvedBehaviourId,
                TrafficModeValue mode)
            {
                Category = category;
                BehaviourType = behaviourType;
                PacketType = packetType;
                RpcKind = rpcKind;
                MethodHash = methodHash;
                UnresolvedNetId = unresolvedNetId;
                UnresolvedBehaviourId = unresolvedBehaviourId;
                Mode = mode;
            }

            public bool Equals(TrafficKey other)
            {
                return Category == other.Category
                    && BehaviourType == other.BehaviourType
                    && PacketType == other.PacketType
                    && RpcKind == other.RpcKind
                    && MethodHash == other.MethodHash
                    && UnresolvedNetId == other.UnresolvedNetId
                    && UnresolvedBehaviourId == other.UnresolvedBehaviourId
                    && Mode.Equals(other.Mode);
            }

            public override bool Equals(object obj) => obj is TrafficKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = (int)Category;
                    hash = hash * 397 ^ (BehaviourType != null ? BehaviourType.GetHashCode() : 0);
                    hash = hash * 397 ^ (PacketType != null ? PacketType.GetHashCode() : 0);
                    hash = hash * 397 ^ RpcKind;
                    hash = hash * 397 ^ MethodHash;
                    hash = hash * 397 ^ UnresolvedNetId;
                    hash = hash * 397 ^ UnresolvedBehaviourId;
                    hash = hash * 397 ^ Mode.GetHashCode();
                    return hash;
                }
            }
        }

        internal sealed class TrafficEntry
        {
            public SourceCategory Category;
            public string SourceLabel;
            public string BehaviourLabel;
            public string PacketLabel;
            public TrafficModeValue Mode;
            public string ModeLabel;
            public bool ModeIsInferred;
            public int InCurrent;
            public int OutCurrent;
            public int InPerSecond;
            public int OutPerSecond;
            public int InTotal;
            public int OutTotal;
        }

        private readonly Dictionary<TrafficKey, TrafficEntry> _entries = new Dictionary<TrafficKey, TrafficEntry>();
        private readonly List<TrafficEntry> _rowScratch = new List<TrafficEntry>();
        private readonly Dictionary<Type, string> _oxyReconDomainByType = new Dictionary<Type, string>();
        private readonly Dictionary<(Type BehaviourType, byte RpcKind, int Hash), int> _sendModeCache =
            new Dictionary<(Type, byte, int), int>();

        private float _windowStart;
        private bool _hasWindowStart;

        private static Type _sourceHintType;

        public int EntryCount => _entries.Count;

        public string Describe(IPacket packet)
        {
            if (packet == null)
                return null;

            if (packet is HostBroadcastPacket hostBroadcast)
                packet = hostBroadcast.InnerPacket;

            if (packet == null || packet is ChunkedPacket || packet is BulkSenderPacket || packet is HostBroadcastPacket)
                return null;

            TrafficKey key = CreateKey(packet, outgoing: false, default, out var behaviour);
            string source = BuildSourceLabel(key);
            string behaviourLabel = BuildBehaviourLabel(key);
            string packetLabel = BuildPacketLabel(key, behaviour);
            return behaviourLabel == "-"
                ? source + " · " + packetLabel
                : source + " · " + behaviourLabel + " · " + packetLabel;
        }

        internal static SourceScope PushBehaviour(Type behaviourType)
        {
            Type previous = _sourceHintType;
            _sourceHintType = behaviourType;
            return new SourceScope(previous);
        }

        internal readonly struct SourceScope : IDisposable
        {
            private readonly Type _previous;

            internal SourceScope(Type previous)
            {
                _previous = previous;
            }

            public void Dispose()
            {
                _sourceHintType = _previous;
            }
        }

        public void Clear()
        {
            _entries.Clear();
            _rowScratch.Clear();
            _windowStart = 0f;
            _hasWindowStart = false;
        }

        public void Tick(float now)
        {
            if (!_hasWindowStart)
            {
                _windowStart = now;
                _hasWindowStart = true;
                return;
            }

            float elapsed = now - _windowStart;
            if (elapsed < 1f)
                return;

            bool stale = elapsed >= 2f;
            foreach (var entry in _entries.Values)
            {
                entry.InPerSecond = stale ? 0 : entry.InCurrent;
                entry.OutPerSecond = stale ? 0 : entry.OutCurrent;
                entry.InCurrent = 0;
                entry.OutCurrent = 0;
            }

            _windowStart = now;
        }

        public IReadOnlyList<TrafficEntry> Snapshot(float now)
        {
            Tick(now);

            _rowScratch.Clear();
            foreach (var entry in _entries.Values)
            {
                if (entry.InTotal > 0 || entry.OutTotal > 0)
                    _rowScratch.Add(entry);
            }

            _rowScratch.Sort(CompareEntries);
            return _rowScratch;
        }

        private static int CompareEntries(TrafficEntry a, TrafficEntry b)
        {
            int result = (b.InPerSecond + b.OutPerSecond).CompareTo(a.InPerSecond + a.OutPerSecond);
            if (result != 0) return result;

            result = (b.InTotal + b.OutTotal).CompareTo(a.InTotal + a.OutTotal);
            if (result != 0) return result;

            result = string.CompareOrdinal(a.SourceLabel, b.SourceLabel);
            if (result != 0) return result;

            result = string.CompareOrdinal(a.BehaviourLabel, b.BehaviourLabel);
            if (result != 0) return result;

            result = string.CompareOrdinal(a.PacketLabel, b.PacketLabel);
            if (result != 0) return result;

            return string.CompareOrdinal(a.ModeLabel, b.ModeLabel);
        }

        public void RecordOutgoing(IPacket packet, PacketSendMode sendMode)
        {
            if (packet == null)
                return;

            if (packet is HostBroadcastPacket hostBroadcast)
            {
                packet = hostBroadcast.InnerPacket;
                if (packet == null)
                    return;
            }

            if (packet is BulkSenderPacket || packet is ChunkedPacket)
                return;

            Tick(Time.realtimeSinceStartup);
            RecordPacket(packet, outgoing: true, sendMode);
        }

        public void RecordIncoming(IPacket packet)
        {
            if (packet == null)
                return;

            // ChunkedPacket reassembles and re-enters PacketHandler with the real packet.
            // BulkSenderPacket and HostBroadcastPacket record each inner packet when they
            // deserialize them in OnDispatched.
            if (packet is ChunkedPacket || packet is BulkSenderPacket || packet is HostBroadcastPacket)
                return;

            Tick(Time.realtimeSinceStartup);
            RecordPacket(packet, outgoing: false, default);
        }

        private void RecordPacket(IPacket packet, bool outgoing, PacketSendMode sendMode)
        {
            TrafficKey key = CreateKey(packet, outgoing, sendMode, out var behaviour);

            if (!_entries.TryGetValue(key, out var entry))
            {
                entry = CreateEntry(key, behaviour);
                _entries.Add(key, entry);
            }

            if (outgoing)
            {
                entry.OutCurrent++;
                entry.OutTotal++;
            }
            else
            {
                entry.InCurrent++;
                entry.InTotal++;
            }
        }

        private TrafficKey CreateKey(IPacket packet, bool outgoing, PacketSendMode sendMode, out ISyncBehaviour behaviour)
        {
            behaviour = null;
            Type packetType = packet.GetType();

            if (packet is SyncVarPacket syncVar)
                return CreateOxySyncKey(packet, packetType, syncVar.NetId, syncVar.BehaviourId,
                    RpcSyncVar, syncVar.FieldHash, syncVar.FieldHash, outgoing, sendMode, out behaviour);

            if (packet is SyncVarBatchPacket batch)
            {
                int firstFieldHash = batch.Count > 0 && batch.FieldHashes != null && batch.FieldHashes.Length > 0
                    ? batch.FieldHashes[0]
                    : 0;
                int labelHash = batch.Count == 1 ? firstFieldHash : 0;
                return CreateOxySyncKey(packet, packetType, batch.NetId, batch.BehaviourId,
                    RpcSyncVarBatch, labelHash, firstFieldHash, outgoing, sendMode, out behaviour);
            }

            if (packet is CommandPacket command)
                return CreateOxySyncKey(packet, packetType, command.NetId, command.BehaviourId,
                    RpcCommand, command.MethodHash, command.MethodHash, outgoing, sendMode, out behaviour);

            if (packet is ClientRpcPacket rpc)
            {
                byte kind = rpc.TargetPlayerId != ulong.MaxValue ? RpcTargetRpc : RpcClientRpc;
                return CreateOxySyncKey(packet, packetType, rpc.NetId, rpc.BehaviourId,
                    kind, rpc.MethodHash, rpc.MethodHash, outgoing, sendMode, out behaviour);
            }

            Type hint = _sourceHintType;
            if (hint != null)
            {
                SourceCategory category = GetOxyReconDomain(hint) != null
                    ? SourceCategory.OxyRecon
                    : SourceCategory.OxySync;
                TrafficModeValue hintMode = ResolveMode(packet, null, RpcNone, 0, outgoing, sendMode);
                return new TrafficKey(category, hint, packetType, RpcNone, 0, 0, 0, hintMode);
            }

            SourceCategory plainCategory = IsOxySyncPacketType(packetType)
                ? SourceCategory.OxySync
                : SourceCategory.Packet;
            TrafficModeValue plainMode = ResolveMode(packet, null, RpcNone, 0, outgoing, sendMode);
            return new TrafficKey(plainCategory, null, packetType, RpcNone, 0, 0, 0, plainMode);
        }

        private TrafficKey CreateOxySyncKey(IPacket packet, Type packetType, int netId, int behaviourId,
            byte rpcKind, int methodHash, int modeHash, bool outgoing, PacketSendMode sendMode, out ISyncBehaviour behaviour)
        {
            if (TryResolveBehaviour(netId, behaviourId, out behaviour))
            {
                Type behaviourType = behaviour.UnderlyingType ?? behaviour.GetType();
                SourceCategory category = GetOxyReconDomain(behaviourType) != null
                    ? SourceCategory.OxyRecon
                    : SourceCategory.OxySync;
                TrafficModeValue mode = ResolveMode(packet, behaviour, rpcKind, modeHash, outgoing, sendMode);
                return new TrafficKey(category, behaviourType, packetType, rpcKind, methodHash, 0, 0, mode);
            }

            TrafficModeValue unresolvedMode = ResolveMode(packet, null, rpcKind, modeHash, outgoing, sendMode);
            return new TrafficKey(SourceCategory.OxySync, null, packetType, rpcKind, methodHash, netId, behaviourId, unresolvedMode);
        }

        private TrafficModeValue ResolveMode(IPacket packet, ISyncBehaviour behaviour, byte rpcKind,
            int hash, bool outgoing, PacketSendMode sendMode)
        {
            if (packet is IBulkablePacket bulk)
                return TrafficModeValue.Bulk(bulk.IntervalMs);

            if (outgoing)
                return TrafficModeValue.Exact(sendMode);

            if (behaviour != null && rpcKind != RpcNone && TryResolveInferredMode(behaviour, rpcKind, hash, out var inferred))
                return TrafficModeValue.Inferred(inferred);

            return TrafficModeValue.Unknown;
        }

        private bool TryResolveInferredMode(ISyncBehaviour behaviour, byte rpcKind, int hash, out PacketSendMode mode)
        {
            mode = default;
            Type behaviourType = behaviour.UnderlyingType ?? behaviour.GetType();
            var cacheKey = (behaviourType, rpcKind, hash);

            if (_sendModeCache.TryGetValue(cacheKey, out int cached))
            {
                if (cached == int.MinValue)
                    return false;
                mode = (PacketSendMode)cached;
                return true;
            }

            int resolved = int.MinValue;
            if (hash != 0 && TryResolveSendModeValue(behaviour, rpcKind, hash, out int value))
                resolved = value;

            _sendModeCache[cacheKey] = resolved;

            if (resolved == int.MinValue)
                return false;

            mode = (PacketSendMode)resolved;
            return true;
        }

        private static bool TryResolveSendModeValue(ISyncBehaviour behaviour, byte rpcKind, int hash, out int sendMode)
        {
            sendMode = 0;

            if (behaviour is NativeSyncBehaviour native)
            {
                var nb = native.Native;
                if (rpcKind == RpcSyncVar || rpcKind == RpcSyncVarBatch)
                {
                    var fields = nb.SyncVarFields;
                    for (int i = 0; i < fields.Count; i++)
                    {
                        if (fields[i].Hash == hash)
                        {
                            sendMode = fields[i].SendMode;
                            return true;
                        }
                    }
                    return false;
                }

                if (rpcKind == RpcCommand)
                {
                    if (nb.Commands.TryGetValue(hash, out var command))
                    {
                        sendMode = command.SendMode;
                        return true;
                    }
                    return false;
                }

                if (rpcKind == RpcClientRpc)
                {
                    if (nb.ClientRpcs.TryGetValue(hash, out var clientRpc))
                    {
                        sendMode = clientRpc.SendMode;
                        return true;
                    }
                    return false;
                }

                if (rpcKind == RpcTargetRpc)
                {
                    if (nb.TargetRpcs.TryGetValue(hash, out var targetRpc))
                    {
                        sendMode = targetRpc.SendMode;
                        return true;
                    }
                    return false;
                }

                return false;
            }

            if (rpcKind == RpcSyncVar || rpcKind == RpcSyncVarBatch)
            {
                int count = behaviour.SyncVarCount;
                for (int i = 0; i < count; i++)
                {
                    var field = behaviour.GetSyncVar(i);
                    if (field.Hash == hash)
                    {
                        sendMode = field.SendMode;
                        return true;
                    }
                }
                return false;
            }

            if (behaviour is ForeignSyncBehaviour foreign)
            {
                string table = rpcKind == RpcCommand
                    ? "Commands"
                    : rpcKind == RpcClientRpc
                        ? "ClientRpcs"
                        : "TargetRpcs";
                return foreign.TryGetRpcSendMode(table, hash, out sendMode);
            }

            return false;
        }

        private static bool TryResolveBehaviour(int netId, int behaviourId, out ISyncBehaviour behaviour)
        {
            if (OxySyncManager.TryGetSyncBehaviour(netId, behaviourId, out behaviour) && behaviour != null)
                return true;

            return SyncBehaviourResolver.TryResolve(netId, behaviourId, out behaviour) && behaviour != null;
        }

        private static bool IsOxySyncPacketType(Type type)
        {
            return type.Namespace == "ONI_Together.Networking.OxySync.Packets";
        }

        private TrafficEntry CreateEntry(TrafficKey key, ISyncBehaviour behaviour)
        {
            return new TrafficEntry
            {
                Category = key.Category,
                Mode = key.Mode,
                ModeLabel = FormatTrafficMode(key.Mode),
                ModeIsInferred = key.Mode.IsInferred,
                SourceLabel = BuildSourceLabel(key),
                BehaviourLabel = BuildBehaviourLabel(key),
                PacketLabel = BuildPacketLabel(key, behaviour),
            };
        }

        internal static string FormatSendMode(PacketSendMode mode)
        {
            switch (mode)
            {
                case PacketSendMode.Unreliable:
                    return "Unreliable";
                case PacketSendMode.UnreliableImmediate:
                    return "UnreliableImmediate";
                case PacketSendMode.NoDelay:
                    return "NoDelay";
                case PacketSendMode.UnreliableNoDelay:
                    return "UnreliableNoDelay";
                case PacketSendMode.Reliable:
                    return "Reliable";
                case PacketSendMode.ReliableImmediate:
                    return "ReliableImmediate";
                case PacketSendMode.Priority:
                    return "Priority";
                case PacketSendMode.ReliablePriority:
                    return "ReliablePriority";
                case PacketSendMode.ReliableImmediatePriority:
                    return "ReliableImmediatePriority";
            }

            bool reliable = (mode & PacketSendMode.Reliable) != 0;
            bool immediate = (mode & PacketSendMode.Immediate) != 0;
            bool noDelay = (mode & PacketSendMode.NoDelay) != 0;
            bool priority = (mode & PacketSendMode.Priority) != 0;

            string result = reliable ? "Reliable" : "Unreliable";
            if (immediate) result += "Immediate";
            if (noDelay) result += "NoDelay";
            if (priority) result += "Priority";
            return result;
        }

        private static string FormatTrafficMode(TrafficModeValue mode)
        {
            switch (mode.Kind)
            {
                case TrafficModeKind.Exact:
                    return FormatSendMode((PacketSendMode)mode.Value);
                case TrafficModeKind.Inferred:
                    return "~" + FormatSendMode((PacketSendMode)mode.Value);
                case TrafficModeKind.Bulk:
                    return mode.Value > 0 ? $"Bulk · {mode.Value}ms" : "Bulk";
                default:
                    return "Unknown";
            }
        }

        private string BuildSourceLabel(TrafficKey key)
        {
            if (key.Category == SourceCategory.OxyRecon)
            {
                string domain = key.BehaviourType != null ? GetOxyReconDomain(key.BehaviourType) : null;
                return string.IsNullOrEmpty(domain) ? "OxyRecon" : "OxyRecon · " + domain;
            }

            return key.Category == SourceCategory.OxySync ? "OxySync" : "Packet";
        }

        private static string BuildBehaviourLabel(TrafficKey key)
        {
            if (key.BehaviourType != null)
                return key.BehaviourType.Name;

            if (key.UnresolvedNetId != 0 || key.UnresolvedBehaviourId != 0)
                return $"unresolved (NetId {key.UnresolvedNetId}, Behaviour {key.UnresolvedBehaviourId})";

            return "-";
        }

        private static string BuildPacketLabel(TrafficKey key, ISyncBehaviour behaviour)
        {
            string typeName = GetPacketTypeName(key.PacketType);
            string detail = null;

            switch (key.RpcKind)
            {
                case RpcSyncVar:
                case RpcSyncVarBatch:
                    if (key.MethodHash != 0)
                        detail = ResolveSyncVarName(behaviour, key.MethodHash);
                    break;
                case RpcCommand:
                    detail = ResolveRpcName(behaviour, RpcCommand, key.MethodHash);
                    break;
                case RpcClientRpc:
                    detail = ResolveRpcName(behaviour, RpcClientRpc, key.MethodHash);
                    break;
                case RpcTargetRpc:
                    typeName += " (Target)";
                    detail = ResolveRpcName(behaviour, RpcTargetRpc, key.MethodHash);
                    break;
            }

            if (key.MethodHash != 0 && string.IsNullOrEmpty(detail))
                detail = "#" + key.MethodHash;

            return string.IsNullOrEmpty(detail) ? typeName : typeName + " · " + detail;
        }

        private static string GetPacketTypeName(Type type)
        {
            if (type.IsGenericType && type.Name.StartsWith("ModApiPacket", StringComparison.Ordinal))
                return type.GetGenericArguments()[0].Name;

            return type.Name;
        }

        private static string ResolveSyncVarName(ISyncBehaviour behaviour, int fieldHash)
        {
            if (behaviour == null || fieldHash == 0)
                return null;

            if (behaviour is NativeSyncBehaviour native)
            {
                var fields = native.Native.SyncVarFields;
                for (int i = 0; i < fields.Count; i++)
                {
                    if (fields[i].Hash == fieldHash)
                        return fields[i].Info?.Name;
                }
                return null;
            }

            int count = behaviour.SyncVarCount;
            for (int i = 0; i < count; i++)
            {
                var field = behaviour.GetSyncVar(i);
                if (field.Hash == fieldHash)
                    return field.Name;
            }

            return null;
        }

        private static string ResolveRpcName(ISyncBehaviour behaviour, byte rpcKind, int methodHash)
        {
            if (behaviour == null || methodHash == 0)
                return null;

            if (behaviour is NativeSyncBehaviour native)
            {
                var nb = native.Native;
                if (rpcKind == RpcCommand)
                    return nb.Commands.TryGetValue(methodHash, out var command) ? command.Info?.Name : null;
                if (rpcKind == RpcClientRpc)
                    return nb.ClientRpcs.TryGetValue(methodHash, out var clientRpc) ? clientRpc.Info?.Name : null;
                if (rpcKind == RpcTargetRpc)
                    return nb.TargetRpcs.TryGetValue(methodHash, out var targetRpc) ? targetRpc.Info?.Name : null;
                return null;
            }

            var methods = rpcKind == RpcCommand
                ? behaviour.Commands
                : rpcKind == RpcClientRpc
                    ? behaviour.ClientRpcs
                    : behaviour.TargetRpcs;

            if (methods == null)
                return null;

            for (int i = 0; i < methods.Count; i++)
            {
                if (methods[i].Hash == methodHash)
                    return methods[i].Name;
            }

            return null;
        }

        private string GetOxyReconDomain(Type type)
        {
            if (_oxyReconDomainByType.TryGetValue(type, out string domain))
                return domain;

            domain = type.GetCustomAttribute<OxyReconSourceAttribute>(false)?.Domain;
            _oxyReconDomainByType[type] = domain;
            return domain;
        }
    }
}
