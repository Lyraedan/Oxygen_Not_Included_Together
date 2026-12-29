using System;
using System.Collections.Generic;
using System.IO;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// What the geotuners changed on a geyser. They only start with an errand, so on clients they never did.
	[SkipSaveFileSerialization]
	public class GeyserTuningSyncer : NetworkBehaviour
	{
		private const float CheckInterval = 2f;
		// Five geotuners are the most the game allows per geyser, modded ones may add a few.
		private const int MaxModifications = 64;

		[MyCmpGet]
		private Geyser _geyser;

		[SyncVar(Hook = nameof(OnTuningChanged), SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _tuning = Array.Empty<byte>();

		private float _timer;

		private void Update()
		{
			if (!isServer || !inSession || _geyser == null)
				return;
			_timer += Time.unscaledDeltaTime;
			if (_timer < CheckInterval)
				return;
			_timer = 0f;
			if (_geyser.modifications.Count == 0 && _tuning.Length <= 1)
			{
				if (_tuning.Length == 0)
					_tuning = Encode(_geyser.modifications);
				return;
			}

			using var _ = Profiler.Scope();
			var next = Encode(_geyser.modifications);
			if (!Utils.ByteArraysEqual(_tuning, next))
				_tuning = next;
		}

		private void OnTuningChanged(byte[] oldValue, byte[] newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || _geyser == null)
				return;
			if (!TryDecode(newValue, out var modifications))
			{
				DebugConsole.LogWarning("[GeyserTuningSyncer] Malformed tuning data");
				return;
			}
			_geyser.modifications.Clear();
			_geyser.modifications.AddRange(modifications);
			_geyser.UpdateModifier();
		}

		internal static byte[] Encode(List<Geyser.GeyserModification> modifications)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream);
			int count = Math.Min(modifications.Count, MaxModifications);
			writer.Write((byte)count);
			for (int i = 0; i < count; i++)
			{
				var tuning = modifications[i];
				writer.Write(tuning.originID ?? "");
				writer.Write(tuning.massPerCycleModifier);
				writer.Write(tuning.temperatureModifier);
				writer.Write(tuning.iterationDurationModifier);
				writer.Write(tuning.iterationPercentageModifier);
				writer.Write(tuning.yearDurationModifier);
				writer.Write(tuning.yearPercentageModifier);
				writer.Write(tuning.maxPressureModifier);
				writer.Write(tuning.modifyElement);
				writer.Write((int)tuning.newElement);
			}
			writer.Flush();
			return stream.ToArray();
		}

		internal static bool TryDecode(byte[] data, out List<Geyser.GeyserModification> modifications)
		{
			modifications = new List<Geyser.GeyserModification>();
			if (data == null || data.Length == 0)
				return false;
			try
			{
				using var reader = new BinaryReader(new MemoryStream(data));
				int count = reader.ReadByte();
				if (count > MaxModifications)
					return false;
				for (int i = 0; i < count; i++)
				{
					modifications.Add(new Geyser.GeyserModification
					{
						originID = reader.ReadString(),
						massPerCycleModifier = reader.ReadSingle(),
						temperatureModifier = reader.ReadSingle(),
						iterationDurationModifier = reader.ReadSingle(),
						iterationPercentageModifier = reader.ReadSingle(),
						yearDurationModifier = reader.ReadSingle(),
						yearPercentageModifier = reader.ReadSingle(),
						maxPressureModifier = reader.ReadSingle(),
						modifyElement = reader.ReadBoolean(),
						newElement = (SimHashes)reader.ReadInt32()
					});
				}
				return reader.BaseStream.Position == data.Length;
			}
			catch (EndOfStreamException)
			{
				return false;
			}
		}
	}
}
