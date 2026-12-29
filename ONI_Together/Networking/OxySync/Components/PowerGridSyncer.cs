using System;
using System.Collections.Generic;
using System.IO;
using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// Power used per circuit. Clients tried to work it out from whatever the generators had left,
	// which is about as smart as reading the meter with your eyes closed.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class PowerGridSyncer : NetworkBehaviour
	{
		private const float CheckInterval = 1f;
		private const float ToleranceWatts = 1f;
		private const int EntrySize = 8;

		public static PowerGridSyncer Instance { get; private set; }

		// Cell of a wire -> watts. Circuit ids can differ between players. Circuits without load are left out.
		[SyncVar(Hook = nameof(OnLoadChanged), SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _load = Array.Empty<byte>();

		private Dictionary<int, float> _current = new Dictionary<int, float>();
		private Dictionary<int, float> _sent = new Dictionary<int, float>();
		private bool _received;
		private bool _stopped;
		private float _timer;

		public override void OnSpawn()
		{
			NetId = nameof(PowerGridSyncer).GetHashCode();
			base.OnSpawn();
			InterestGroup = -1;
			Instance = this;
		}

		public override void OnCleanUp()
		{
			if (Instance == this)
				Instance = null;
			base.OnCleanUp();
		}

		private void Update()
		{
			if (!inSession)
			{
				_sent.Clear();
				_received = false;
				_stopped = false;
				return;
			}
			if (!isServer || Game.Instance == null || Game.Instance.circuitManager == null)
				return;
			_timer += Time.unscaledDeltaTime;
			if (_timer < CheckInterval)
				return;
			_timer = 0f;

			using var _ = Profiler.Scope();
			ReadLoad(Game.Instance.circuitManager, _current);
			if (!HasChanged(_sent, _current))
				return;
			_load = Encode(_current);
			(_sent, _current) = (_current, _sent);
		}

		private static void ReadLoad(CircuitManager manager, Dictionary<int, float> load)
		{
			load.Clear();
			foreach (var network in Game.Instance.electricalConduitSystem.GetNetworks())
			{
				if (!(network is ElectricalUtilityNetwork grid) || network.id >= manager.circuitInfo.Count)
					continue;
				float watts = manager.circuitInfo[network.id].wattsUsed;
				if (watts <= 0f)
					continue;
				var wire = grid.allWires.Find(w => w != null);
				if (wire != null)
					load[Grid.PosToCell(wire)] = watts;
			}
		}

		internal static bool HasChanged(Dictionary<int, float> sent, Dictionary<int, float> current)
		{
			if (sent.Count != current.Count)
				return true;
			foreach (var entry in current)
				if (!sent.TryGetValue(entry.Key, out float watts) || Mathf.Abs(watts - entry.Value) > ToleranceWatts)
					return true;
			return false;
		}

		private void OnLoadChanged(byte[] oldValue, byte[] newValue)
		{
			if (!isServer && TryDecode(newValue, _sent))
				_received = true;
		}

		// Clients still run the circuits for everything else, only the load comes from the host.
		internal void ApplyTo(CircuitManager manager)
		{
			if (!_received || _stopped)
				return;
			using var _ = Profiler.Scope();
			for (int i = 0; i < manager.circuitInfo.Count; i++)
				SetLoad(manager, i, 0f);
			foreach (var entry in _sent)
			{
				int id = manager.GetCircuitID(entry.Key);
				if (id < manager.circuitInfo.Count)
					SetLoad(manager, id, entry.Value);
			}
		}

		internal void Stop() => _stopped = true;

		private static void SetLoad(CircuitManager manager, int id, float watts)
		{
			var circuit = manager.circuitInfo[id];
			circuit.wattsUsed = watts;
			manager.circuitInfo[id] = circuit;
		}

		internal static byte[] Encode(Dictionary<int, float> load)
		{
			using var stream = new MemoryStream(load.Count * EntrySize);
			using var writer = new BinaryWriter(stream);
			foreach (var entry in load)
			{
				writer.Write(entry.Key);
				writer.Write(entry.Value);
			}
			writer.Flush();
			return stream.ToArray();
		}

		internal static bool TryDecode(byte[] blob, Dictionary<int, float> load)
		{
			if (blob == null || blob.Length % EntrySize != 0)
				return false;
			load.Clear();
			for (int i = 0; i < blob.Length; i += EntrySize)
				load[BitConverter.ToInt32(blob, i)] = BitConverter.ToSingle(blob, i + 4);
			return true;
		}
	}
}
