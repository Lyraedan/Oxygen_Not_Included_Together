using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Shared.OxySync;

namespace ONI_Together.Networking.OxySync.Codecs.Stories
{
	internal sealed class StoryStateCodec : ICodec<StoryStateSnapshot>
	{
		public static readonly StoryStateCodec Instance = new StoryStateCodec();

		private const byte CurrentVersion = 1;
		private const int MaxEntryCount = 100000;

		public byte[] Encode(StoryStateSnapshot snapshot)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);

			writer.Write(CurrentVersion);

			var stories = new List<StoryRecord>(snapshot?.Stories ?? new List<StoryRecord>());
			stories.Sort((a, b) => string.CompareOrdinal(a?.StoryId ?? string.Empty, b?.StoryId ?? string.Empty));
			writer.Write(stories.Count);
			for (int i = 0; i < stories.Count; i++)
			{
				var story = stories[i];
				writer.Write(story?.StoryId ?? string.Empty);
				writer.Write(story?.WorldId ?? 0);
				writer.Write(story?.State ?? 0);
				writer.Write(story?.Retrofitted ?? -1f);
				writer.Write(story?.Discovered ?? -1f);
				writer.Write(story?.InProgress ?? -1f);
				writer.Write(story?.Completed ?? -1f);
				writer.Write(story?.PopupDisplayedMask ?? 0);
				writer.Write(story?.PendingType ?? -1);
				writer.Write(story?.DisplayImmediate ?? false);

				var minions = story?.PendingMinionNetIds ?? new List<int>();
				writer.Write(minions.Count);
				for (int j = 0; j < minions.Count; j++)
					writer.Write(minions[j]);
			}

			var quests = new List<QuestRecord>(snapshot?.Quests ?? new List<QuestRecord>());
			quests.Sort((a, b) =>
			{
				int byOwner = (a?.OwnerHash ?? 0).CompareTo(b?.OwnerHash ?? 0);
				return byOwner != 0 ? byOwner : (a?.QuestIdHash ?? 0).CompareTo(b?.QuestIdHash ?? 0);
			});
			writer.Write(quests.Count);
			for (int i = 0; i < quests.Count; i++)
			{
				var quest = quests[i];
				writer.Write(quest?.OwnerHash ?? 0);
				writer.Write(quest?.QuestIdHash ?? 0);
				writer.Write(quest?.CurrentState ?? 0);
				writer.Write(quest?.CurrentProgress ?? 0f);

				var criteria = new List<QuestCriteriaRecord>(quest?.Criteria ?? new List<QuestCriteriaRecord>());
				criteria.Sort((a, b) => (a?.CriteriaIdHash ?? 0).CompareTo(b?.CriteriaIdHash ?? 0));
				writer.Write(criteria.Count);
				for (int j = 0; j < criteria.Count; j++)
				{
					var entry = criteria[j];
					writer.Write(entry?.CriteriaIdHash ?? 0);
					writer.Write(entry?.Handle ?? 0);
					writer.Write(entry?.CurrentCount ?? 0);
					writer.Write(entry?.SatisfactionState ?? 0u);
					writer.Write(entry?.HasSatisfyingItems ?? false);

					var items = entry?.SatisfyingItemNames ?? new List<string>();
					writer.Write(items.Count);
					for (int k = 0; k < items.Count; k++)
						writer.Write(items[k] ?? string.Empty);

					writer.Write(entry?.HasCurrentValues ?? false);

					var values = entry?.CurrentValues ?? new List<float>();
					writer.Write(values.Count);
					for (int k = 0; k < values.Count; k++)
						writer.Write(values[k]);
				}
			}

			var unlocks = new List<string>(snapshot?.UnlockIds ?? new List<string>());
			unlocks.Sort(StringComparer.Ordinal);
			writer.Write(unlocks.Count);
			for (int i = 0; i < unlocks.Count; i++)
				writer.Write(unlocks[i] ?? string.Empty);

			return stream.ToArray();
		}

		public bool TryDecode(byte[] data, out StoryStateSnapshot snapshot)
		{
			snapshot = null;
			if (data == null || data.Length == 0)
				return false;

			try
			{
				using var stream = new MemoryStream(data, writable: false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);

				if (reader.ReadByte() != CurrentVersion)
					return false;

				var result = new StoryStateSnapshot();

				int storyCount = ReadCount(reader);
				if (storyCount < 0)
					return false;
				for (int i = 0; i < storyCount; i++)
				{
					var story = new StoryRecord
					{
						StoryId = reader.ReadString(),
						WorldId = reader.ReadInt32(),
						State = reader.ReadInt32(),
						Retrofitted = reader.ReadSingle(),
						Discovered = reader.ReadSingle(),
						InProgress = reader.ReadSingle(),
						Completed = reader.ReadSingle(),
						PopupDisplayedMask = reader.ReadInt32(),
						PendingType = reader.ReadInt32(),
						DisplayImmediate = reader.ReadBoolean(),
					};

					int minionCount = ReadCount(reader);
					if (minionCount < 0)
						return false;
					for (int j = 0; j < minionCount; j++)
						story.PendingMinionNetIds.Add(reader.ReadInt32());

					result.Stories.Add(story);
				}

				int questCount = ReadCount(reader);
				if (questCount < 0)
					return false;
				for (int i = 0; i < questCount; i++)
				{
					var quest = new QuestRecord
					{
						OwnerHash = reader.ReadInt32(),
						QuestIdHash = reader.ReadInt32(),
						CurrentState = reader.ReadInt32(),
						CurrentProgress = reader.ReadSingle(),
					};

					int criteriaCount = ReadCount(reader);
					if (criteriaCount < 0)
						return false;
					for (int j = 0; j < criteriaCount; j++)
					{
						var entry = new QuestCriteriaRecord
						{
							CriteriaIdHash = reader.ReadInt32(),
							Handle = reader.ReadInt32(),
							CurrentCount = reader.ReadInt32(),
							SatisfactionState = reader.ReadUInt32(),
							HasSatisfyingItems = reader.ReadBoolean(),
						};

						int itemCount = ReadCount(reader);
						if (itemCount < 0)
							return false;
						for (int k = 0; k < itemCount; k++)
							entry.SatisfyingItemNames.Add(reader.ReadString());

						entry.HasCurrentValues = reader.ReadBoolean();

						int valueCount = ReadCount(reader);
						if (valueCount < 0)
							return false;
						for (int k = 0; k < valueCount; k++)
							entry.CurrentValues.Add(reader.ReadSingle());

						quest.Criteria.Add(entry);
					}

					result.Quests.Add(quest);
				}

				int unlockCount = ReadCount(reader);
				if (unlockCount < 0)
					return false;
				for (int i = 0; i < unlockCount; i++)
					result.UnlockIds.Add(reader.ReadString());

				snapshot = result;
				return true;
			}
			catch (Exception)
			{
				return false;
			}
		}

		private static int ReadCount(BinaryReader reader)
		{
			int count = reader.ReadInt32();
			return count < 0 || count > MaxEntryCount ? -1 : count;
		}
	}
}
