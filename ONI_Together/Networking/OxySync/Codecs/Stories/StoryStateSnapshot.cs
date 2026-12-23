using System.Collections.Generic;

namespace ONI_Together.Networking.OxySync.Codecs.Stories
{
	/// <summary>One <c>StoryInstance</c> as captured from <c>StoryManager</c> on the host.</summary>
	internal sealed class StoryRecord
	{
		public string StoryId = string.Empty;
		public int WorldId;
		public int State;
		public float Retrofitted = -1f;
		public float Discovered = -1f;
		public float InProgress = -1f;
		public float Completed = -1f;

		// Bit 0 = BEGIN displayed, bit 1 = NORMAL, bit 2 = COMPLETE (EventInfoDataHelper.PopupType).
		public int PopupDisplayedMask;

		// EventInfoDataHelper.PopupType of the pending popup, or -1 (NONE).
		public int PendingType = -1;

		public bool DisplayImmediate;

		// Network identities of the pending popup's minion portraits; -1 entries are empty slots.
		public List<int> PendingMinionNetIds = new List<int>();
	}

	/// <summary>One criteria entry of a <c>QuestInstance</c> (see <c>QuestInstance.CriteriaState</c>).</summary>
	internal sealed class QuestCriteriaRecord
	{
		public int CriteriaIdHash;
		public int Handle;
		public int CurrentCount;
		public uint SatisfactionState;
		public bool HasSatisfyingItems;
		public List<string> SatisfyingItemNames = new List<string>();
		public bool HasCurrentValues;
		public List<float> CurrentValues = new List<float>();
	}

	/// <summary>One <c>QuestInstance</c> as captured from <c>QuestManager</c> on the host.</summary>
	internal sealed class QuestRecord
	{
		public int OwnerHash;
		public int QuestIdHash;
		public int CurrentState;
		public float CurrentProgress;
		public List<QuestCriteriaRecord> Criteria = new List<QuestCriteriaRecord>();
	}

	/// <summary>
	/// Host-authoritative snapshot of everything story traits persist outside their
	/// state machines: story states/telemetry/popups, quest progress and story lore
	/// unlocks. Captured from <c>StoryManager</c>, <c>QuestManager</c> and
	/// <c>Unlocks</c> (decompilation references of the same names).
	/// </summary>
	internal sealed class StoryStateSnapshot
	{
		public List<StoryRecord> Stories = new List<StoryRecord>();
		public List<QuestRecord> Quests = new List<QuestRecord>();

		// Story-related ids from Unlocks.GetAllUnlockedIds() (story_trait lore ids
		// and <story>_STORY_COMPLETE ids only; unrelated profile unlocks stay local).
		public List<string> UnlockIds = new List<string>();
	}
}
