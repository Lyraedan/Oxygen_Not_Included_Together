using System.Collections.Generic;
using ONI_Together.Networking.Transport.External;
using ONI_Together.Networking.Transport.Lan;
using ONI_Together.Networking.Transport.Steam;
using UnityEngine;

namespace ONI_Together.Networking.Transport
{
	internal enum NetworkCongestionLevel
	{
		Normal = 0,
		Soft = 1,
		Hard = 2,
	}

	internal enum NetworkCongestionProbeKind
	{
		None = 0,
		QueueOnly = 1,
		ExternalQueueOnly = 2,
		LiteNetLibNative = 3,
		SteamNative = 4,
	}

	internal struct NetworkCongestionSnapshot
	{
		public NetworkCongestionLevel Level;
		public NetworkCongestionProbeKind Probe;
		public int ReliableQueueCount;
		public int PendingQueueCount;
		public int PendingReliableBytes;
		public long QueueTimeUsec;
		public float SampleTime;
		public bool Cached;
		public bool Overridden;
	}

	internal static class NetworkCongestion
	{
		private const int SoftRetryQueueCount = 64;
		private const int HardRetryQueueCount = 256;
		private const int SoftPendingQueueCount = 64;
		private const int HardPendingQueueCount = 256;
		private const int SoftPendingReliableBytes = 16 * 1024;
		private const int HardPendingReliableBytes = 64 * 1024;
		private const long SoftQueueTimeUsec = 50_000;
		private const long HardQueueTimeUsec = 150_000;
		private const float CacheSeconds = 0.2f;

		private struct CacheEntry
		{
			public float Time;
			public NetworkCongestionSnapshot Snapshot;
		}

		private static readonly Dictionary<object, CacheEntry> Cache = new Dictionary<object, CacheEntry>();

		internal static NetworkCongestionLevel? DebugOverride { get; set; }

		internal static NetworkCongestionLevel Classify(
			int reliableQueueCount,
			int pendingQueueCount,
			int pendingReliableBytes,
			long queueTimeUsec)
		{
			if (reliableQueueCount >= HardRetryQueueCount
				|| pendingQueueCount >= HardPendingQueueCount
				|| pendingReliableBytes >= HardPendingReliableBytes
				|| queueTimeUsec >= HardQueueTimeUsec)
			{
				return NetworkCongestionLevel.Hard;
			}
			if (reliableQueueCount >= SoftRetryQueueCount
				|| pendingQueueCount >= SoftPendingQueueCount
				|| pendingReliableBytes >= SoftPendingReliableBytes
				|| queueTimeUsec >= SoftQueueTimeUsec)
			{
				return NetworkCongestionLevel.Soft;
			}
			return NetworkCongestionLevel.Normal;
		}

		internal static NetworkCongestionProbeKind GetActiveProbeKind()
		{
			var sender = NetworkConfig.TransportPacketSender;
			if (sender == null)
				return NetworkCongestionProbeKind.None;
			if (sender is SteamworksPacketSender)
				return NetworkCongestionProbeKind.SteamNative;
			if (sender is LiteNetLibPacketSender)
				return NetworkCongestionProbeKind.LiteNetLibNative;
			if (sender is ExternalTransportPacketSender)
				return NetworkCongestionProbeKind.ExternalQueueOnly;
			return NetworkCongestionProbeKind.QueueOnly;
		}

		internal static NetworkCongestionSnapshot GetSnapshot(object connection, bool allowCache = true)
		{
			if (connection == null)
				return new NetworkCongestionSnapshot { SampleTime = Time.unscaledTime };

			float now = Time.unscaledTime;
			if (allowCache && Cache.TryGetValue(connection, out var cached) && now - cached.Time < CacheSeconds)
			{
				var cachedSnapshot = cached.Snapshot;
				cachedSnapshot.Cached = true;
				if (DebugOverride.HasValue)
				{
					cachedSnapshot.Level = DebugOverride.Value;
					cachedSnapshot.Overridden = true;
				}
				return cachedSnapshot;
			}
			if (Cache.Count > 128)
				Cache.Clear();

			var sender = NetworkConfig.TransportPacketSender;
			var probe = GetActiveProbeKind();
			int pendingQueue = sender != null ? sender.GetPendingPacketCount(connection) : 0;
			int reliableQueue = 0;
			int pendingBytes = 0;
			long queueTimeUsec = 0;

			try
			{
				if (sender is SteamworksPacketSender steam)
				{
					reliableQueue = steam.GetReliableRetryCount(connection);
					steam.TryGetSteamQueueStatus(connection, out pendingBytes, out queueTimeUsec);
				}
				else if (sender is LiteNetLibPacketSender lan)
				{
					reliableQueue = lan.GetReliableQueueCount(connection);
				}
			}
			catch
			{
				// A stale/disconnected transport handle must not break diagnostic or gameplay callers.
				reliableQueue = 0;
				pendingBytes = 0;
				queueTimeUsec = 0;
			}

			var snapshot = new NetworkCongestionSnapshot
			{
				Level = Classify(reliableQueue, pendingQueue, pendingBytes, queueTimeUsec),
				Probe = probe,
				ReliableQueueCount = reliableQueue,
				PendingQueueCount = pendingQueue,
				PendingReliableBytes = pendingBytes,
				QueueTimeUsec = queueTimeUsec,
				SampleTime = now,
				Cached = false,
			};
			if (DebugOverride.HasValue)
			{
				snapshot.Level = DebugOverride.Value;
				snapshot.Overridden = true;
			}
			Cache[connection] = new CacheEntry { Time = now, Snapshot = snapshot };
			return snapshot;
		}

		internal static NetworkCongestionLevel GetLevel(object connection)
		{
			if (DebugOverride.HasValue)
				return DebugOverride.Value;
			if (connection == null)
				return NetworkCongestionLevel.Normal;
			return GetSnapshot(connection, allowCache: true).Level;
		}

		internal static bool ShouldDeferReliable(object connection)
		{
			return GetLevel(connection) != NetworkCongestionLevel.Normal;
		}

		internal static bool HasCongestedHostClient()
		{
			if (DebugOverride.HasValue)
				return DebugOverride.Value != NetworkCongestionLevel.Normal;
			if (!MultiplayerSession.IsHost)
				return false;
			foreach (var player in MultiplayerSession.ConnectedPlayers.Values)
			{
				if (player == null || player.Connection == null)
					continue;
				if (player.PlayerId == MultiplayerSession.HostUserID)
					continue;
				if (GetLevel(player.Connection) != NetworkCongestionLevel.Normal)
					return true;
			}
			return false;
		}

		internal static void ClearCache()
		{
			Cache.Clear();
		}
	}
}
