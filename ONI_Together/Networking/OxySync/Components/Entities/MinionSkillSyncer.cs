using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
    [SkipSaveFileSerialization]
    [FixedInterestGroup]
    public class MinionSkillSyncer : NetworkBehaviour
    {
        private const byte BlobVersion = 1;
        private const int MaxBlobEntries = 4096;
        private const float DiscretePollInterval = 0.5f;
        private const float ExperienceSyncInterval = 1f;
        private const float HeartbeatInterval = 2f;

        private static readonly int SkillsBlobHash = nameof(_skillsBlob).GetHashCode();
        private static readonly int ExperienceHash = nameof(_totalExperienceGained).GetHashCode();

        [MyCmpReq]
        private MinionResume _resume;

        [MyCmpGet]
        private KBatchedAnimController _kbac;

        // AvailableSkillpoints is derived from TotalExperienceGained and MasteryBySkillID
        // (MinionResume.cs:100-118), so both sources of truth are synced.
        // UI-facing state uses the priority lane so skill/hat changes do not queue behind
        // the world stream.
        [SyncVar(Hook = nameof(OnSkillsSynced), SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
        private byte[] _skillsBlob = Array.Empty<byte>();

        // Experience changes continuously (passive/active work), so keep it separate from
        // the discrete skill blob and let the next tick correct any dropped update.
        [SyncVar(Hook = nameof(OnExperienceSynced))]
        private float _totalExperienceGained;

        private float _discretePollTimer;
        private float _experienceSyncTimer;
        private float _heartbeatTimer;
        private int _lastPublishedSkillPoints = -1;
        private byte[] _lastDiscreteBlob = Array.Empty<byte>();
        private bool _applying;

        public bool IsApplying => _applying;

        internal sealed class ResumeState
        {
            public List<string> MasteredSkillIds = new List<string>();
            public List<string> GrantedSkillIds = new List<string>();
            public Dictionary<int, float> AptitudesBySkillGroup = new Dictionary<int, float>();
            public string CurrentHat = string.Empty;
            public string TargetHat = string.Empty;
        }

        public override void OnSpawn()
        {
            base.OnSpawn();

            // Global interest group: the skills screen can inspect any duplicant on any world,
            // and chunk membership must never suppress skill updates.
            InterestGroup = -1;
            SyncInterval = 0.1f;

            if (isServer)
            {
                if (_resume != null)
                {
                    _totalExperienceGained = _resume.TotalExperienceGained;
                    _lastPublishedSkillPoints = _resume.TotalSkillPointsGained;
                }
                RefreshDiscreteBlob(force: true);
            }
        }

        private void Update()
        {
            if (!isServer || !inSession)
                return;

            float dt = Time.unscaledDeltaTime;

            _discretePollTimer += dt;
            if (_discretePollTimer >= DiscretePollInterval)
            {
                _discretePollTimer = 0f;
                RefreshDiscreteBlob();
            }

            _experienceSyncTimer += dt;
            if (_experienceSyncTimer >= ExperienceSyncInterval)
            {
                _experienceSyncTimer = 0f;
                RefreshExperience();
            }

            _heartbeatTimer += dt;
            if (_heartbeatTimer >= HeartbeatInterval)
            {
                _heartbeatTimer = 0f;
                // Resend full state periodically so late-spawned entities and clients that
                // missed the initial value recover even when nothing else changes.
                MarkSyncVarAsDirty(SkillsBlobHash);
                MarkSyncVarAsDirty(ExperienceHash);
            }
        }

        public void NotifyDiscreteStateChanged()
        {
            if (!MultiplayerSession.IsHostInSession)
                return;

            RefreshDiscreteBlob();
        }

        public void NotifyExperienceChanged(bool force = false)
        {
            if (!MultiplayerSession.IsHostInSession || _resume == null)
                return;

            int points = _resume.TotalSkillPointsGained;
            bool pointChanged = points != _lastPublishedSkillPoints;
            _lastPublishedSkillPoints = points;

            if (!force && !pointChanged)
                return;

            float current = _resume.TotalExperienceGained;
            if (Math.Abs(current - _totalExperienceGained) > 0.001f)
                _totalExperienceGained = current;
            RefreshSkillsScreen();
        }

        private void RefreshDiscreteBlob(bool force = false)
        {
            if (_resume == null)
                return;

            byte[] next = EncodeState(CaptureState(_resume));
            if (!force && Utils.ByteArraysEqual(next, _lastDiscreteBlob))
                return;

            _lastDiscreteBlob = next;
            _skillsBlob = next;
            DebugConsole.Log($"[MinionSkillSyncer] Host {name} published state: currentHat='{_resume.CurrentHat}', targetHat='{_resume.TargetHat}'");
            RefreshSkillsScreen();
        }

        private void RefreshExperience()
        {
            if (_resume == null)
                return;

            int points = _resume.TotalSkillPointsGained;
            bool pointChanged = points != _lastPublishedSkillPoints;
            _lastPublishedSkillPoints = points;

            float current = _resume.TotalExperienceGained;
            if (Math.Abs(current - _totalExperienceGained) > 0.001f)
                _totalExperienceGained = current;

            if (pointChanged)
                RefreshSkillsScreen();
        }

        public void RequestMasterSkill(string skillId)
        {
            if (!inSession || !isClient || string.IsNullOrEmpty(skillId))
                return;
            if (EntityLifecycleSyncer.IsApplyingReconciliation)
                return;

            DebugConsole.Log($"[MinionSkillSyncer] Client {name} requests skill mastery '{skillId}'");
            CallCommand(nameof(CmdMasterSkill), skillId);
        }

        public void RequestSetHat(string targetHat)
        {
            if (!inSession || !isClient)
                return;
            if (EntityLifecycleSyncer.IsApplyingReconciliation)
                return;

            DebugConsole.Log($"[MinionSkillSyncer] Client {name} requests hat change to '{targetHat ?? string.Empty}'");
            CallCommand(nameof(CmdSetHat), targetHat ?? string.Empty);
        }

        public void RequestUnmasterSkill(string skillId)
        {
            if (!inSession || !isClient || string.IsNullOrEmpty(skillId))
                return;
            if (EntityLifecycleSyncer.IsApplyingReconciliation)
                return;

            DebugConsole.Log($"[MinionSkillSyncer] Client {name} requests unmaster skill '{skillId}'");
            CallCommand(nameof(CmdUnmasterSkill), skillId);
        }

        public void RequestGrantSkill(string skillId)
        {
            if (!inSession || !isClient || string.IsNullOrEmpty(skillId))
                return;
            if (EntityLifecycleSyncer.IsApplyingReconciliation)
                return;

            DebugConsole.Log($"[MinionSkillSyncer] Client {name} requests granted skill '{skillId}'");
            CallCommand(nameof(CmdGrantSkill), skillId);
        }

        public void RequestUngrantSkill(string skillId)
        {
            if (!inSession || !isClient || string.IsNullOrEmpty(skillId))
                return;
            if (EntityLifecycleSyncer.IsApplyingReconciliation)
                return;

            DebugConsole.Log($"[MinionSkillSyncer] Client {name} requests ungrant skill '{skillId}'");
            CallCommand(nameof(CmdUngrantSkill), skillId);
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
        private void CmdMasterSkill(string skillId)
        {
            using var _ = Profiler.Scope();

            if (!MultiplayerSession.IsHostInSession || _resume == null)
                return;
            if (string.IsNullOrEmpty(skillId) || Db.Get().Skills.TryGet(skillId) == null)
                return;
            if (_resume.HasMasteredSkill(skillId))
                return;
            if (!_resume.CanMasterSkill(_resume.GetSkillMasteryConditions(skillId)))
                return;

            DebugConsole.Log($"[MinionSkillSyncer] Host {name} applying skill mastery '{skillId}'");
            bool previous = _applying;
            _applying = true;
            try
            {
                _resume.MasterSkill(skillId);
            }
            finally
            {
                _applying = previous;
            }

            RefreshDiscreteBlob();
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
        private void CmdSetHat(string targetHat)
        {
            using var _ = Profiler.Scope();

            if (!MultiplayerSession.IsHostInSession || _resume == null)
                return;

            DebugConsole.Log($"[MinionSkillSyncer] Host {name} applying hat change to '{targetHat ?? string.Empty}'");
            bool previous = _applying;
            _applying = true;
            try
            {
                if (string.IsNullOrEmpty(targetHat))
                {
                    _resume.SetHats(_resume.CurrentHat, null);
                    _resume.ApplyTargetHat();
                }
                else
                {
                    _resume.SetHats(_resume.CurrentHat, targetHat);
                    if (_resume.OwnsHat(targetHat))
                        _resume.CreateHatChangeChore();
                }
            }
            finally
            {
                _applying = previous;
            }

            RefreshDiscreteBlob();
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
        private void CmdUnmasterSkill(string skillId)
        {
            using var _ = Profiler.Scope();

            if (!MultiplayerSession.IsHostInSession || _resume == null || string.IsNullOrEmpty(skillId))
                return;
            if (!_resume.HasMasteredSkill(skillId))
                return;

            DebugConsole.Log($"[MinionSkillSyncer] Host {name} applies unmaster skill '{skillId}'");
            bool previous = _applying;
            _applying = true;
            try
            {
                _resume.UnmasterSkill(skillId);
            }
            finally
            {
                _applying = previous;
            }

            RefreshDiscreteBlob();
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
        private void CmdGrantSkill(string skillId)
        {
            using var _ = Profiler.Scope();

            if (!MultiplayerSession.IsHostInSession || _resume == null || string.IsNullOrEmpty(skillId))
                return;
            if (Db.Get().Skills.TryGet(skillId) == null || _resume.HasBeenGrantedSkill(skillId))
                return;

            DebugConsole.Log($"[MinionSkillSyncer] Host {name} applies granted skill '{skillId}'");
            bool previous = _applying;
            _applying = true;
            try
            {
                _resume.GrantSkill(skillId);
            }
            finally
            {
                _applying = previous;
            }

            RefreshDiscreteBlob();
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
        private void CmdUngrantSkill(string skillId)
        {
            using var _ = Profiler.Scope();

            if (!MultiplayerSession.IsHostInSession || _resume == null || string.IsNullOrEmpty(skillId))
                return;
            if (!_resume.HasBeenGrantedSkill(skillId) && !_resume.HasMasteredSkill(skillId))
                return;

            DebugConsole.Log($"[MinionSkillSyncer] Host {name} applies ungrant skill '{skillId}'");
            bool previous = _applying;
            _applying = true;
            try
            {
                _resume.UngrantSkill(skillId);
            }
            finally
            {
                _applying = previous;
            }

            RefreshDiscreteBlob();
        }

        private void OnSkillsSynced(byte[] oldValue, byte[] newValue)
        {
            using var _ = Profiler.Scope();

            if (isServer || _resume == null || newValue == null || newValue.Length == 0)
                return;
            if (Utils.ByteArraysEqual(oldValue, newValue))
                return;
            if (!TryDecodeState(newValue, out var target) || target == null)
                return;

            bool previous = _applying;
            _applying = true;
            try
            {
                ApplyAptitudes(target);
                ApplyHats(target);
                ApplySkills(target);
            }
            catch (Exception ex)
            {
                DebugConsole.LogError($"[MinionSkillSyncer] Failed applying skills to {name}: {ex}");
            }
            finally
            {
                _applying = previous;
            }

            DebugConsole.Log($"[MinionSkillSyncer] Client {name} applied state: skills={target.MasteredSkillIds.Count}, currentHat='{target.CurrentHat}', targetHat='{target.TargetHat}'");
            RefreshSkillsScreen();
        }

        private void OnExperienceSynced(float oldValue, float newValue)
        {
            using var _ = Profiler.Scope();

            if (isServer || _resume == null)
                return;

            float delta = newValue - _resume.TotalExperienceGained;
            if (Math.Abs(delta) <= 0.0001f)
                return;

            bool previous = _applying;
            _applying = true;
            try
            {
                _resume.AddExperience(delta);
            }
            catch (Exception ex)
            {
                DebugConsole.LogError($"[MinionSkillSyncer] Failed applying experience to {name}: {ex}");
            }
            finally
            {
                _applying = previous;
            }

            int oldPoints = MinionResume.CalculateTotalSkillPointsGained(oldValue);
            int newPoints = MinionResume.CalculateTotalSkillPointsGained(newValue);
            if (oldPoints != newPoints)
                RefreshSkillsScreen();
        }

        private void ApplyAptitudes(ResumeState target)
        {
            if (_resume.AptitudeBySkillGroup == null)
                _resume.AptitudeBySkillGroup = new Dictionary<HashedString, float>();

            if (AptitudesEqual(_resume.AptitudeBySkillGroup, target.AptitudesBySkillGroup))
                return;

            _resume.AptitudeBySkillGroup.Clear();
            foreach (var kvp in target.AptitudesBySkillGroup)
                _resume.SetAptitude(new HashedString(kvp.Key), kvp.Value);
        }

        private void ApplyHats(ResumeState target)
        {
            string targetCurrent = string.IsNullOrEmpty(target.CurrentHat) ? null : target.CurrentHat;
            string targetHat = string.IsNullOrEmpty(target.TargetHat) ? null : target.TargetHat;
            string localCurrent = string.IsNullOrEmpty(_resume.CurrentHat) ? null : _resume.CurrentHat;
            string localTarget = string.IsNullOrEmpty(_resume.TargetHat) ? null : _resume.TargetHat;

            if (localCurrent == targetCurrent && localTarget == targetHat)
                return;

            bool currentChanged = localCurrent != targetCurrent;
            _resume.SetHats(targetCurrent, targetHat);
            if (currentChanged)
            {
                KBatchedAnimController kbac = _kbac;
                if (kbac == null)
                    _resume.TryGetComponent(out kbac);
                if (kbac != null)
                    MinionResume.ApplyHat(targetCurrent, kbac);
            }
        }

        private void ApplySkills(ResumeState target)
        {
            var targetMastered = new HashSet<string>(target.MasteredSkillIds);
            var targetGranted = new HashSet<string>(target.GrantedSkillIds);

            if (_resume.GrantedSkillIDs != null)
            {
                var localGranted = new List<string>(_resume.GrantedSkillIDs);
                foreach (var skillId in localGranted)
                {
                    if (!targetGranted.Contains(skillId))
                        _resume.UngrantSkill(skillId);
                }
            }

            foreach (var skillId in targetGranted)
            {
                if (_resume.HasBeenGrantedSkill(skillId))
                    continue;
                if (Db.Get().Skills.TryGet(skillId) == null)
                {
                    DebugConsole.LogWarning($"[MinionSkillSyncer] Granted skill '{skillId}' not found.");
                    continue;
                }
                _resume.GrantSkill(skillId);
            }

            var localMastered = new List<string>();
            foreach (var kvp in _resume.MasteryBySkillID)
            {
                if (kvp.Value)
                    localMastered.Add(kvp.Key);
            }
            foreach (var skillId in localMastered)
            {
                if (!targetMastered.Contains(skillId))
                    _resume.UnmasterSkill(skillId);
            }

            foreach (var skillId in target.MasteredSkillIds)
            {
                if (_resume.HasMasteredSkill(skillId))
                    continue;
                if (Db.Get().Skills.TryGet(skillId) == null)
                {
                    DebugConsole.LogWarning($"[MinionSkillSyncer] Mastered skill '{skillId}' not found.");
                    continue;
                }
                _resume.MasterSkill(skillId);
            }
        }

        private static bool AptitudesEqual(Dictionary<HashedString, float> local, Dictionary<int, float> target)
        {
            if (local == null || target == null || local.Count != target.Count)
                return false;

            foreach (var kvp in target)
            {
                if (!local.TryGetValue(new HashedString(kvp.Key), out float value))
                    return false;
                if (Math.Abs(value - kvp.Value) > 0.0001f)
                    return false;
            }
            return true;
        }

        private static ResumeState CaptureState(MinionResume resume)
        {
            var state = new ResumeState();
            if (resume == null)
                return state;

            if (resume.MasteryBySkillID != null)
            {
                foreach (var kvp in resume.MasteryBySkillID)
                {
                    if (kvp.Value && !string.IsNullOrEmpty(kvp.Key))
                        state.MasteredSkillIds.Add(kvp.Key);
                }
            }
            state.MasteredSkillIds.Sort(StringComparer.Ordinal);

            if (resume.GrantedSkillIDs != null)
            {
                foreach (var skillId in resume.GrantedSkillIDs)
                {
                    if (!string.IsNullOrEmpty(skillId))
                        state.GrantedSkillIds.Add(skillId);
                }
            }
            state.GrantedSkillIds.Sort(StringComparer.Ordinal);

            if (resume.AptitudeBySkillGroup != null)
            {
                foreach (var kvp in resume.AptitudeBySkillGroup)
                    state.AptitudesBySkillGroup[kvp.Key.HashValue] = kvp.Value;
            }

            state.CurrentHat = resume.CurrentHat ?? string.Empty;
            state.TargetHat = resume.TargetHat ?? string.Empty;
            return state;
        }

        internal static byte[] EncodeState(ResumeState state)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

            writer.Write(BlobVersion);

            var mastered = state?.MasteredSkillIds;
            int masteredCount = mastered?.Count ?? 0;
            writer.Write(masteredCount);
            for (int i = 0; i < masteredCount; i++)
                writer.Write(mastered[i] ?? string.Empty);

            var granted = state?.GrantedSkillIds;
            int grantedCount = granted?.Count ?? 0;
            writer.Write(grantedCount);
            for (int i = 0; i < grantedCount; i++)
                writer.Write(granted[i] ?? string.Empty);

            var aptitudes = state?.AptitudesBySkillGroup;
            int aptitudeCount = aptitudes?.Count ?? 0;
            writer.Write(aptitudeCount);
            if (aptitudes != null)
            {
                foreach (var kvp in aptitudes)
                {
                    writer.Write(kvp.Key);
                    writer.Write(kvp.Value);
                }
            }

            writer.Write(state?.CurrentHat ?? string.Empty);
            writer.Write(state?.TargetHat ?? string.Empty);

            return stream.ToArray();
        }

        internal static bool TryDecodeState(byte[] blob, out ResumeState state)
        {
            state = null;
            if (blob == null || blob.Length == 0)
                return false;

            try
            {
                using var stream = new MemoryStream(blob, false);
                using var reader = new BinaryReader(stream, Encoding.UTF8, true);

                byte version = reader.ReadByte();
                if (version != BlobVersion)
                {
                    DebugConsole.LogWarning($"[MinionSkillSyncer] Unsupported skill blob version {version}.");
                    return false;
                }

                var result = new ResumeState();

                int masteredCount = reader.ReadInt32();
                if (masteredCount < 0 || masteredCount > MaxBlobEntries)
                    return false;
                result.MasteredSkillIds.Capacity = masteredCount;
                for (int i = 0; i < masteredCount; i++)
                    result.MasteredSkillIds.Add(reader.ReadString());

                int grantedCount = reader.ReadInt32();
                if (grantedCount < 0 || grantedCount > MaxBlobEntries)
                    return false;
                result.GrantedSkillIds.Capacity = grantedCount;
                for (int i = 0; i < grantedCount; i++)
                    result.GrantedSkillIds.Add(reader.ReadString());

                int aptitudeCount = reader.ReadInt32();
                if (aptitudeCount < 0 || aptitudeCount > MaxBlobEntries)
                    return false;
                for (int i = 0; i < aptitudeCount; i++)
                {
                    int hash = reader.ReadInt32();
                    float value = reader.ReadSingle();
                    result.AptitudesBySkillGroup[hash] = value;
                }

                result.CurrentHat = reader.ReadString();
                result.TargetHat = reader.ReadString();

                state = result;
                return true;
            }
            catch (Exception ex)
            {
                DebugConsole.LogWarning($"[MinionSkillSyncer] Failed decoding skill blob: {ex.Message}");
                state = null;
                return false;
            }
        }

        private static void RefreshSkillsScreen()
        {
            var menu = ManagementMenu.Instance;
            var screen = menu != null ? menu.skillsScreen : null;
            if (screen != null && screen.isActiveAndEnabled)
                screen.RefreshAll();
        }
    }
}
