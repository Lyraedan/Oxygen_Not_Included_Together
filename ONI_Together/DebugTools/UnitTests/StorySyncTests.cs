using System;
using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Codecs.Stories;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.OxySync.StateMachines;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class StorySyncTests
	{
		[UnitTest(name: "Story state codec round-trip", category: "OxySync")]
		public static UnitTestResult StateRoundTrip()
		{
			var input = new StoryStateSnapshot();
			input.Stories.Add(new StoryRecord
			{
				StoryId = "FossilHunt",
				WorldId = 3,
				State = 2,
				Retrofitted = 1.5f,
				Discovered = 2.5f,
				InProgress = 3.5f,
				Completed = -1f,
				PopupDisplayedMask = 1,
				PendingType = 2,
			});
			input.Stories[0].PendingMinionNetIds.AddRange(new[] { 42, 0, -798371371 });

			var quest = new QuestRecord
			{
				OwnerHash = 12345,
				QuestIdHash = 6789,
				CurrentState = 1,
				CurrentProgress = 0.5f,
			};
			quest.Criteria.Add(new QuestCriteriaRecord
			{
				CriteriaIdHash = 111,
				Handle = 0,
				CurrentCount = 2,
				SatisfactionState = 5u,
				HasSatisfyingItems = true,
				HasCurrentValues = true,
			});
			quest.Criteria[0].SatisfyingItemNames.AddRange(new[] { "Puft", "" });
			quest.Criteria[0].CurrentValues.AddRange(new[] { 12.25f, -3.5f });
			quest.Criteria.Add(new QuestCriteriaRecord
			{
				CriteriaIdHash = 222,
				Handle = 1,
				CurrentCount = 0,
				SatisfactionState = 0u,
				HasSatisfyingItems = false,
				HasCurrentValues = false,
			});
			input.Quests.Add(quest);

			input.UnlockIds.AddRange(new[] { "story_trait_fossilhunt_initial", "FossilHunt_STORY_COMPLETE" });

			byte[] data = StoryStateCodec.Instance.Encode(input);
			if (!StoryStateCodec.Instance.TryDecode(data, out var output))
				return UnitTestResult.Fail("Failed to decode encoded story state");

			if (output.Stories.Count != 1)
				return UnitTestResult.Fail("Story count mismatch");

			var story = output.Stories[0];
			if (story.StoryId != "FossilHunt" || story.WorldId != 3 || story.State != 2)
				return UnitTestResult.Fail("Story identity/state mismatch");
			if (story.Retrofitted != 1.5f || story.Discovered != 2.5f || story.InProgress != 3.5f || story.Completed != -1f)
				return UnitTestResult.Fail("Telemetry mismatch");
			if (story.PopupDisplayedMask != 1 || story.PendingType != 2)
				return UnitTestResult.Fail("Popup fields mismatch");
			if (story.PendingMinionNetIds.Count != 3 || story.PendingMinionNetIds[0] != 42 || story.PendingMinionNetIds[1] != 0 || story.PendingMinionNetIds[2] != -798371371)
				return UnitTestResult.Fail("Pending minion net ids mismatch");

			if (output.Quests.Count != 1)
				return UnitTestResult.Fail("Quest count mismatch");

			var decodedQuest = output.Quests[0];
			if (decodedQuest.OwnerHash != 12345 || decodedQuest.QuestIdHash != 6789 || decodedQuest.CurrentState != 1 || decodedQuest.CurrentProgress != 0.5f)
				return UnitTestResult.Fail("Quest header mismatch");
			if (decodedQuest.Criteria.Count != 2)
				return UnitTestResult.Fail("Quest criteria count mismatch");

			var criteria = decodedQuest.Criteria[0];
			if (criteria.CriteriaIdHash != 111 || criteria.Handle != 0 || criteria.CurrentCount != 2 || criteria.SatisfactionState != 5u)
				return UnitTestResult.Fail("Quest criteria header mismatch");
			if (!criteria.HasSatisfyingItems || criteria.SatisfyingItemNames.Count != 2 || criteria.SatisfyingItemNames[0] != "Puft" || criteria.SatisfyingItemNames[1] != "")
				return UnitTestResult.Fail("Quest satisfying items mismatch");
			if (!criteria.HasCurrentValues || criteria.CurrentValues.Count != 2 || criteria.CurrentValues[0] != 12.25f || criteria.CurrentValues[1] != -3.5f)
				return UnitTestResult.Fail("Quest current values mismatch");
			if (decodedQuest.Criteria[1].HasSatisfyingItems || decodedQuest.Criteria[1].HasCurrentValues)
				return UnitTestResult.Fail("Empty quest criteria flags mismatch");

			if (output.UnlockIds.Count != 2
				|| !output.UnlockIds.Contains("story_trait_fossilhunt_initial")
				|| !output.UnlockIds.Contains("FossilHunt_STORY_COMPLETE"))
				return UnitTestResult.Fail("Unlock ids mismatch");

			return UnitTestResult.Pass("Story state codec round-trips");
		}

		[UnitTest(name: "Story state encoding is deterministic", category: "OxySync")]
		public static UnitTestResult StateEncodingIsDeterministic()
		{
			var a = new StoryStateSnapshot();
			a.Stories.Add(new StoryRecord { StoryId = "LonelyMinion", State = 1 });
			a.Stories.Add(new StoryRecord { StoryId = "FossilHunt", State = 3 });
			a.UnlockIds.AddRange(new[] { "story_trait_z", "story_trait_a" });

			var b = new StoryStateSnapshot();
			b.Stories.Add(new StoryRecord { StoryId = "FossilHunt", State = 3 });
			b.Stories.Add(new StoryRecord { StoryId = "LonelyMinion", State = 1 });
			b.UnlockIds.AddRange(new[] { "story_trait_a", "story_trait_z" });

			byte[] dataA = StoryStateCodec.Instance.Encode(a);
			byte[] dataB = StoryStateCodec.Instance.Encode(b);
			if (!BytesEqual(dataA, dataB))
				return UnitTestResult.Fail("Equivalent story snapshots encoded to different bytes");

			return UnitTestResult.Pass("Story snapshot fields encode in stable order");
		}

		[UnitTest(name: "Story state codec rejects malformed data", category: "OxySync")]
		public static UnitTestResult RejectsMalformedData()
		{
			if (StoryStateCodec.Instance.TryDecode(null, out _))
				return UnitTestResult.Fail("Null data decoded");
			if (StoryStateCodec.Instance.TryDecode(Array.Empty<byte>(), out _))
				return UnitTestResult.Fail("Empty data decoded");
			if (StoryStateCodec.Instance.TryDecode(new byte[] { 99, 1, 2, 3 }, out _))
				return UnitTestResult.Fail("Unknown version decoded");
			if (StoryStateCodec.Instance.TryDecode(new byte[] { 1, 255, 255, 255, 127 }, out _))
				return UnitTestResult.Fail("Truncated data decoded");

			return UnitTestResult.Pass("Malformed story data is rejected");
		}

		[UnitTest(name: "Story unlock filter", category: "OxySync")]
		public static UnitTestResult StoryUnlockFilter()
		{
			if (!StorySyncer.IsStoryUnlockId("story_trait_fossilhunt_initial"))
				return UnitTestResult.Fail("Initial lore id not recognised");
			if (!StorySyncer.IsStoryUnlockId("story_trait_critter_manipulator_puft"))
				return UnitTestResult.Fail("Per-species lore id not recognised");
			if (!StorySyncer.IsStoryUnlockId("MegaBrainTank_STORY_COMPLETE"))
				return UnitTestResult.Fail("Story complete id not recognised");
			if (StorySyncer.IsStoryUnlockId("surfacebreach"))
				return UnitTestResult.Fail("Unrelated unlock recognised");
			if (StorySyncer.IsStoryUnlockId("story"))
				return UnitTestResult.Fail("Partial prefix recognised");
			if (StorySyncer.IsStoryUnlockId(string.Empty))
				return UnitTestResult.Fail("Empty id recognised");
			if (StorySyncer.IsStoryUnlockId(null))
				return UnitTestResult.Fail("Null id recognised");

			return UnitTestResult.Pass("Story unlock filter behaves");
		}

		[UnitTest(name: "Story notification tags", category: "OxySync")]
		public static UnitTestResult NotificationTags()
		{
			string storyTag = StorySyncer.MakeStoryTag("FossilHunt", 2);
			if (storyTag != "story:FossilHunt:2")
				return UnitTestResult.Fail("Story tag format mismatch");
			if (!StorySyncer.IsStoryNotificationTag(storyTag))
				return UnitTestResult.Fail("Story tag not recognised");

			string traitTag = StorySyncer.MakeTraitTag("Gravitas");
			if (traitTag != "trait:Gravitas")
				return UnitTestResult.Fail("Trait tag format mismatch");
			if (!StorySyncer.IsStoryNotificationTag(traitTag))
				return UnitTestResult.Fail("Trait tag not recognised");

			if (StorySyncer.IsStoryNotificationTag("some_other_notification"))
				return UnitTestResult.Fail("Foreign tag recognised");
			if (StorySyncer.IsStoryNotificationTag(string.Empty))
				return UnitTestResult.Fail("Empty tag recognised");
			if (StorySyncer.IsStoryNotificationTag(null))
				return UnitTestResult.Fail("Null tag recognised");

			return UnitTestResult.Pass("Story notification tags behave");
		}

		[UnitTest(name: "Lonely minion blinds follow finished quests", category: "OxySync")]
		public static UnitTestResult BlindsFollowFinishedQuests()
		{
			var cases = new[] { (0f, 0), (0.3f, 0), (1f / 3f, 1), (0.55f, 1), (2f / 3f, 2), (0.95f, 2), (1f, 3) };
			foreach (var (progress, expected) in cases)
			{
				int actual = LonelyMinionHouseStateSyncer.FinishedQuestCount(progress);
				if (actual != expected)
					return UnitTestResult.Fail($"Progress {progress} opened {actual} blinds, expected {expected}");
			}

			return UnitTestResult.Pass("Blinds open once per finished quest");
		}

		private static bool BytesEqual(byte[] left, byte[] right)
		{
			if (ReferenceEquals(left, right))
				return true;
			if (left == null || right == null || left.Length != right.Length)
				return false;
			for (int i = 0; i < left.Length; i++)
			{
				if (left[i] != right[i])
					return false;
			}
			return true;
		}
	}
}
