using System;
using System.Collections.Generic;
using System.IO;
using KSerialization;
using ONI_Together.DebugTools;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// The counters behind the progress in the achievement list. Only the host ever counted,
	// clients stared at a proud zero for hundreds of cycles. What a joke, and it's our joke.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class AchievementProgressSyncer : NetworkBehaviour
	{
		private const float CheckInterval = 5f;

		private static readonly int ProgressHash = nameof(_progress).GetHashCode();

		[SyncVar(Hook = nameof(OnProgressChanged), SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _progress = Array.Empty<byte>();

		private ColonyAchievementTracker _current;
		private byte[] _last = Array.Empty<byte>();
		private float _timer;

		public override void OnSpawn()
		{
			NetId = nameof(AchievementProgressSyncer).GetHashCode();
			base.OnSpawn();
			InterestGroup = -1;
		}

		private void Update()
		{
			if (!inSession)
			{
				_current = null;
				return;
			}
			_timer += Time.unscaledDeltaTime;
			if (_timer < CheckInterval)
				return;
			_timer = 0f;

			var tracker = SaveGame.Instance != null ? SaveGame.Instance.ColonyAchievementTracker : null;
			if (tracker == null || !tracker.isSpawned)
				return;
			bool loaded = _current != tracker;
			_current = tracker;
			if (!isServer)
			{
				if (loaded)
					CallCommand(nameof(CmdRequest));
				return;
			}

			using var _ = Profiler.Scope();
			var progress = Encode(tracker);
			if (progress.AsSpan().SequenceEqual(_last))
				return;
			_last = progress;
			_progress = progress;
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequest()
		{
			if (isServer)
				MarkSyncVarAsDirty(ProgressHash);
		}

		private void OnProgressChanged(byte[] oldValue, byte[] newValue)
		{
			using var _ = Profiler.Scope();
			var tracker = SaveGame.Instance != null ? SaveGame.Instance.ColonyAchievementTracker : null;
			if (isServer || tracker == null || newValue == null || newValue.Length == 0)
				return;
			try
			{
				Apply(tracker, newValue);
			}
			catch (EndOfStreamException)
			{
				DebugConsole.LogWarning("[AchievementProgressSyncer] Got incomplete data");
			}
		}

		private static byte[] Encode(ColonyAchievementTracker tracker)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream);
			Write(writer, tracker.fetchAutomatedChoreDeliveries);
			Write(writer, tracker.fetchDupeChoreDeliveries);
			Write(writer, tracker.cyclesRocketDupeMoraleAboveRequirement);
			writer.Write(tracker.dupesCompleteChoresInSuits.Count);
			foreach (var entry in tracker.dupesCompleteChoresInSuits)
			{
				writer.Write(entry.Key);
				writer.Write(entry.Value.Count);
				foreach (int id in entry.Value)
					writer.Write(id);
			}
			Write(writer, tracker.tamedCritterTypes);
			Write(writer, tracker.analyzedSeeds);
			// Whole steps are enough for the list.
			writer.Write(Mathf.Floor(tracker.totalMaterialsHarvestFromPOI));
			writer.Write(Mathf.Floor(tracker.radBoltTravelDistance));
			writer.Write(tracker.deadDupeCounter);
			writer.Write(tracker.geothermalProgress);
			writer.Write(tracker.defrostedDuplicant);
			writer.Write(tracker.harvestAHiveWithoutGettingStung);
			writer.Write(tracker.efficientlyGatheredData);
			writer.Write(tracker.fullyBoostedBionic);
			writer.Flush();
			return stream.ToArray();
		}

		private static void Apply(ColonyAchievementTracker tracker, byte[] progress)
		{
			using var reader = new BinaryReader(new MemoryStream(progress));
			tracker.fetchAutomatedChoreDeliveries = ReadCounts(reader);
			tracker.fetchDupeChoreDeliveries = ReadCounts(reader);
			tracker.cyclesRocketDupeMoraleAboveRequirement = ReadCounts(reader);
			var suits = new Dictionary<int, List<int>>();
			for (int i = reader.ReadInt32(); i > 0; i--)
			{
				int cycle = reader.ReadInt32();
				var ids = new List<int>();
				for (int j = reader.ReadInt32(); j > 0; j--)
					ids.Add(reader.ReadInt32());
				suits[cycle] = ids;
			}
			tracker.dupesCompleteChoresInSuits = suits;
			tracker.tamedCritterTypes = ReadTags(reader);
			tracker.analyzedSeeds = ReadTags(reader);
			tracker.totalMaterialsHarvestFromPOI = reader.ReadSingle();
			tracker.radBoltTravelDistance = reader.ReadSingle();
			tracker.deadDupeCounter = reader.ReadInt32();
			tracker.geothermalProgress = reader.ReadInt32();
			tracker.defrostedDuplicant = reader.ReadBoolean();
			tracker.harvestAHiveWithoutGettingStung = reader.ReadBoolean();
			tracker.efficientlyGatheredData = reader.ReadBoolean();
			tracker.fullyBoostedBionic = reader.ReadBoolean();
		}

		internal static void Write(BinaryWriter writer, Dictionary<int, int> counts)
		{
			writer.Write(counts.Count);
			foreach (var entry in counts)
			{
				writer.Write(entry.Key);
				writer.Write(entry.Value);
			}
		}

		internal static Dictionary<int, int> ReadCounts(BinaryReader reader)
		{
			var counts = new Dictionary<int, int>();
			for (int i = reader.ReadInt32(); i > 0; i--)
			{
				int key = reader.ReadInt32();
				counts[key] = reader.ReadInt32();
			}
			return counts;
		}

		internal static void Write(BinaryWriter writer, HashSet<Tag> tags)
		{
			writer.Write(tags.Count);
			foreach (var tag in tags)
				writer.Write(tag.Name ?? "");
		}

		internal static HashSet<Tag> ReadTags(BinaryReader reader)
		{
			var tags = new HashSet<Tag>();
			for (int i = reader.ReadInt32(); i > 0; i--)
				tags.Add(new Tag(reader.ReadString()));
			return tags;
		}
	}
}
