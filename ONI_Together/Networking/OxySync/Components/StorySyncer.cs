using System;
using System.Collections.Generic;
using Database;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Codecs.Stories;
using ONI_Together.Networking.OxySync.StateMachines;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using STRINGS;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
    /// <summary>
    /// Host-authoritative world-level sync for story traits (decompilation:
    /// StoryManager, StoryInstance, StoryTraitStateMachine\T). Mirrors the
    /// ResearchSyncer pattern: a blob SyncVar snapshot of every StoryInstance
    /// (state, telemetry, displayed/pending popups), all QuestInstances and the
    /// story-related Unlocks, with PlayerJoinReconciler full resync for late
    /// joiners. Per-trait state machine parameters/fields live in the
    /// StateMachines\StoryTraitStateSyncers syncers.
    ///
    /// Popups: the host keeps vanilla behaviour. On clients, StoryManager popups
    /// and focus sequences are suppressed (StorySyncPatches) and instead rebuilt
    /// locally ("replicas") from the client trait definitions when the mirrored
    /// notification is clicked or a DisplayImmediate popup arrives. Replica option
    /// clicks are forwarded as commands so lore unlocks and story progression
    /// still happen exactly once, on the host. While a command runs on the host,
    /// the "remote bridge" suppresses host-side screens (focus sequence, popup
    /// screen, codex opening) that the requesting client already shows locally.
    /// </summary>
    [SkipSaveFileSerialization]
    [FixedInterestGroup]
    public class StorySyncer : NetworkBehaviour
    {
        private const float CaptureInterval = 0.5f;
        private const float FullResyncInterval = 15f;
        private const float ClientRequestRetryInterval = 2f;
        private const string LogPrefix = "[StorySyncer] ";

        private static readonly int StoryBlobHash = nameof(_storyBlob).GetHashCode();
        private static readonly Dictionary<string, bool> DisplayImmediateByStory = new Dictionary<string, bool>(StringComparer.Ordinal);

        private static int _bridgeDepth;

        public static StorySyncer Instance { get; private set; }

        public static bool IsBridgeActive => _bridgeDepth > 0;

        public static bool IsShowingReplica { get; private set; }

        [SyncVar(Hook = nameof(OnStoriesChanged), SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
        private byte[] _storyBlob = Array.Empty<byte>();

        private bool _dirty = true;
        private float _captureTimer;
        private float _nextFullResyncTime;
        private PlayerJoinReconciler _joinReconciler;

        private bool _hasReceivedSnapshot;
        private float _requestRetryTimer;
        private byte[] _pendingClientBlob;

        private readonly HashSet<string> _autoShownPending = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _openReplicaStories = new HashSet<string>(StringComparer.Ordinal);
        private bool _fossilRevealed;

        public override void OnSpawn()
        {
            NetId = nameof(StoryManager).GetHashCode();
            InterestGroup = -1;
            base.OnSpawn();

            Instance = this;
            SyncInterval = 0.1f;
            _dirty = true;
            _captureTimer = CaptureInterval;
            _nextFullResyncTime = Time.unscaledTime + FullResyncInterval;
        }

        public override void OnCleanUp()
        {
            if (Instance == this)
                Instance = null;

            _pendingClientBlob = null;
            _hasReceivedSnapshot = false;
            _autoShownPending.Clear();
            _openReplicaStories.Clear();
            _fossilRevealed = false;
            _joinReconciler.Reset();

            base.OnCleanUp();
        }

        public static void PushBridge()
        {
            _bridgeDepth++;
        }

        public static void PopBridge()
        {
            if (_bridgeDepth > 0)
                _bridgeDepth--;
        }

        public static void MarkDirty()
        {
            if (Instance != null)
                Instance._dirty = true;
        }

        /// <summary>Called from the StoryManager.DisplayPopup postfix on the host.</summary>
        public static void RecordDisplayImmediate(string storyId, bool displayImmediate)
        {
            if (!string.IsNullOrEmpty(storyId))
                DisplayImmediateByStory[storyId] = displayImmediate;
        }

        /// <summary>
        /// Story lore unlocks are the only profile unlocks replicated to clients
        /// (silently, to avoid duplicate codex notifications on top of the synced
        /// host notifications). Covers story_trait_* lore ids (including the
        /// per-species critter manipulator and per-digsite fossil hunt ids) and
        /// StoryManager's <c>&lt;id&gt;_STORY_COMPLETE</c> ids.
        /// </summary>
        public static bool IsStoryUnlockId(string unlockId)
        {
            return !string.IsNullOrEmpty(unlockId)
                && (unlockId.StartsWith("story_trait", StringComparison.Ordinal)
                    || unlockId.EndsWith("_STORY_COMPLETE", StringComparison.Ordinal));
        }

        public static string MakeStoryTag(string storyId, int popupType)
        {
            return "story:" + storyId + ":" + popupType;
        }

        public static string MakeTraitTag(string traitKey)
        {
            return "trait:" + traitKey;
        }

        public static bool IsStoryNotificationTag(string tag)
        {
            return !string.IsNullOrEmpty(tag)
                && (tag.StartsWith("story:", StringComparison.Ordinal)
                    || tag.StartsWith("trait:", StringComparison.Ordinal));
        }

        /// <summary>Called from NotificationSyncer when a synced story notification is clicked on a client.</summary>
        public static void HandleClientNotificationTag(string tag)
        {
            var instance = Instance;
            if (instance == null || string.IsNullOrEmpty(tag))
                return;

            using var _ = Profiler.Scope();

            if (tag.StartsWith("story:", StringComparison.Ordinal))
            {
                var parts = tag.Split(':');
                if (parts.Length < 3 || !int.TryParse(parts[2], out int popupType))
                    return;

                string storyId = parts[1];
                instance.ShowClientStoryPopupInternal(storyId, (EventInfoDataHelper.PopupType)popupType, null);
                instance.CallCommand(nameof(CmdStoryNotificationClicked), storyId, popupType);
                return;
            }

            if (tag.StartsWith("trait:", StringComparison.Ordinal))
            {
                string traitKey = tag.Substring("trait:".Length);
                if (traitKey != "LonelyKnock")
                    instance.ShowTraitEndReplicaInternal(traitKey);
                instance.CallCommand(nameof(CmdTraitNotificationClicked), traitKey);
            }
        }

        /// <summary>Shows the client intro popup replica for a trait (Gravitas/Hijacked intros).</summary>
        public static void ShowTraitIntroReplica(string traitKey)
        {
            if (Instance != null)
                Instance.ShowTraitIntroReplicaInternal(traitKey);
        }

        public static void HandleFossilSelect(FossilHuntInitializer.Instance smi)
        {
            var instance = Instance;
            if (instance == null || smi == null || StoryManager.Instance == null)
                return;

            var storyInstance = StoryManager.Instance.GetStoryInstance(Db.Get().Stories.FossilHunt.HashId);
            if (storyInstance != null && storyInstance.PendingType != EventInfoDataHelper.PopupType.NONE)
            {
                instance.ShowClientStoryPopupInternal("FossilHunt", storyInstance.PendingType, null);
                instance.CallCommand(nameof(CmdStoryNotificationClicked), "FossilHunt", (int)storyInstance.PendingType);
            }
        }

        public static void HandleLonelySelect(LonelyMinionHouse.Instance smi)
        {
            var instance = Instance;
            if (instance == null || smi == null || StoryManager.Instance == null)
                return;

            var storyInstance = StoryManager.Instance.GetStoryInstance(Db.Get().Stories.LonelyMinion.HashId);
            if (storyInstance != null && storyInstance.PendingType != EventInfoDataHelper.PopupType.NONE)
            {
                instance.ShowClientStoryPopupInternal("LonelyMinion", storyInstance.PendingType, null);
                instance.CallCommand(nameof(CmdStoryNotificationClicked), "LonelyMinion", (int)storyInstance.PendingType);
            }
        }

        public static void HandleMegaBrainSelect(MegaBrainTank tank)
        {
            var instance = Instance;
            if (instance == null || tank == null)
                return;

            var syncer = UnityEngine.Object.FindFirstObjectByType<MegaBrainTankStateSyncer>();
            if (syncer != null && syncer.IsEndNotificationPending)
            {
                instance.ShowTraitEndReplicaInternal("MegaBrain");
                instance.CallCommand(nameof(CmdTraitNotificationClicked), "MegaBrain");
                return;
            }

            if (syncer == null || !syncer.IsIntroDisplayed)
                instance.ShowTraitIntroReplicaInternal("MegaBrain");
        }

        public static void HandleGravitasSelect(GravitasCreatureManipulator.Instance smi)
        {
            var instance = Instance;
            if (instance == null || smi == null)
                return;

            var syncer = UnityEngine.Object.FindFirstObjectByType<GravitasCreatureManipulatorStateSyncer>();
            if (syncer != null && syncer.IsEndNotificationPending)
            {
                instance.ShowTraitEndReplicaInternal("Gravitas");
                instance.CallCommand(nameof(CmdTraitNotificationClicked), "Gravitas");
                return;
            }

            if (!smi.m_introPopupSeen)
                instance.ShowTraitIntroReplicaInternal("Gravitas");
        }

        public static void HandleHijackedSelect(HijackedHeadquarters.Instance smi)
        {
            var instance = Instance;
            if (instance == null || smi == null)
                return;

            var syncer = UnityEngine.Object.FindFirstObjectByType<HijackedHeadquartersStateSyncer>();
            if (syncer != null && syncer.IsEndNotificationPending)
            {
                instance.ShowTraitEndReplicaInternal("Hijacked");
                instance.CallCommand(nameof(CmdTraitNotificationClicked), "Hijacked");
                return;
            }

            if (!smi.m_introPopupSeen)
                instance.ShowTraitIntroReplicaInternal("Hijacked");
        }

        private void Update()
        {
            using var _ = Profiler.Scope();

            if (isServer)
            {
                UpdateHost();
                return;
            }

            if (isClient)
                UpdateClient();
        }

        private void UpdateHost()
        {
            if (!inSession || StoryManager.Instance == null)
                return;

            float dt = Time.unscaledDeltaTime;
            _captureTimer += dt;

            bool joined = _joinReconciler.Poll();
            bool fullResync = joined || Time.unscaledTime >= _nextFullResyncTime;
            if (fullResync)
                _nextFullResyncTime = Time.unscaledTime + FullResyncInterval;

            if (!_dirty && !fullResync && _captureTimer < CaptureInterval)
                return;

            _captureTimer = 0f;
            _dirty = false;
            CaptureAndPublish(fullResync);
        }

        private void UpdateClient()
        {
            float dt = Time.unscaledDeltaTime;

            if (!_hasReceivedSnapshot)
            {
                _requestRetryTimer += dt;
                if (_requestRetryTimer >= ClientRequestRetryInterval)
                {
                    _requestRetryTimer = 0f;
                    if (inSession)
                        CallCommand(nameof(CmdRequestSnapshot));
                }
            }

            if (_pendingClientBlob != null && IsClientReady())
            {
                byte[] blob = _pendingClientBlob;
                _pendingClientBlob = null;
                ApplySnapshotBlob(blob);
            }
        }

        private bool IsClientReady()
        {
            return MultiplayerSession.IsClient
                && inSession
                && StoryManager.Instance != null
                && Db.Get() != null
                && Game.Instance != null;
        }

        private void CaptureAndPublish(bool force)
        {
            var snapshot = CaptureSnapshot();
            byte[] next = StoryStateCodec.Instance.Encode(snapshot);
            if (!ByteArraysEqual(_storyBlob, next))
                _storyBlob = next;
            if (force)
                MarkSyncVarAsDirty(StoryBlobHash);
        }

        private StoryStateSnapshot CaptureSnapshot()
        {
            var snapshot = new StoryStateSnapshot();
            var manager = StoryManager.Instance;
            if (manager == null)
                return snapshot;

            foreach (var kvp in manager.GetStoryInstances())
            {
                var storyInstance = kvp.Value;
                if (storyInstance == null || string.IsNullOrEmpty(storyInstance.storyId))
                    continue;

                var record = new StoryRecord
                {
                    StoryId = storyInstance.storyId,
                    WorldId = storyInstance.worldId,
                    State = (int)storyInstance.CurrentState,
                    PendingType = (int)storyInstance.PendingType,
                    DisplayImmediate = DisplayImmediateByStory.TryGetValue(storyInstance.storyId, out bool immediate) && immediate,
                };

                var telemetry = storyInstance.Telemetry;
                record.Retrofitted = telemetry.Retrofitted;
                record.Discovered = telemetry.Discovered;
                record.InProgress = telemetry.InProgress;
                record.Completed = telemetry.Completed;

                int mask = 0;
                if (storyInstance.HasDisplayedPopup(EventInfoDataHelper.PopupType.BEGIN))
                    mask |= 1 << (int)EventInfoDataHelper.PopupType.BEGIN;
                if (storyInstance.HasDisplayedPopup(EventInfoDataHelper.PopupType.NORMAL))
                    mask |= 1 << (int)EventInfoDataHelper.PopupType.NORMAL;
                if (storyInstance.HasDisplayedPopup(EventInfoDataHelper.PopupType.COMPLETE))
                    mask |= 1 << (int)EventInfoDataHelper.PopupType.COMPLETE;
                record.PopupDisplayedMask = mask;

                if (storyInstance.PendingType != EventInfoDataHelper.PopupType.NONE
                    && storyInstance.EventInfo != null
                    && storyInstance.EventInfo.minions != null)
                {
                    for (int i = 0; i < storyInstance.EventInfo.minions.Length; i++)
                    {
                        var minion = storyInstance.EventInfo.minions[i];
                        record.PendingMinionNetIds.Add(minion != null ? ResolveNetId(minion) : -1);
                    }
                }

                snapshot.Stories.Add(record);
            }

            CaptureQuests(snapshot);

            var unlocks = Game.Instance != null ? Game.Instance.unlocks : null;
            if (unlocks != null)
            {
                foreach (string id in unlocks.GetAllUnlockedIds())
                {
                    if (IsStoryUnlockId(id))
                        snapshot.UnlockIds.Add(id);
                }
            }

            return snapshot;
        }

        private void CaptureQuests(StoryStateSnapshot snapshot)
        {
            var questManager = UnityEngine.Object.FindFirstObjectByType<QuestManager>();
            if (questManager == null)
                return;

            foreach (var ownerEntry in questManager.ownerToQuests)
            {
                if (ownerEntry.Value == null)
                    continue;

                foreach (var questEntry in ownerEntry.Value)
                {
                    var questInstance = questEntry.Value;
                    if (questInstance == null)
                        continue;

                    var record = new QuestRecord
                    {
                        OwnerHash = ownerEntry.Key,
                        QuestIdHash = questInstance.Id.HashValue,
                        CurrentState = (int)questInstance.CurrentState,
                        CurrentProgress = questInstance.CurrentProgress,
                    };

                    foreach (var criteriaEntry in questInstance.criteriaStates)
                    {
                        var criteriaState = criteriaEntry.Value;
                        var criteriaRecord = new QuestCriteriaRecord
                        {
                            CriteriaIdHash = criteriaEntry.Key,
                            Handle = criteriaState.Handle,
                            CurrentCount = criteriaState.CurrentCount,
                            SatisfactionState = criteriaState.SatisfactionState,
                            HasSatisfyingItems = criteriaState.SatisfyingItems != null,
                            HasCurrentValues = criteriaState.CurrentValues != null,
                        };

                        if (criteriaState.SatisfyingItems != null)
                        {
                            for (int i = 0; i < criteriaState.SatisfyingItems.Length; i++)
                            {
                                var tag = criteriaState.SatisfyingItems[i];
                                criteriaRecord.SatisfyingItemNames.Add(tag.IsValid ? tag.ToString() : string.Empty);
                            }
                        }

                        if (criteriaState.CurrentValues != null)
                            criteriaRecord.CurrentValues.AddRange(criteriaState.CurrentValues);

                        record.Criteria.Add(criteriaRecord);
                    }

                    snapshot.Quests.Add(record);
                }
            }
        }

        private void OnStoriesChanged(byte[] oldValue, byte[] newValue)
        {
            using var _ = Profiler.Scope();

            if (isServer || newValue == null || newValue.Length == 0 || !MultiplayerSession.IsClient)
                return;

            if (IsClientReady())
                ApplySnapshotBlob(newValue);
            else
                _pendingClientBlob = newValue;
        }

        private void ApplySnapshotBlob(byte[] blob)
        {
            if (!StoryStateCodec.Instance.TryDecode(blob, out var snapshot))
            {
                DebugConsole.LogWarning(LogPrefix + "Ignoring malformed story snapshot.");
                return;
            }

            ApplySnapshot(snapshot);
            _hasReceivedSnapshot = true;
        }

        private void ApplySnapshot(StoryStateSnapshot snapshot)
        {
            using var _ = Profiler.Scope();

            var manager = StoryManager.Instance;
            if (manager == null || snapshot == null)
                return;

            for (int i = 0; i < snapshot.Stories.Count; i++)
                ApplyStoryRecord(manager, snapshot.Stories[i]);

            for (int i = 0; i < snapshot.Quests.Count; i++)
                ApplyQuestRecord(snapshot.Quests[i]);

            var unlocks = Game.Instance != null ? Game.Instance.unlocks : null;
            if (unlocks != null)
            {
                for (int i = 0; i < snapshot.UnlockIds.Count; i++)
                {
                    string id = snapshot.UnlockIds[i];
                    if (!string.IsNullOrEmpty(id) && !unlocks.IsUnlocked(id))
                        unlocks.Unlock(id, shouldTryShowCodexNotification: false);
                }
            }
        }

        private void ApplyStoryRecord(StoryManager manager, StoryRecord record)
        {
            if (record == null || string.IsNullOrEmpty(record.StoryId))
                return;

            Story story = null;
            var stories = Db.Get().Stories.resources;
            for (int i = 0; i < stories.Count; i++)
            {
                if (stories[i] != null && stories[i].Id == record.StoryId)
                {
                    story = stories[i];
                    break;
                }
            }
            if (story == null)
                return;

            var storyInstance = manager.GetStoryInstance(story.HashId);
            if (storyInstance == null)
            {
                manager.ForceCreateStory(story, record.WorldId);
                storyInstance = manager.GetStoryInstance(story.HashId);
            }
            if (storyInstance == null)
                return;

            storyInstance.worldId = record.WorldId;

            var telemetry = storyInstance.Telemetry;
            telemetry.Retrofitted = record.Retrofitted;
            telemetry.Discovered = record.Discovered;
            telemetry.InProgress = record.InProgress;
            telemetry.Completed = record.Completed;

            // StoryInstance.popupDisplayedStates is private in vanilla; the
            // publicised assemblies expose it directly (see AGENTS.md).
            storyInstance.popupDisplayedStates = BuildDisplayedSet(record.PopupDisplayedMask);

            if (!_openReplicaStories.Contains(record.StoryId))
            {
                storyInstance.PendingType = (EventInfoDataHelper.PopupType)record.PendingType;
                storyInstance.EventInfo = null;
                storyInstance.Notification = null;
            }

            var desiredState = (StoryInstance.State)record.State;
            if (storyInstance.CurrentState != desiredState)
                storyInstance.CurrentState = desiredState;

            string pendingKey = record.StoryId + ":" + record.PendingType;
            if (record.PendingType == (int)EventInfoDataHelper.PopupType.NONE)
            {
                _autoShownPending.RemoveWhere(key => key.StartsWith(record.StoryId + ":", StringComparison.Ordinal));
            }
            else if (record.DisplayImmediate
                && !storyInstance.HasDisplayedPopup((EventInfoDataHelper.PopupType)record.PendingType)
                && !_autoShownPending.Contains(pendingKey)
                && !_openReplicaStories.Contains(record.StoryId))
            {
                _autoShownPending.Add(pendingKey);
                ShowClientStoryPopupInternal(record.StoryId, (EventInfoDataHelper.PopupType)record.PendingType, record);
            }

            if (record.StoryId == "FossilHunt"
                && record.State >= (int)StoryInstance.State.IN_PROGRESS
                && !_fossilRevealed)
            {
                _fossilRevealed = true;
                RevealFossilSites();
            }

            if (record.StoryId == "LonelyMinion" && desiredState == StoryInstance.State.COMPLETE)
                ApplyLonelyCompletion();
        }

        private static HashSet<EventInfoDataHelper.PopupType> BuildDisplayedSet(int mask)
        {
            var set = new HashSet<EventInfoDataHelper.PopupType>();
            if ((mask & (1 << (int)EventInfoDataHelper.PopupType.BEGIN)) != 0)
                set.Add(EventInfoDataHelper.PopupType.BEGIN);
            if ((mask & (1 << (int)EventInfoDataHelper.PopupType.NORMAL)) != 0)
                set.Add(EventInfoDataHelper.PopupType.NORMAL);
            if ((mask & (1 << (int)EventInfoDataHelper.PopupType.COMPLETE)) != 0)
                set.Add(EventInfoDataHelper.PopupType.COMPLETE);
            return set;
        }

        private void ApplyQuestRecord(QuestRecord record)
        {
            if (record == null || Db.Get() == null || Db.Get().Quests == null)
                return;

            Quest quest = null;
            var quests = Db.Get().Quests.resources;
            for (int i = 0; i < quests.Count; i++)
            {
                if (quests[i] != null && quests[i].IdHash.HashValue == record.QuestIdHash)
                {
                    quest = quests[i];
                    break;
                }
            }
            if (quest == null)
                return;

            var ownerId = new HashedString(record.OwnerHash);
            var questInstance = QuestManager.GetInstance(ownerId, quest);
            if (questInstance == null)
                questInstance = QuestManager.InitializeQuest(ownerId, quest);
            if (questInstance == null)
                return;

            // Direct state write without events: QuestProgressChanged already fired
            // on the host, and the LonelyMinionHouse QuestProgress parameter is
            // replicated by its own syncer. Firing here would re-run host-side
            // completion logic (CompleteStory signals, notifications) locally.
            var criteriaStates = new Dictionary<int, QuestInstance.CriteriaState>(record.Criteria.Count);
            for (int i = 0; i < record.Criteria.Count; i++)
            {
                var entry = record.Criteria[i];
                if (entry == null)
                    continue;

                var criteriaState = new QuestInstance.CriteriaState
                {
                    Handle = entry.Handle,
                    CurrentCount = entry.CurrentCount,
                    SatisfactionState = entry.SatisfactionState,
                };

                if (entry.HasSatisfyingItems)
                {
                    criteriaState.SatisfyingItems = new Tag[entry.SatisfyingItemNames.Count];
                    for (int j = 0; j < entry.SatisfyingItemNames.Count; j++)
                    {
                        string name = entry.SatisfyingItemNames[j];
                        criteriaState.SatisfyingItems[j] = string.IsNullOrEmpty(name) ? default(Tag) : new Tag(name);
                    }
                }

                if (entry.HasCurrentValues)
                    criteriaState.CurrentValues = entry.CurrentValues.ToArray();

                criteriaStates[entry.CriteriaIdHash] = criteriaState;
            }

            questInstance.criteriaStates = criteriaStates;
            questInstance.currentState = (Quest.State)record.CurrentState;
            questInstance.CurrentProgress = record.CurrentProgress;
        }

        private void RevealFossilSites()
        {
            var smi = FindTraitInstance<FossilHuntInitializer.Instance>(preferMainDigsite: true);
            if (smi == null)
                return;

            // FossilHuntInitializer.RevealMajor/MirrorFossilDigSites: fog reveal is
            // per-client state, so the client replays the host's reveal locally.
            smi.RevealMajorFossilDigSites();
            smi.RevealMinorFossilDigSites();
        }

        private void ApplyLonelyCompletion()
        {
            var smi = FindTraitInstance<LonelyMinionHouse.Instance>();
            if (smi == null)
                return;

            var go = smi.gameObject;
            if (go == null || go.GetComponent<TreeFilterable>() != null)
                return;

            // Storage-conversion tail of LonelyMinionHouse.OnCompleteStorySequence /
            // CompleteEvent (the miniature-to-duplicant conversion itself is
            // host-only; the real duplicant arrives via entity reconciliation).
            go.AddOrGet<TreeFilterable>();
            go.AddOrGet<BuildingEnabledButton>();

            var deconstructable = go.GetComponent<Deconstructable>();
            if (deconstructable != null)
                deconstructable.allowDeconstruction = true;

            var requireInputs = go.GetComponent<RequireInputs>();
            if (requireInputs != null)
                requireInputs.visualizeRequirements = RequireInputs.Requirements.None;

            var prioritizable = go.GetComponent<Prioritizable>();
            if (prioritizable != null)
                prioritizable.SetMasterPriority(new PrioritySetting(PriorityScreen.PriorityClass.basic, 5));

            var storage = go.GetComponent<Storage>();
            if (storage != null)
            {
                storage.allowItemRemoval = true;
                storage.showInUI = true;
                storage.showDescriptor = true;
                storage.OnWorkableEventCB = (Action<Workable, Workable.WorkableEvent>)Delegate.Combine(
                    storage.OnWorkableEventCB,
                    new Action<Workable, Workable.WorkableEvent>(smi.OnWorkStateChanged));
            }

            var filter = new FilteredStorage(go.GetComponent<KPrefabID>(), null, null, use_logic_meter: false, Db.Get().ChoreTypes.StorageFetch);
            filter.SetMeter(smi.meter);
            smi.storageFilter = filter;
            smi.meter = null;

            if (RootMenu.Instance != null)
                RootMenu.Instance.Refresh();
        }

        private void ShowClientStoryPopupInternal(string storyId, EventInfoDataHelper.PopupType popupType, StoryRecord record)
        {
            using var _ = Profiler.Scope();

            if (string.IsNullOrEmpty(storyId) || popupType == EventInfoDataHelper.PopupType.NONE)
                return;

            var manager = StoryManager.Instance;
            if (manager == null)
                return;

            Story story = null;
            var stories = Db.Get().Stories.resources;
            for (int i = 0; i < stories.Count; i++)
            {
                if (stories[i] != null && stories[i].Id == storyId)
                {
                    story = stories[i];
                    break;
                }
            }
            if (story == null)
                return;

            var storyInstance = manager.GetStoryInstance(story.HashId);
            if (storyInstance == null || storyInstance.HasDisplayedPopup(popupType))
                return;

            StoryManager.PopupInfo info;
            switch (storyId)
            {
                case "FossilHunt":
                {
                    var smi = FindTraitInstance<FossilHuntInitializer.Instance>(preferMainDigsite: true);
                    if (smi == null) return;
                    info = popupType == EventInfoDataHelper.PopupType.BEGIN ? smi.def.EventIntroInfo : smi.def.EventCompleteInfo;
                    break;
                }
                case "LonelyMinion":
                {
                    var smi = FindTraitInstance<LonelyMinionHouse.Instance>();
                    if (smi == null) return;
                    info = popupType == EventInfoDataHelper.PopupType.BEGIN ? smi.def.EventIntroInfo : smi.def.EventCompleteInfo;
                    break;
                }
                case "MorbRoverMaker":
                {
                    var smi = FindTraitInstance<MorbRoverMakerStorytrait.Instance>();
                    if (smi == null) return;
                    if (popupType == EventInfoDataHelper.PopupType.NORMAL)
                        info = smi.def.EventMachineRevealedInfo;
                    else if (popupType == EventInfoDataHelper.PopupType.BEGIN)
                        info = smi.def.EventIntroInfo;
                    else
                        info = smi.def.EventCompleteInfo;
                    break;
                }
                default:
                    return;
            }

            if (info.PopupType == EventInfoDataHelper.PopupType.NONE)
                return;

            GameObject[] minions = null;
            if (record != null && record.PendingMinionNetIds.Count > 0)
            {
                minions = new GameObject[record.PendingMinionNetIds.Count];
                for (int i = 0; i < record.PendingMinionNetIds.Count; i++)
                {
                    int netId = record.PendingMinionNetIds[i];
                    if (netId > 0
                        && NetworkIdentityRegistry.TryGet(netId, out var identity)
                        && identity != null)
                    {
                        minions[i] = identity.gameObject;
                    }
                }
            }

            var data = EventInfoDataHelper.GenerateStoryTraitData(
                info.Title, info.Description, info.CloseButtonText, info.TextureName,
                info.PopupType, info.CloseButtonToolTip, minions, null);

            int popupTypeValue = (int)popupType;
            if (data.options.Count > 0)
                data.options[0].callback = () => SendPopupOption(storyId, popupTypeValue, 0);

            if (info.extraButtons != null)
            {
                for (int i = 0; i < info.extraButtons.Length; i++)
                {
                    int optionIndex = i + 1;
                    var extra = info.extraButtons[i];
                    var option = data.SimpleOption(extra.ButtonText, () => SendPopupOption(storyId, popupTypeValue, optionIndex));
                    option.tooltip = extra.ButtonToolTip;
                }
            }

            // Mirrors StoryInstance.SetPopupData + OnPopupDisplayed, with the
            // option callback redirected to the host instead of running locally.
            storyInstance.EventInfo = data;
            storyInstance.PendingType = popupType;
            storyInstance.Notification = null;
            data.showCallback = (System.Action)Delegate.Combine(data.showCallback, new System.Action(() => MarkPopupDisplayed(storyId, storyInstance, popupType)));

            _openReplicaStories.Add(storyId);
            ShowReplicaPopup(data);
        }

        private void MarkPopupDisplayed(string storyId, StoryInstance storyInstance, EventInfoDataHelper.PopupType popupType)
        {
            if (storyInstance.popupDisplayedStates == null)
                storyInstance.popupDisplayedStates = new HashSet<EventInfoDataHelper.PopupType>();

            storyInstance.popupDisplayedStates.Add(popupType);
            storyInstance.EventInfo = null;
            storyInstance.Notification = null;
            storyInstance.PendingType = EventInfoDataHelper.PopupType.NONE;
            _openReplicaStories.Remove(storyId);
        }

        private void SendPopupOption(string storyId, int popupType, int optionIndex)
        {
            CallCommand(nameof(CmdStoryPopupOption), storyId, popupType, optionIndex);
        }

        private void ShowTraitEndReplicaInternal(string traitKey)
        {
            EventInfoData data;
            switch (traitKey)
            {
                case "MegaBrain":
                    data = EventInfoDataHelper.GenerateStoryTraitData(
                        CODEX.STORY_TRAITS.MEGA_BRAIN_TANK.END_POPUP.NAME,
                        CODEX.STORY_TRAITS.MEGA_BRAIN_TANK.END_POPUP.DESCRIPTION,
                        CODEX.STORY_TRAITS.MEGA_BRAIN_TANK.END_POPUP.BUTTON,
                        "braintankcomplete_kanim",
                        EventInfoDataHelper.PopupType.COMPLETE);
                    break;
                case "Gravitas":
                    data = EventInfoDataHelper.GenerateStoryTraitData(
                        CODEX.STORY_TRAITS.CRITTER_MANIPULATOR.END_POPUP.NAME,
                        CODEX.STORY_TRAITS.CRITTER_MANIPULATOR.END_POPUP.DESCRIPTION,
                        CODEX.STORY_TRAITS.CRITTER_MANIPULATOR.END_POPUP.BUTTON,
                        "crittermanipulatormorphmode_kanim",
                        EventInfoDataHelper.PopupType.COMPLETE);
                    break;
                case "Hijacked":
                    data = EventInfoDataHelper.GenerateStoryTraitData(
                        CODEX.STORY_TRAITS.HIJACK_HEADQUARTERS.END_POPUP.NAME,
                        CODEX.STORY_TRAITS.HIJACK_HEADQUARTERS.END_POPUP.DESCRIPTION,
                        CODEX.STORY_TRAITS.HIJACK_HEADQUARTERS.END_POPUP.BUTTON,
                        "printerceptorprintready_kanim",
                        EventInfoDataHelper.PopupType.COMPLETE);
                    break;
                default:
                    return;
            }

            ShowReplicaPopup(data);
        }

        private void ShowTraitIntroReplicaInternal(string traitKey)
        {
            EventInfoData data;
            switch (traitKey)
            {
                case "MegaBrain":
                    data = EventInfoDataHelper.GenerateStoryTraitData(
                        CODEX.STORY_TRAITS.MEGA_BRAIN_TANK.BEGIN_POPUP.NAME,
                        CODEX.STORY_TRAITS.MEGA_BRAIN_TANK.BEGIN_POPUP.DESCRIPTION,
                        CODEX.STORY_TRAITS.CLOSE_BUTTON,
                        "braintankdiscovered_kanim",
                        EventInfoDataHelper.PopupType.BEGIN,
                        null, null,
                        () => CallCommand(nameof(CmdTraitIntroClosed), "MegaBrain"));
                    break;
                case "Gravitas":
                    data = EventInfoDataHelper.GenerateStoryTraitData(
                        CODEX.STORY_TRAITS.CRITTER_MANIPULATOR.BEGIN_POPUP.NAME,
                        CODEX.STORY_TRAITS.CRITTER_MANIPULATOR.BEGIN_POPUP.DESCRIPTION,
                        CODEX.STORY_TRAITS.CLOSE_BUTTON,
                        "crittermanipulatoractivate_kanim",
                        EventInfoDataHelper.PopupType.BEGIN,
                        null, null,
                        () => CallCommand(nameof(CmdTraitIntroClosed), "Gravitas"));
                    break;
                case "Hijacked":
                    data = EventInfoDataHelper.GenerateStoryTraitData(
                        CODEX.STORY_TRAITS.HIJACK_HEADQUARTERS.BEGIN_POPUP.NAME,
                        CODEX.STORY_TRAITS.HIJACK_HEADQUARTERS.BEGIN_POPUP.DESCRIPTION,
                        CODEX.STORY_TRAITS.CLOSE_BUTTON,
                        "printerceptordiscovered_kanim",
                        EventInfoDataHelper.PopupType.BEGIN,
                        null, null,
                        () => CallCommand(nameof(CmdTraitIntroClosed), "Hijacked"));
                    break;
                default:
                    return;
            }

            ShowReplicaPopup(data);
        }

        private static void ShowReplicaPopup(EventInfoData data)
        {
            if (data == null)
                return;

            IsShowingReplica = true;
            try
            {
                EventInfoScreen.ShowPopup(data);
            }
            finally
            {
                IsShowingReplica = false;
            }
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
        private void CmdRequestSnapshot()
        {
            using var _ = Profiler.Scope();

            if (!isServer)
                return;

            _dirty = true;
            CaptureAndPublish(force: true);
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
        private void CmdStoryNotificationClicked(string storyId, int popupType)
        {
            using var _ = Profiler.Scope();

            if (!isServer)
                return;

            PushBridge();
            try
            {
                switch (storyId)
                {
                    case "FossilHunt":
                        FindTraitInstance<FossilHuntInitializer.Instance>(preferMainDigsite: true)?.OnNotificationClicked();
                        break;
                    case "LonelyMinion":
                        FindTraitInstance<LonelyMinionHouse.Instance>()?.OnNotificationClicked();
                        break;
                    case "MorbRoverMaker":
                        FindTraitInstance<MorbRoverMakerStorytrait.Instance>()?.OnNotificationClicked();
                        break;
                }
            }
            finally
            {
                PopBridge();
            }

            _dirty = true;
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
        private void CmdStoryPopupOption(string storyId, int popupType, int optionIndex)
        {
            using var _ = Profiler.Scope();

            if (!isServer)
                return;

            PushBridge();
            try
            {
                if (optionIndex == 0)
                {
                    switch (storyId)
                    {
                        case "FossilHunt":
                            FindTraitInstance<FossilHuntInitializer.Instance>(preferMainDigsite: true)?.OnPopupClosed();
                            break;
                        case "LonelyMinion":
                            FindTraitInstance<LonelyMinionHouse.Instance>()?.OnPopupClosed();
                            break;
                        case "MorbRoverMaker":
                            FindTraitInstance<MorbRoverMakerStorytrait.Instance>()?.OnPopupClosed();
                            break;
                    }
                }
                else if (storyId == "MorbRoverMaker" && popupType == (int)EventInfoDataHelper.PopupType.NORMAL)
                {
                    // MorbRoverMakerStorytrait.Def.EventMachineRevealedInfo extra
                    // buttons (Read Lore). The bridge suppresses the host-side
                    // codex opening; the client opens its own codex from the replica.
                    var smi = FindTraitInstance<MorbRoverMakerStorytrait.Instance>();
                    var extraButtons = smi != null ? smi.def.EventMachineRevealedInfo.extraButtons : null;
                    int extraIndex = optionIndex - 1;
                    if (extraButtons != null && extraIndex >= 0 && extraIndex < extraButtons.Length)
                        extraButtons[extraIndex].OnButtonClick?.Invoke();
                }
            }
            finally
            {
                PopBridge();
            }

            _dirty = true;
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
        private void CmdTraitNotificationClicked(string traitKey)
        {
            using var _ = Profiler.Scope();

            if (!isServer)
                return;

            PushBridge();
            try
            {
                switch (traitKey)
                {
                    case "MegaBrain":
                        FindTraitInstance<MegaBrainTank.StatesInstance>()?.ShowEventCompleteUI(null);
                        break;
                    case "Gravitas":
                        FindTraitInstance<GravitasCreatureManipulator.Instance>()?.UnlockMorphMode(null);
                        break;
                    case "Hijacked":
                        FindTraitInstance<HijackedHeadquarters.Instance>()?.CompleteStory(null);
                        break;
                    case "LonelyKnock":
                        FindTraitInstance<LonelyMinionHouse.Instance>()?.PlayIntroSequence(null);
                        break;
                }
            }
            finally
            {
                PopBridge();
            }

            _dirty = true;
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
        private void CmdTraitIntroClosed(string traitKey)
        {
            using var _ = Profiler.Scope();

            if (!isServer)
                return;

            PushBridge();
            try
            {
                switch (traitKey)
                {
                    case "MegaBrain":
                    {
                        var tank = UnityEngine.Object.FindFirstObjectByType<MegaBrainTank>();
                        if (tank != null)
                        {
                            tank.introDisplayed = true;
                            tank.DoInitialUnlock();
                        }
                        break;
                    }
                    case "Gravitas":
                        FindTraitInstance<GravitasCreatureManipulator.Instance>()?.ShowIntroNotification();
                        break;
                    case "Hijacked":
                        FindTraitInstance<HijackedHeadquarters.Instance>()?.ShowIntroNotification();
                        break;
                }
            }
            finally
            {
                PopBridge();
            }

            _dirty = true;
        }

        private static T FindTraitInstance<T>(bool preferMainDigsite = false) where T : StateMachine.Instance
        {
            T fallback = null;

            var controllers = UnityEngine.Object.FindObjectsByType<StateMachineController>(FindObjectsSortMode.None);
            for (int i = 0; i < controllers.Length; i++)
            {
                var controller = controllers[i];
                if (controller == null)
                    continue;

                foreach (var smi in controller.GetAllSMI<StateMachine.Instance>())
                {
                    if (smi is T cast)
                    {
                        if (!preferMainDigsite)
                            return cast;

                        if (fallback == null)
                            fallback = cast;

                        if (cast is FossilHuntInitializer.Instance fossil && fossil.def.IsMainDigsite)
                            return cast;
                    }
                }
            }

            return fallback;
        }

        private static int ResolveNetId(GameObject go)
        {
            if (go == null)
                return 0;
            var identity = go.GetExistingNetIdentity();
            return identity != null ? identity.NetId : 0;
        }

        private static bool ByteArraysEqual(byte[] left, byte[] right)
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
