using System;
using System.Collections.Generic;
using System.IO;
using KSerialization;
using ONI_Together.Networking.Components;
using Shared.Intervals;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// Germs on duplicants and buildings. Tiles, pipes and items on the floor have their own sync.
	// Until now everybody grew their own private germ collection. Disgusting, and wrong on top of it.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class GermSyncer : NetworkBehaviour, IIntervalTickable
	{
		internal struct Germs
		{
			public byte Disease;
			public int Count;
		}

		private const float CheckInterval = 3f;
		private const float HeartbeatInterval = 15f;
		private const float Tolerance = 0.1f;
		private const int MinDifference = 100;
		private const int HeaderSize = 1;
		private const int EntrySize = 9;
		private const byte Version = 1;
		private const string Reason = "Multiplayer Sync";

		private static readonly int GermsHash = nameof(_germs).GetHashCode();

		// NetId, disease and count of everything that has germs. Never empty once the host has sent it.
		[SyncVar(Hook = nameof(OnGermsChanged), SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _germs = Array.Empty<byte>();

		private Dictionary<int, Germs> _sent = new Dictionary<int, Germs>();
		private Dictionary<int, Germs> _current = new Dictionary<int, Germs>();
		private readonly List<(int netId, PrimaryElement element)> _infected = new List<(int, PrimaryElement)>();

		public override void OnSpawn()
		{
			NetId = nameof(GermSyncer).GetHashCode();
			base.OnSpawn();
			InterestGroup = -1;
		}

		[Every(CheckInterval)]
		private void CheckOnInterval()
		{
			if (!inSession)
			{
				_germs = Array.Empty<byte>();
				return;
			}
			if (Game.Instance == null || !Game.Instance.isSpawned)
				return;

			using var _ = Profiler.Scope();
			if (!isServer)
			{
				// Clients still let them grow and spread on their own in between.
				Apply();
				return;
			}
			FindInfected();
			_current.Clear();
			foreach (var (netId, element) in _infected)
				_current[netId] = new Germs { Disease = element.DiseaseIdx, Count = element.DiseaseCount };
			if (_germs.Length > 0 && !HasChanged(_sent, _current))
				return;
			_germs = Encode(_current);
			(_sent, _current) = (_current, _sent);
		}

		// For players who were loading when it changed.
		[Every(HeartbeatInterval)]
		private void HeartbeatOnInterval()
		{
			if (isServer && inSession && _germs.Length > 0)
				MarkSyncVarAsDirty(GermsHash);
		}

		private void FindInfected()
		{
			_infected.Clear();
			foreach (var header in GameComps.DiseaseContainers.headers)
			{
				var element = header.primaryElement;
				if (header.diseaseIdx == byte.MaxValue || header.diseaseCount <= 0 || element == null || !HasOwnGerms(element))
					continue;
				if (!element.TryGetComponent<BuildingComplete>(out var building) && !element.TryGetComponent<MinionIdentity>(out var minion))
					continue;
				if (element.TryGetComponent<NetworkIdentity>(out var identity) && identity.NetId != 0)
					_infected.Add((identity.NetId, element));
			}
		}

		// Tiles read them from the world, that is synced already.
		private static bool HasOwnGerms(PrimaryElement element) => !element.useSimDiseaseInfo && !element.diseaseRedirectTarget;

		private void OnGermsChanged(byte[] oldValue, byte[] newValue)
		{
			if (!isServer && TryDecode(newValue, _sent) && Game.Instance != null && Game.Instance.isSpawned)
				Apply();
		}

		private void Apply()
		{
			if (_germs.Length == 0)
				return;
			// Whatever got infected only here.
			FindInfected();
			foreach (var (netId, element) in _infected)
				if (!_sent.ContainsKey(netId))
					element.ModifyDiseaseCount(-element.DiseaseCount, Reason);

			foreach (var entry in _sent)
				if (NetworkIdentityRegistry.TryGet(entry.Key, out var identity) && identity != null
					&& identity.TryGetComponent<PrimaryElement>(out var element) && HasOwnGerms(element))
					Set(element, entry.Value);
		}

		private static void Set(PrimaryElement element, Germs germs)
		{
			int count = element.DiseaseCount;
			if (element.DiseaseIdx != germs.Disease)
			{
				element.ModifyDiseaseCount(-count, Reason);
				count = 0;
			}
			if (germs.Count > count)
				element.AddDisease(germs.Disease, germs.Count - count, Reason);
			else
				element.ModifyDiseaseCount(germs.Count - count, Reason);
		}

		internal static bool HasChanged(Dictionary<int, Germs> sent, Dictionary<int, Germs> current)
		{
			if (sent.Count != current.Count)
				return true;
			foreach (var entry in current)
				if (!sent.TryGetValue(entry.Key, out var last) || last.Disease != entry.Value.Disease
					|| Math.Abs((long)last.Count - entry.Value.Count) > Math.Max(last.Count * Tolerance, MinDifference))
					return true;
			return false;
		}

		internal static byte[] Encode(Dictionary<int, Germs> germs)
		{
			using var stream = new MemoryStream(HeaderSize + germs.Count * EntrySize);
			using var writer = new BinaryWriter(stream);
			writer.Write(Version);
			foreach (var entry in germs)
			{
				writer.Write(entry.Key);
				writer.Write(entry.Value.Disease);
				writer.Write(entry.Value.Count);
			}
			writer.Flush();
			return stream.ToArray();
		}

		internal static bool TryDecode(byte[] blob, Dictionary<int, Germs> germs)
		{
			if (blob == null || blob.Length < HeaderSize || blob[0] != Version || (blob.Length - HeaderSize) % EntrySize != 0)
				return false;
			germs.Clear();
			for (int i = HeaderSize; i < blob.Length; i += EntrySize)
				germs[BitConverter.ToInt32(blob, i)] = new Germs { Disease = blob[i + 4], Count = BitConverter.ToInt32(blob, i + 5) };
			return true;
		}
	}
}
