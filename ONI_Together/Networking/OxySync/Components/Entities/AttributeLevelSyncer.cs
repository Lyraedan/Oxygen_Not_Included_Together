using System;
using System.Collections.Generic;
using System.IO;
using Klei.AI;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// Trained attribute levels of a duplicant (Digging, Cooking, ...) and the progress to the next level.
	// Sent to everyone, because the skills screen shows duplicants that are out of view.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class AttributeLevelSyncer : NetworkBehaviour
	{
		private const float PollInterval = 1f;
		private const int EntrySize = 6;

		internal struct Entry
		{
			public int Attribute;
			public byte Level;
			// Whole percent. The exact experience changes all the time while a duplicant works.
			public byte Percent;
		}

		[MyCmpGet]
		private AttributeLevels _levels;

		[SyncVar(Hook = nameof(OnLevelsChanged), SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _blob = Array.Empty<byte>();

		private float _pollTimer;

		public override void OnSpawn()
		{
			using var _ = Profiler.Scope();
			base.OnSpawn();
			if (isClient && inSession)
				CallCommand(nameof(CmdRequestState), MultiplayerSession.LocalUserID);
		}

		private void Update()
		{
			if (!isServer || !inSession)
				return;
			_pollTimer += Time.unscaledDeltaTime;
			if (_pollTimer < PollInterval)
				return;
			_pollTimer = 0f;
			Refresh();
		}

		private void Refresh()
		{
			using var _ = Profiler.Scope();
			if (_levels == null)
				return;
			byte[] next = Encode(Capture());
			if (!Utils.ByteArraysEqual(next, _blob))
				_blob = next;
		}

		private List<Entry> Capture()
		{
			var entries = new List<Entry>(_levels.levels.Count);
			foreach (var level in _levels.levels)
			{
				entries.Add(new Entry
				{
					Attribute = Hash.SDBMLower(level.attribute.Attribute.Id),
					Level = (byte)Mathf.Clamp(level.level, 0, byte.MaxValue),
					Percent = (byte)Mathf.Clamp(Mathf.FloorToInt(level.GetPercentComplete() * 100f), 0, 100),
				});
			}
			return entries;
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestState(ulong requesterId)
		{
			using var _ = Profiler.Scope();
			if (!isServer || !MultiplayerSession.ConnectedPlayers.ContainsKey(requesterId))
				return;
			Refresh();
			// Only this duplicant's levels, not everything on the duplicant.
			CallTargetRpc(requesterId, nameof(TargetState), _blob);
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetState(byte[] blob) => Apply(blob);

		private void OnLevelsChanged(byte[] oldValue, byte[] newValue) => Apply(newValue);

		private void Apply(byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (isServer || _levels == null)
				return;
			if (!TryDecode(blob, out var entries))
			{
				DebugConsole.LogWarning($"[AttributeLevelSyncer] Ignored malformed levels for {name}");
				return;
			}

			foreach (var entry in entries)
			{
				var level = _levels.levels.Find(l => Hash.SDBMLower(l.attribute.Attribute.Id) == entry.Attribute);
				if (level == null)
					continue;
				if (level.level != entry.Level)
				{
					level.SetLevel(entry.Level);
					level.Apply(_levels);
				}
				level.SetExperience(entry.Percent / 100f * level.GetExperienceForNextLevel());
			}
		}

		internal static byte[] Encode(List<Entry> entries)
		{
			using var stream = new MemoryStream(entries.Count * EntrySize);
			using var writer = new BinaryWriter(stream);
			foreach (var entry in entries)
			{
				writer.Write(entry.Attribute);
				writer.Write(entry.Level);
				writer.Write(entry.Percent);
			}
			return stream.ToArray();
		}

		internal static bool TryDecode(byte[] blob, out List<Entry> entries)
		{
			entries = new List<Entry>();
			if (blob == null || blob.Length % EntrySize != 0)
				return false;
			using var reader = new BinaryReader(new MemoryStream(blob));
			for (int i = 0; i < blob.Length; i += EntrySize)
				entries.Add(new Entry { Attribute = reader.ReadInt32(), Level = reader.ReadByte(), Percent = reader.ReadByte() });
			return true;
		}
	}
}
