using System;
using System.Collections.Generic;
using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// Which achievements the colony has earned or can't earn anymore.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class AchievementSyncer : NetworkBehaviour
	{
		private const float CheckInterval = 1f;
		private const char Separator = '\n';
		private const char Failed = '!';

		private static readonly int StateHash = nameof(_state).GetHashCode();

		[SyncVar(SendMode = (int)PacketSendMode.Reliable)]
		private string _state = "";

		private ColonyAchievementTracker _current;
		private string _applied;
		private float _timer;
		private int _sentCount;

		public override void OnSpawn()
		{
			NetId = nameof(AchievementSyncer).GetHashCode();
			base.OnSpawn();
			SyncInterval = 0.1f;
		}

		private void Update()
		{
			if (!inSession)
			{
				_state = "";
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

			if (isServer)
			{
				int count = 0;
				foreach (var status in tracker.achievements.Values)
					if (status.success || status.failed)
						count++;
				if (!loaded && count == _sentCount)
					return;
				_sentCount = count;
				_state = Read(tracker);
				return;
			}
			if (loaded)
			{
				_applied = null;
				CallCommand(nameof(CmdRequest));
			}
			if (_state == _applied)
				return;
			_applied = _state;
			Apply(tracker, _state);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequest()
		{
			if (isServer)
				MarkSyncVarAsDirty(StateHash);
		}

		private static string Read(ColonyAchievementTracker tracker)
		{
			var ids = new List<string>();
			foreach (var achievement in tracker.achievements)
			{
				if (achievement.Value.failed)
					ids.Add(Failed + achievement.Key);
				else if (achievement.Value.success)
					ids.Add(achievement.Key);
			}
			return string.Join(Separator.ToString(), ids);
		}

		private static void Apply(ColonyAchievementTracker tracker, string state)
		{
			using var _ = Profiler.Scope();
			foreach (var entry in state.Split(new[] { Separator }, StringSplitOptions.RemoveEmptyEntries))
			{
				bool failed = entry[0] == Failed;
				if (!tracker.achievements.TryGetValue(failed ? entry.Substring(1) : entry, out var status))
					continue;
				if (failed)
					status.failed = true;
				else if (!status.success)
					Earn(tracker, entry, status);
			}
		}

		private static void Earn(ColonyAchievementTracker tracker, string id, ColonyAchievementStatus status)
		{
			status.success = true;
			tracker.completedAchievementsToDisplay.Add(id);
			ColonyAchievementTracker.UnlockPlatformAchievement(id);
			// Not TriggerNewAchievementCompleted: the victory scene pauses the game, and that would pause it for everyone.
			Messenger.Instance.QueueMessage(new AchievementEarnedMessage());
		}
	}
}
