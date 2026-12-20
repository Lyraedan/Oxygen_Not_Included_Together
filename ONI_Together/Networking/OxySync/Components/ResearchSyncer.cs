using System;
using System.Collections.Generic;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Networking.States;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
    [SkipSaveFileSerialization]
    [FixedInterestGroup]
    public class ResearchSyncer : NetworkBehaviour
    {
        private const float PROGRESS_SYNC_DELAY = 0.2f;
        private const float FULL_RESYNC_INTERVAL = 15f;

        public static ResearchSyncer Instance { get; private set; }

        [SyncVar(Hook = nameof(OnStateChanged), SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
        private byte[] _stateBlob = Array.Empty<byte>();

        [SyncVar(Hook = nameof(OnProgressChanged), SendMode = (int)PacketSendMode.ReliablePriority)]
        private byte[] _progressBlob = Array.Empty<byte>();

        private bool _stateDirty;
        private bool _progressDirty;
        private float _progressTimer;
        private bool _forceResync;
        private float _nextFullResyncTime;
        private int _lastPlayerCount = -1;
        private int _lastReadyCount = -1;
        private int _lastRemotePlayerCount;

        public override void OnSpawn()
        {
            NetId = nameof(Research).GetHashCode();
            InterestGroup = -1;
            base.OnSpawn();

            Instance = this;
            SyncInterval = 0.1f;
            _stateDirty = true;
            _progressDirty = true;
            _nextFullResyncTime = Time.unscaledTime + FULL_RESYNC_INTERVAL;
        }

        public override void OnCleanUp()
        {
            if (Instance == this)
                Instance = null;
            base.OnCleanUp();
        }

        public static void MarkStateDirty()
        {
            if (Instance != null)
                Instance._stateDirty = true;
        }

        public static void MarkProgressDirty()
        {
            if (Instance != null)
                Instance._progressDirty = true;
        }

        public static void RequestSelectResearch(string techId)
        {
            if (Instance == null)
            {
                DebugConsole.LogWarning("[ResearchSyncer] Cannot send research selection, syncer missing.");
                return;
            }
            Instance.CallCommand(nameof(CmdSelectResearch), techId ?? string.Empty);
        }

        public static void RequestCancelResearch(string techId)
        {
            if (Instance == null)
            {
                DebugConsole.LogWarning("[ResearchSyncer] Cannot send research cancellation, syncer missing.");
                return;
            }
            Instance.CallCommand(nameof(CmdCancelResearch), techId ?? string.Empty);
        }

        private void Update()
        {
            using var _ = Profiler.Scope();

            if (!isServer || !inSession || Research.Instance == null)
                return;

            CheckResyncTriggers();

            if (_forceResync)
            {
                CaptureState();
                CaptureProgress();
                MarkAllDirty();
                _forceResync = false;
                _stateDirty = false;
                _progressDirty = false;
                _progressTimer = 0f;
                return;
            }

            if (_stateDirty)
            {
                _stateDirty = false;
                CaptureState();
            }

            if (!_progressDirty)
                return;

            _progressTimer += Time.unscaledDeltaTime;
            if (_progressTimer < PROGRESS_SYNC_DELAY)
                return;

            _progressTimer = 0f;
            _progressDirty = false;
            CaptureProgress();
        }

        private void CheckResyncTriggers()
        {
            int playerCount = 0;
            int readyCount = 0;
            int remotePlayerCount = 0;
            var players = MultiplayerSession.ConnectedPlayers;
            if (players != null)
            {
                foreach (var player in players.Values)
                {
                    if (player == null)
                        continue;
                    playerCount++;
                    if (player.PlayerId == MultiplayerSession.HostUserID)
                        continue;
                    remotePlayerCount++;
                    if (player.readyState == ClientReadyState.Ready)
                        readyCount++;
                }
            }

            if (_lastPlayerCount >= 0
                && (playerCount > _lastPlayerCount || readyCount > _lastReadyCount))
            {
                _forceResync = true;
            }

            _lastPlayerCount = playerCount;
            _lastReadyCount = readyCount;
            _lastRemotePlayerCount = remotePlayerCount;

            if (remotePlayerCount > 0 && Time.unscaledTime >= _nextFullResyncTime)
            {
                _nextFullResyncTime = Time.unscaledTime + FULL_RESYNC_INTERVAL;
                _forceResync = true;
            }
        }

        private void CaptureState()
        {
            var research = Research.Instance;
            if (research == null)
                return;

            var snapshot = new ResearchStateSnapshot
            {
                ActiveTechId = research.activeResearch?.tech?.Id ?? string.Empty,
                UseGlobalPointInventory = research.UseGlobalPointInventory,
            };

            if (research.queuedTech != null)
            {
                for (int i = 0; i < research.queuedTech.Count; i++)
                {
                    var tech = research.queuedTech[i]?.tech;
                    if (tech != null)
                        snapshot.QueueTechIds.Add(tech.Id);
                }
            }

            if (research.techs != null)
            {
                for (int i = 0; i < research.techs.Count; i++)
                {
                    var techInstance = research.techs[i];
                    if (techInstance?.tech == null)
                        continue;

                    if (techInstance.IsComplete())
                        snapshot.CompletedTechIds.Add(techInstance.tech.Id);

                    if (techInstance.UnlockedPOITechIds != null && techInstance.UnlockedPOITechIds.Count > 0)
                    {
                        snapshot.UnlockedPoiTechIds[techInstance.tech.Id] =
                            new List<string>(techInstance.UnlockedPOITechIds);
                    }
                }
            }

            byte[] next = ResearchSyncCodec.EncodeState(snapshot);
            if (!ByteArraysEqual(_stateBlob, next))
                _stateBlob = next;
        }

        private void CaptureProgress()
        {
            var research = Research.Instance;
            if (research == null)
                return;

            var snapshot = new ResearchProgressSnapshot();
            var globalPoints = research.globalPointInventory?.PointsByTypeID;
            if (globalPoints != null)
            {
                foreach (var kvp in globalPoints)
                    snapshot.GlobalPoints[kvp.Key] = kvp.Value;
            }

            if (research.techs != null)
            {
                for (int i = 0; i < research.techs.Count; i++)
                {
                    var techInstance = research.techs[i];
                    if (techInstance?.tech == null || techInstance.IsComplete())
                        continue;

                    var points = new Dictionary<string, float>();
                    var source = techInstance.progressInventory?.PointsByTypeID;
                    if (source != null)
                    {
                        foreach (var kvp in source)
                        {
                            if (kvp.Value != 0f)
                                points[kvp.Key] = kvp.Value;
                        }
                    }

                    if (points.Count > 0)
                    {
                        snapshot.TechProgress.Add(new ResearchTechProgress
                        {
                            TechId = techInstance.tech.Id,
                            Points = points,
                        });
                    }
                }
            }

            byte[] next = ResearchSyncCodec.EncodeProgress(snapshot);
            if (!ByteArraysEqual(_progressBlob, next))
                _progressBlob = next;
        }

        private static void DeselectResearchScreen()
        {
            var screen = ManagementMenu.Instance?.researchScreen;
            if (screen != null)
                screen.CancelResearch();
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
        private void CmdSelectResearch(string techId)
        {
            if (!isServer || Research.Instance == null || string.IsNullOrEmpty(techId))
                return;

            var tech = Db.Get().Techs.TryGet(techId);
            if (tech == null || tech.IsComplete())
                return;

            DeselectResearchScreen();
            Research.Instance.SetActiveResearch(tech, true);

            if (DebugHandler.InstantBuildMode)
                Research.Instance.CompleteQueue();
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
        private void CmdCancelResearch(string techId)
        {
            if (!isServer || Research.Instance == null || string.IsNullOrEmpty(techId))
                return;

            var tech = Db.Get().Techs.TryGet(techId);
            if (tech == null)
                return;

            bool queued = false;
            var queue = Research.Instance.GetResearchQueue();
            for (int i = 0; i < queue.Count; i++)
            {
                if (queue[i]?.tech == tech)
                {
                    queued = true;
                    break;
                }
            }
            if (!queued)
                return;

            DeselectResearchScreen();
            Research.Instance.CancelResearch(tech);
        }

        private void OnStateChanged(byte[] oldValue, byte[] newValue)
        {
            using var _ = Profiler.Scope();

            if (isServer || Research.Instance == null)
                return;

            if (!ResearchSyncCodec.TryDecodeState(newValue, out var snapshot))
            {
                DebugConsole.LogWarning("[ResearchSyncer] Ignoring malformed research state.");
                return;
            }

            ApplyState(Research.Instance, snapshot);
        }

        private static void ApplyState(Research research, ResearchStateSnapshot snapshot)
        {
            bool changed = false;
            var screen = ManagementMenu.Instance?.researchScreen;
            var completed = new HashSet<string>(snapshot.CompletedTechIds ?? new List<string>(), StringComparer.Ordinal);

            if (Db.Get().Techs != null)
            {
                var techs = Db.Get().Techs.resources;
                for (int i = 0; i < techs.Count; i++)
                {
                    var tech = techs[i];
                    if (tech == null)
                        continue;

                    bool shouldBeComplete = completed.Contains(tech.Id);
                    var techInstance = research.Get(tech);
                    if (techInstance == null)
                    {
                        if (!shouldBeComplete)
                            continue;
                        techInstance = research.GetOrAdd(tech);
                    }

                    if (shouldBeComplete && !techInstance.IsComplete())
                    {
                        techInstance.Purchased();
                        changed = true;
                        try
                        {
                            Game.Instance?.Trigger((int)GameHashes.ResearchComplete, tech);
                        }
                        catch (Exception ex)
                        {
                            DebugConsole.LogError($"[ResearchSyncer] Error triggering ResearchComplete: {ex}");
                        }
                    }
                    else if (!shouldBeComplete && techInstance.IsComplete())
                    {
                        techInstance.complete = false;
                        changed = true;
                        screen?.GetEntry(tech)?.QueueStateChanged(false);
                    }
                }
            }

            ApplyPoiUnlocks(research, snapshot.UnlockedPoiTechIds, ref changed);

            var desiredQueue = new List<TechInstance>(snapshot.QueueTechIds?.Count ?? 0);
            if (snapshot.QueueTechIds != null)
            {
                for (int i = 0; i < snapshot.QueueTechIds.Count; i++)
                {
                    var tech = Db.Get().Techs.TryGet(snapshot.QueueTechIds[i]);
                    if (tech != null)
                        desiredQueue.Add(research.GetOrAdd(tech));
                }
            }

            TechInstance desiredActive = null;
            if (!string.IsNullOrEmpty(snapshot.ActiveTechId))
            {
                var activeTech = Db.Get().Techs.TryGet(snapshot.ActiveTechId);
                if (activeTech != null)
                    desiredActive = research.GetOrAdd(activeTech);
            }

            if (!QueueMatches(research.queuedTech, desiredQueue) || research.activeResearch != desiredActive)
            {
                DeselectResearchScreen();
                research.queuedTech.Clear();
                research.queuedTech.AddRange(desiredQueue);
                research.activeResearch = desiredActive;
                research.NotifyResearchCenters(GameHashes.ActiveResearchChanged, research.queuedTech);
                research.CheckResearchBuildings(null);
                research.UpdateResearcherRoleNotification();
                changed = true;
            }

            if (research.UseGlobalPointInventory != snapshot.UseGlobalPointInventory)
            {
                research.UseGlobalPointInventory = snapshot.UseGlobalPointInventory;
                changed = true;
            }

            if (changed)
                RefreshResearchScreen();
        }

        private static void ApplyPoiUnlocks(
            Research research,
            Dictionary<string, List<string>> unlockedPoiTechIds,
            ref bool changed)
        {
            var desiredByTech = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            if (unlockedPoiTechIds != null)
            {
                foreach (var kvp in unlockedPoiTechIds)
                {
                    desiredByTech[kvp.Key] = kvp.Value != null
                        ? new HashSet<string>(kvp.Value, StringComparer.Ordinal)
                        : new HashSet<string>(StringComparer.Ordinal);
                }
            }

            foreach (var kvp in desiredByTech)
            {
                var tech = Db.Get().Techs.TryGet(kvp.Key);
                if (tech == null)
                    continue;

                var techInstance = research.Get(tech) ?? research.GetOrAdd(tech);
                foreach (string poiId in kvp.Value)
                {
                    if (!techInstance.UnlockedPOITechIds.Contains(poiId))
                    {
                        techInstance.UnlockPOITech(poiId);
                        changed = true;
                    }
                }

                for (int i = techInstance.UnlockedPOITechIds.Count - 1; i >= 0; i--)
                {
                    if (!kvp.Value.Contains(techInstance.UnlockedPOITechIds[i]))
                    {
                        techInstance.UnlockedPOITechIds.RemoveAt(i);
                        changed = true;
                    }
                }
            }

            if (research.techs == null)
                return;

            for (int i = 0; i < research.techs.Count; i++)
            {
                var techInstance = research.techs[i];
                if (techInstance?.tech == null || desiredByTech.ContainsKey(techInstance.tech.Id))
                    continue;
                if (techInstance.UnlockedPOITechIds == null || techInstance.UnlockedPOITechIds.Count == 0)
                    continue;

                techInstance.UnlockedPOITechIds.Clear();
                changed = true;
            }
        }

        private static bool QueueMatches(List<TechInstance> current, List<TechInstance> desired)
        {
            if (current == null || desired == null)
                return current == desired;
            if (current.Count != desired.Count)
                return false;
            for (int i = 0; i < current.Count; i++)
            {
                if (current[i] != desired[i])
                    return false;
            }
            return true;
        }

        private void OnProgressChanged(byte[] oldValue, byte[] newValue)
        {
            using var _ = Profiler.Scope();

            if (isServer || Research.Instance == null)
                return;

            if (!ResearchSyncCodec.TryDecodeProgress(newValue, out var snapshot))
            {
                DebugConsole.LogWarning("[ResearchSyncer] Ignoring malformed research progress.");
                return;
            }

            ApplyProgress(Research.Instance, snapshot);
        }

        private static void ApplyProgress(Research research, ResearchProgressSnapshot snapshot)
        {
            bool changed = false;

            var globalPoints = research.globalPointInventory?.PointsByTypeID;
            if (globalPoints != null)
            {
                var desiredGlobal = snapshot.GlobalPoints ?? new Dictionary<string, float>();
                var globalKeys = new List<string>(globalPoints.Keys);
                for (int i = 0; i < globalKeys.Count; i++)
                {
                    string key = globalKeys[i];
                    float target = desiredGlobal.TryGetValue(key, out float value) ? value : 0f;
                    if (globalPoints[key] != target)
                    {
                        globalPoints[key] = target;
                        changed = true;
                    }
                }
                foreach (var kvp in desiredGlobal)
                {
                    if (!globalPoints.ContainsKey(kvp.Key))
                    {
                        globalPoints[kvp.Key] = kvp.Value;
                        changed = true;
                    }
                }
            }

            var progressByTech = new Dictionary<string, ResearchTechProgress>(StringComparer.Ordinal);
            if (snapshot.TechProgress != null)
            {
                for (int i = 0; i < snapshot.TechProgress.Count; i++)
                {
                    var entry = snapshot.TechProgress[i];
                    if (!string.IsNullOrEmpty(entry?.TechId))
                        progressByTech[entry.TechId] = entry;
                }
            }

            if (research.techs != null)
            {
                for (int i = 0; i < research.techs.Count; i++)
                {
                    var techInstance = research.techs[i];
                    if (techInstance?.tech == null || techInstance.IsComplete())
                        continue;
                    progressByTech.TryGetValue(techInstance.tech.Id, out var entry);
                    ApplyTechPoints(techInstance, entry?.Points, ref changed);
                }
            }

            foreach (var kvp in progressByTech)
            {
                var tech = Db.Get().Techs.TryGet(kvp.Key);
                if (tech == null)
                    continue;
                var techInstance = research.Get(tech) ?? research.GetOrAdd(tech);
                if (techInstance.IsComplete())
                    continue;
                ApplyTechPoints(techInstance, kvp.Value?.Points, ref changed);
            }

            if (changed)
            {
                research.NotifyResearchCenters(GameHashes.ResearchPointsChanged, null);
                RefreshResearchScreen();
            }
        }

        private static void ApplyTechPoints(
            TechInstance techInstance,
            Dictionary<string, float> desired,
            ref bool changed)
        {
            var points = techInstance.progressInventory?.PointsByTypeID;
            if (points == null)
                return;

            var keys = new List<string>(points.Keys);
            for (int i = 0; i < keys.Count; i++)
            {
                string key = keys[i];
                float target = 0f;
                if (desired != null && desired.TryGetValue(key, out float value))
                    target = value;
                if (points[key] != target)
                {
                    points[key] = target;
                    changed = true;
                }
            }

            if (desired == null)
                return;

            foreach (var kvp in desired)
            {
                if (!points.ContainsKey(kvp.Key))
                {
                    points[kvp.Key] = kvp.Value;
                    changed = true;
                }
            }
        }

        private static void RefreshResearchScreen()
        {
            var screen = ManagementMenu.Instance?.researchScreen;
            if (screen == null || !screen.IsScreenActive())
                return;
            screen.UpdateProgressBars();
            screen.UpdatePointDisplay();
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
