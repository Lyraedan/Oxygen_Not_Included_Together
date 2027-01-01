using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using KSerialization;
using Klei.AI;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using Shared.Intervals;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;
using AIAttribute = Klei.AI.Attribute;

namespace ONI_Together.Networking.OxySync.Components
{
    [SkipSaveFileSerialization]
    [FixedInterestGroup]
    [SyncPriority(200)]
    public class VitalStatsSyncer : NetworkBehaviour, IIntervalTickable
    {
        private const byte ContinuousVersion = 3;
        private const byte StateVersion = 1;

        private const int MaxAmounts = 128;
        private const int MaxAttributes = 160;
        private const int MaxSicknesses = 16;

        private const byte FlagDead = 1 << 0;
        private const byte FlagCorpse = 1 << 1;
        private const byte FlagIncapacitated = 1 << 2;
        private const byte FlagDying = 1 << 3;
        private const byte FlagSuffocatingIncapacitated = 1 << 4;

        private static readonly int VitalsHash = nameof(_syncedVitals).GetHashCode();
        private static readonly int VitalStateHash = nameof(_syncedVitalState).GetHashCode();

        private static List<string> _amountIds;
        private static Dictionary<string, ushort> _amountIndexById;
        private static List<AIAttribute> _attributeTable;
        private static Dictionary<string, ushort> _attributeIndexById;

        // Client-side patches check this to allow sync writes through SetValue / Sicknesses.
        public static bool IsApplyingVitals { get; private set; }

        [SyncVar(Hook = nameof(OnSyncedVitalsChanged))]
        private byte[] _syncedVitals = Array.Empty<byte>();

        [SyncVar(Hook = nameof(OnSyncedVitalStateChanged), SendMode = (int)PacketSendMode.ReliableImmediate)]
        private byte[] _syncedVitalState = Array.Empty<byte>();

        private PrimaryElement _element;
        private Health _health;
        private Modifiers _modifiers;
        private KPrefabID _prefabId;
        private OxygenBreather _breather;

        private Amounts _amounts;
        private Sicknesses _sicknesses;
        private List<(AmountInstance instance, ushort index)> _syncedAmounts;
        private readonly List<(AttributeInstance instance, ushort index)> _syncedAttributeScratch = new();
        private readonly Dictionary<int, AttributeModifier> _attributeSyncModifiers = new();

        private PlayerJoinReconciler _joinReconciler;
        private bool _publishedInitial;
        private bool _clientAmountsCleaned;

        private byte[] _lastContinuousBlob = Array.Empty<byte>();
        private byte[] _lastStateBlob = Array.Empty<byte>();

        private readonly List<(string id, float value)> _authoritativeAmounts = new List<(string, float)>();
        private readonly List<(int index, float value)> _authoritativeAttributes = new List<(int, float)>();
        private float _authoritativeTemperature;
        private bool _hasOxygenData;
        private bool _authoritativeHasOxygen;
        private float _authoritativeO2Rate;
        private float _authoritativeCo2Rate;

        private bool _hasState;
        private bool _stateValuesApplied;
        private Health.HealthState _lastAppliedHealthState = (Health.HealthState)byte.MaxValue;
        private float _stateHitPoints;
        private byte _stateHealth;
        private string _stateCause = string.Empty;
        private byte _stateFlags;
        private byte _stateDiseaseIdx = byte.MaxValue;
        private int _stateDiseaseCount;
        private readonly List<(string id, string source)> _stateSicknesses = new List<(string, string)>();

        public override void OnSpawn()
        {
            using var _ = Profiler.Scope();

            base.OnSpawn();
            InterestGroup = -1;
            SyncInterval = 0.25f;

            _amounts = gameObject.GetAmounts();
            _element = GetComponent<PrimaryElement>();
            _health = GetComponent<Health>();
            _modifiers = GetComponent<Modifiers>();
            _sicknesses = _modifiers?.sicknesses;
            _prefabId = GetComponent<KPrefabID>(); // This mf caused issues when using [MyCmpGet] so I'm making everything consistent.
            _breather = GetComponent<OxygenBreather>();
            CacheSyncedAmounts();

            if (isClient)
                DeactivateClientAmounts();
        }

        private void Update()
        {
            using var _ = Profiler.Scope();

            if (isServer)
            {
                if (!inSession || !MultiplayerSession.SessionHasPlayers)
                    return;

                if (!_publishedInitial)
                {
                    _publishedInitial = true;
                    PublishContinuous(true);
                    PublishState(true);
                }

                if (_joinReconciler.Poll())
                {
                    PublishContinuous(true);
                    PublishState(true);
                    MarkSyncVarAsDirty(VitalsHash);
                    MarkSyncVarAsDirty(VitalStateHash);
                }
            }
            else if (isClient)
            {
                try
                {
                    DeactivateClientAmounts(); // For some stupid f---ing reason this can fail in OnSpawn, fallback
                    FeedClientBreathing(Time.deltaTime);
                }
                catch (Exception ex)
                {
                    DebugConsole.LogError($"[VitalStatsSyncer] Client update exception: {ex}");
                }
            }
        }

        [Every(0.5f)]
        private void PublishPeriodicStateOnInterval()
        {
            if (!isServer || !inSession || !MultiplayerSession.SessionHasPlayers)
                return;

            PublishState(false);
            PublishContinuous(false);
        }

        [Every(2f)]
        private void HeartbeatOnInterval()
        {
            if (!isServer || !inSession || !MultiplayerSession.SessionHasPlayers)
                return;

            MarkSyncVarAsDirty(VitalsHash);
            MarkSyncVarAsDirty(VitalStateHash);
        }

        private void DeactivateClientAmounts()
        {
            if (_clientAmountsCleaned)
                return;

            _clientAmountsCleaned = true;
            _amounts = _amounts ?? gameObject.GetAmounts();
            _amounts?.Cleanup();
        }

        private static void EnsureAmountTable()
        {
            if (_amountIds != null)
                return;

            _amountIds = new List<string>();
            _amountIndexById = new Dictionary<string, ushort>();
            var resources = Db.Get().Amounts.resources;
            for (int i = 0; i < resources.Count; i++)
            {
                var amount = resources[i];
                if (amount == null || string.IsNullOrEmpty(amount.Id))
                    continue;
                if (_amountIndexById.ContainsKey(amount.Id))
                    continue;
                if (_amountIds.Count >= ushort.MaxValue)
                    break;

                _amountIndexById[amount.Id] = (ushort)_amountIds.Count;
                _amountIds.Add(amount.Id);
            }
        }

        private static void EnsureAttributeTable()
        {
            if (_attributeTable != null)
                return;

            _attributeTable = new List<AIAttribute>();
            _attributeIndexById = new Dictionary<string, ushort>();
            AddAttributeResources(Db.Get().Attributes.resources);
            AddAttributeResources(Db.Get().CritterAttributes.resources);
            AddAttributeResources(Db.Get().BuildingAttributes.resources);
            AddAttributeResources(Db.Get().PlantAttributes.resources);
        }

        private static void AddAttributeResources(List<AIAttribute> resources)
        {
            if (resources == null)
                return;
            for (int i = 0; i < resources.Count; i++)
            {
                var attribute = resources[i];
                if (attribute == null || string.IsNullOrEmpty(attribute.Id))
                    continue;
                if (_attributeIndexById.ContainsKey(attribute.Id))
                    continue;
                if (_attributeTable.Count >= MaxAttributes)
                    break;
                _attributeIndexById[attribute.Id] = (ushort)_attributeTable.Count;
                _attributeTable.Add(attribute);
            }
        }

        private void CacheSyncedAmounts()
        {
            EnsureAmountTable();
            _syncedAmounts = new List<(AmountInstance, ushort)>();
            var list = _amounts?.ModifierList;
            if (list == null)
                return;

            for (int i = 0; i < list.Count; i++)
            {
                var instance = list[i];
                if (instance?.amount == null)
                    continue;
                if (_amountIndexById.TryGetValue(instance.amount.Id, out ushort index))
                    _syncedAmounts.Add((instance, index));
            }
        }

        private void PublishContinuous(bool force)
        {
            using var _ = Profiler.Scope();

            try
            {
                var sw = Stopwatch.StartNew();
                byte[] blob = EncodeContinuous();
                sw.Stop();

                if (!force && Utils.ByteArraysEqual(blob, _lastContinuousBlob))
                    return;

                _lastContinuousBlob = blob;
                _syncedVitals = blob;
                SyncStats.RecordSync(SyncStats.VitalStats, 1, blob.Length, (float)sw.Elapsed.TotalMilliseconds);
            }
            catch (Exception ex)
            {
                DebugConsole.LogError($"[VitalStatsSyncer] PublishContinuous exception: {ex}");
            }
        }

        private void PublishState(bool force)
        {
            using var _ = Profiler.Scope();

            try
            {
                byte[] blob = EncodeState();
                if (!force && Utils.ByteArraysEqual(blob, _lastStateBlob))
                    return;

                _lastStateBlob = blob;
                _syncedVitalState = blob;
            }
            catch (Exception ex)
            {
                DebugConsole.LogError($"[VitalStatsSyncer] PublishState exception: {ex}");
            }
        }

        private byte[] EncodeContinuous()
        {
            using var ms = new MemoryStream();
            using var writer = new BinaryWriter(ms);

            writer.Write(ContinuousVersion);
            if (_syncedAmounts == null)
                CacheSyncedAmounts();

            int count = _syncedAmounts != null ? _syncedAmounts.Count : 0;
            writer.Write((ushort)count);
            for (int i = 0; i < count; i++)
            {
                var entry = _syncedAmounts[i];
                if (entry.instance == null)
                {
                    writer.Write((ushort)0);
                    writer.Write(0f);
                    continue;
                }

                writer.Write(entry.index);
                writer.Write(entry.instance.value);
            }

            EnsureAttributeTable();
            _syncedAttributeScratch.Clear();
            var attributes = gameObject.GetAttributes();
            if (attributes != null)
            {
                for (int i = 0; i < attributes.AttributeTable.Count; i++)
                {
                    var instance = attributes.AttributeTable[i];
                    if (instance?.Attribute == null)
                        continue;
                    if (_attributeIndexById.TryGetValue(instance.Attribute.Id, out ushort attrIndex))
                        _syncedAttributeScratch.Add((instance, attrIndex));
                }
            }

            int attrCount = Mathf.Min(_syncedAttributeScratch.Count, MaxAttributes);
            writer.Write((ushort)attrCount);
            for (int i = 0; i < attrCount; i++)
            {
                var entry = _syncedAttributeScratch[i];
                writer.Write(entry.index);
                writer.Write(entry.instance != null ? entry.instance.GetTotalDisplayValue() : 0f);
            }

            writer.Write(_element != null ? _element.Temperature : 0f);

            if (_breather != null)
            {
                writer.Write((byte)(_breather.HasOxygen ? 1 : 0));
                var o2Handle = _breather.O2Accumulator;
                float o2Rate = o2Handle != HandleVector<int>.InvalidHandle && Game.Instance != null && Game.Instance.accumulators != null
                    ? Game.Instance.accumulators.GetAverageRate(o2Handle)
                    : 0f;
                float co2Rate = Game.Instance != null && Game.Instance.accumulators != null
                    ? _breather.CO2EmitRate
                    : 0f;
                writer.Write(o2Rate);
                writer.Write(co2Rate);
            }
            else
            {
                writer.Write((byte)0);
                writer.Write(0f);
                writer.Write(0f);
            }

            return ms.ToArray();
        }

        private byte[] EncodeState()
        {
            using var ms = new MemoryStream();
            using var writer = new BinaryWriter(ms);

            writer.Write(StateVersion);

            Amounts amounts = _amounts ?? gameObject.GetAmounts();
            AmountInstance hp = amounts?.Get(Db.Get().Amounts.HitPoints.Id);
            float hitPoints = hp != null ? hp.value : 0f;
            writer.Write(hitPoints);

            var health = _health ?? GetComponent<Health>();
            writer.Write(health != null ? (byte)health.State : (byte)0);

            string cause = string.Empty;
            if (health != null && health.CauseOfIncapacitation.IsValid)
                cause = health.CauseOfIncapacitation.Name ?? string.Empty;
            writer.Write(cause);

            byte flags = 0;
            var prefab = _prefabId ?? GetComponent<KPrefabID>();
            if (prefab != null)
            {
                if (prefab.HasTag(GameTags.Dead)) flags |= FlagDead;
                if (prefab.HasTag(GameTags.Corpse)) flags |= FlagCorpse;
                if (prefab.HasTag(GameTags.Incapacitated)) flags |= FlagIncapacitated;
                if (prefab.HasTag(GameTags.Dying)) flags |= FlagDying;
                if (prefab.HasTag(GameTags.SuffocatingIncapacitated)) flags |= FlagSuffocatingIncapacitated;
            }
            writer.Write(flags);

            var element = _element ?? GetComponent<PrimaryElement>();
            writer.Write(element != null ? element.DiseaseIdx : byte.MaxValue);
            writer.Write(element != null ? element.DiseaseCount : 0);

            var sicknesses = _sicknesses ?? _modifiers?.sicknesses;
            var list = sicknesses?.ModifierList;
            int sicknessCount = 0;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i]?.modifier != null)
                        sicknessCount++;
                }
            }
            writer.Write((byte)Mathf.Min(sicknessCount, MaxSicknesses));

            if (list != null && sicknessCount > 0)
            {
                int written = 0;
                for (int i = 0; i < list.Count && written < MaxSicknesses; i++)
                {
                    var instance = list[i];
                    if (instance?.modifier == null)
                        continue;
                    writer.Write(instance.modifier.Id ?? string.Empty);
                    writer.Write(instance.ExposureInfo.sourceInfo ?? string.Empty);
                    written++;
                }
            }

            return ms.ToArray();
        }

        private void OnSyncedVitalsChanged(byte[] oldValue, byte[] newValue)
        {
            using var _ = Profiler.Scope();

            if (isServer || newValue == null || newValue.Length == 0)
                return;

            try
            {
                ApplyContinuous(newValue);
            }
            catch (Exception ex)
            {
                DebugConsole.LogError($"[VitalStatsSyncer.OnSyncedVitalsChanged] {ex}");
            }
        }

        private void OnSyncedVitalStateChanged(byte[] oldValue, byte[] newValue)
        {
            using var _ = Profiler.Scope();

            if (isServer || newValue == null || newValue.Length == 0)
                return;

            try
            {
                ApplyState(newValue);
            }
            catch (Exception ex)
            {
                DebugConsole.LogError($"[VitalStatsSyncer.OnSyncedVitalStateChanged] {ex}");
            }
        }

        private void ApplyContinuous(byte[] data)
        {
            using var ms = new MemoryStream(data, false);
            using var reader = new BinaryReader(ms);

            byte version = reader.ReadByte();
            if (version != ContinuousVersion)
                return;

            int count = reader.ReadUInt16();
            if (count > MaxAmounts)
                return;

            var entries = new List<(ushort index, float value)>(count);
            for (int i = 0; i < count; i++)
            {
                ushort index = reader.ReadUInt16();
                float value = reader.ReadSingle();
                if (float.IsNaN(value) || float.IsInfinity(value))
                    continue;
                entries.Add((index, value));
            }

            int attrCount = reader.ReadUInt16();
            if (attrCount > MaxAttributes)
                return;
            var attrEntries = new List<(ushort index, float value)>(attrCount);
            for (int i = 0; i < attrCount; i++)
            {
                ushort index = reader.ReadUInt16();
                float value = reader.ReadSingle();
                if (float.IsNaN(value) || float.IsInfinity(value))
                    continue;
                attrEntries.Add((index, value));
            }

            float temperature = reader.ReadSingle();
            if (float.IsNaN(temperature) || float.IsInfinity(temperature))
                temperature = 0f;

            byte hasAirByte = reader.ReadByte();
            float o2Rate = reader.ReadSingle();
            float co2Rate = reader.ReadSingle();
            if (float.IsNaN(o2Rate) || float.IsInfinity(o2Rate))
                o2Rate = 0f;
            if (float.IsNaN(co2Rate) || float.IsInfinity(co2Rate))
                co2Rate = 0f;

            EnsureAmountTable();
            EnsureAttributeTable();
            var amounts = _amounts ?? gameObject.GetAmounts();
            if (amounts == null)
                return;
            var attributes = gameObject.GetAttributes();

            bool previous = IsApplyingVitals;
            IsApplyingVitals = true;
            try
            {
                _authoritativeAmounts.Clear();
                for (int i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];
                    if (entry.index >= _amountIds.Count)
                        continue;

                    string id = _amountIds[entry.index];
                    _authoritativeAmounts.Add((id, entry.value));
                    var instance = amounts.Get(id);
                    if (instance == null)
                        continue;
                    instance.SetValue(entry.value);
                }

                _authoritativeAttributes.Clear();
                for (int i = 0; i < attrEntries.Count; i++)
                {
                    var entry = attrEntries[i];
                    if (entry.index >= _attributeTable.Count)
                        continue;
                    _authoritativeAttributes.Add((entry.index, entry.value));
                    var attribute = _attributeTable[entry.index];
                    var instance = attributes.Get(attribute.Id) ?? attributes.Add(attribute);
                    if (instance != null)
                        ApplyAttributeValue(entry.index, instance, entry.value);
                }

                var element = _element ?? GetComponent<PrimaryElement>();
                if (element != null && temperature > 0f)
                {
                    _authoritativeTemperature = temperature;
                    element.Temperature = temperature;
                }

                _hasOxygenData = true;
                _authoritativeHasOxygen = hasAirByte != 0;
                _authoritativeO2Rate = o2Rate;
                _authoritativeCo2Rate = co2Rate;
                ApplyBreathingState();
            }
            finally
            {
                IsApplyingVitals = previous;
            }
        }

        private void ApplyAttributeValue(int index, AttributeInstance instance, float targetDisplayValue)
        {
            if (!_attributeSyncModifiers.TryGetValue(index, out var modifier))
            {
                modifier = new AttributeModifier(instance.Id, 0f, ONI_Together.STRINGS.UI.MP_OVERLAY.SYNCED_ATTRIBUTE, is_multiplier: false, uiOnly: false, is_readonly: false);
                _attributeSyncModifiers[index] = modifier;
                instance.Add(modifier);
            }

            modifier.SetValue(0f);
            float baseline = instance.GetTotalDisplayValue();
            modifier.SetValue(targetDisplayValue - baseline);
            instance.OnDirty?.Invoke();
        }

        private void ApplyBreathingState()
        {
            if (_breather == null || !_hasOxygenData)
                return;

            if (_breather.HasOxygen == _authoritativeHasOxygen)
                return;

            _breather.hasAir = _authoritativeHasOxygen;
            _breather.Trigger((int) GameHashes.OxygenBreatherHasAirChanged, BoxedBools.Box(_authoritativeHasOxygen));
        }

        private void FeedClientBreathing(float dt)
        {
            if (_breather == null || !_hasOxygenData || dt <= 0f)
                return;
            if (Game.Instance == null || Game.Instance.accumulators == null)
                return;

            var o2Handle = _breather.O2Accumulator;
            if (o2Handle != HandleVector<int>.InvalidHandle && _authoritativeO2Rate != 0f)
                Game.Instance.accumulators.Accumulate(o2Handle, _authoritativeO2Rate * dt);

            var co2Handle = _breather.co2Accumulator;
            if (co2Handle != HandleVector<int>.InvalidHandle && _authoritativeCo2Rate != 0f)
                Game.Instance.accumulators.Accumulate(co2Handle, _authoritativeCo2Rate * dt);
        }

        private void ApplyState(byte[] data)
        {
            using var ms = new MemoryStream(data, false);
            using var reader = new BinaryReader(ms);

            byte version = reader.ReadByte();
            if (version != StateVersion)
                return;

            float hitPoints = reader.ReadSingle();
            byte healthState = reader.ReadByte();
            string cause = reader.ReadString();
            byte flags = reader.ReadByte();
            byte diseaseIdx = reader.ReadByte();
            int diseaseCount = reader.ReadInt32();
            int sicknessCount = reader.ReadByte();
            if (sicknessCount > MaxSicknesses)
                return;

            var sicknesses = new List<(string id, string source)>(sicknessCount);
            for (int i = 0; i < sicknessCount; i++)
            {
                string id = reader.ReadString();
                string source = reader.ReadString();
                if (!string.IsNullOrEmpty(id))
                    sicknesses.Add((id, source));
            }

            _stateHitPoints = hitPoints;
            _stateHealth = healthState;
            _stateCause = cause;
            _stateFlags = flags;
            _stateDiseaseIdx = diseaseIdx;
            _stateDiseaseCount = diseaseCount;
            _stateSicknesses.Clear();
            _stateSicknesses.AddRange(sicknesses);
            _hasState = true;

            ApplyStateValues();
        }

        private void ApplyStateValues()
        {
            bool previous = IsApplyingVitals;
            IsApplyingVitals = true;
            try
            {
                var amounts = _amounts ?? gameObject.GetAmounts();
                var hp = amounts?.Get(Db.Get().Amounts.HitPoints.Id);
                var health = _health ?? GetComponent<Health>();
                bool firstApply = !_stateValuesApplied;
                bool healthChanged = false;
                if (hp != null && !float.IsNaN(_stateHitPoints) && !float.IsInfinity(_stateHitPoints))
                {
                    float clamped = Mathf.Clamp(_stateHitPoints, hp.GetMin(), hp.GetMax());
                    float delta = clamped - hp.value;
                    if (Mathf.Abs(delta) > 0.0001f)
                    {
                        hp.SetValue(clamped);
                        health?.OnHealthChanged(delta);
                        healthChanged = true;
                    }
                }

                if (health != null)
                {
                    var targetState = (Health.HealthState)_stateHealth;
                    if (!healthChanged && (firstApply || _lastAppliedHealthState != targetState))
                        health.OnHealthChanged(0f);
                    _lastAppliedHealthState = targetState;
                }
                _stateValuesApplied = true;

                if (health != null)
                {
                    Tag causeTag = string.IsNullOrEmpty(_stateCause) ? Tag.Invalid : new Tag(_stateCause);
                    if (!health.CauseOfIncapacitation.Equals(causeTag))
                        health.CauseOfIncapacitation = causeTag;
                }

                var prefab = _prefabId ?? GetComponent<KPrefabID>();
                if (prefab != null)
                {
                    bool dead = (_stateFlags & FlagDead) != 0;
                    SetTag(prefab, GameTags.Dead, dead);
                    SetTag(prefab, GameTags.Corpse, (_stateFlags & FlagCorpse) != 0);
                    SetTag(prefab, GameTags.Incapacitated, (_stateFlags & FlagIncapacitated) != 0);
                    SetTag(prefab, GameTags.Dying, (_stateFlags & FlagDying) != 0);
                    SetTag(prefab, GameTags.SuffocatingIncapacitated, (_stateFlags & FlagSuffocatingIncapacitated) != 0);

                    if (dead)
                    {
                        // MinionIdentity.OnDied normally removes the dupe from the live roster; keep
                        // the count/roster consistent even if a listener aborted before that step.
                        var minion = GetComponent<MinionIdentity>();
                        if (minion != null)
                        {
                            global::Components.LiveMinionIdentities.Remove(minion);
                            if (global::Components.LiveMinionIdentitiesByModel.TryGetValue(minion.model, out var byModel))
                                byModel.Remove(minion);
                        }
                    }
                }

                var element = _element ?? GetComponent<PrimaryElement>();
                ApplyDisease(element, _stateDiseaseIdx, _stateDiseaseCount);
                ApplySicknesses();
            }
            finally
            {
                IsApplyingVitals = previous;
            }
        }

        private static void SetTag(KPrefabID prefab, Tag tag, bool present)
        {
            if (present)
            {
                if (!prefab.HasTag(tag))
                    prefab.AddTag(tag);
            }
            else if (prefab.HasTag(tag))
            {
                prefab.RemoveTag(tag);
            }
        }

        private static void ApplyDisease(PrimaryElement element, byte targetIdx, int targetCount)
        {
            if (element == null)
                return;

            int currentCount = element.DiseaseCount;
            byte currentIdx = element.DiseaseIdx;

            if (targetCount <= 0 || targetIdx == byte.MaxValue)
            {
                if (currentCount > 0)
                    element.ModifyDiseaseCount(-currentCount, "ONITogether.SyncedDisease");
                return;
            }

            if (currentIdx != targetIdx)
            {
                if (currentCount > 0)
                    element.ModifyDiseaseCount(-currentCount, "ONITogether.SyncedDisease");
                element.AddDisease(targetIdx, targetCount, "ONITogether.SyncedDisease");
            }
            else
            {
                int diff = targetCount - currentCount;
                if (diff != 0)
                    element.ModifyDiseaseCount(diff, "ONITogether.SyncedDisease");
            }
        }

        private void ApplySicknesses()
        {
            var modifiers = _modifiers ?? GetComponent<Modifiers>();
            var sicknesses = modifiers?.sicknesses ?? _sicknesses;
            if (sicknesses == null)
                return;

            var list = sicknesses.ModifierList;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var instance = list[i];
                string id = instance?.modifier?.Id;
                if (string.IsNullOrEmpty(id))
                    continue;

                bool present = false;
                for (int j = 0; j < _stateSicknesses.Count; j++)
                {
                    if (_stateSicknesses[j].id == id)
                    {
                        present = true;
                        break;
                    }
                }

                if (!present)
                    instance.Cure();
            }

            for (int i = 0; i < _stateSicknesses.Count; i++)
            {
                var target = _stateSicknesses[i];
                bool present = false;
                for (int j = 0; j < list.Count; j++)
                {
                    if (list[j]?.modifier?.Id == target.id)
                    {
                        present = true;
                        break;
                    }
                }

                if (!present && Db.Get().Sicknesses.Get(target.id) != null)
                    sicknesses.Infect(new SicknessExposureInfo(target.id, target.source ?? string.Empty));
            }
        }

        [Every(0.5f)]
        private void ReconcileClientOnInterval()
        {
            if (!isClient || !inSession)
                return;

            bool previous = IsApplyingVitals;
            IsApplyingVitals = true;
            try
            {
                var amounts = _amounts ?? gameObject.GetAmounts();
                if (amounts != null)
                {
                    for (int i = 0; i < _authoritativeAmounts.Count; i++)
                    {
                        var entry = _authoritativeAmounts[i];
                        var instance = amounts.Get(entry.id);
                        if (instance == null)
                            continue;
                        if (Mathf.Abs(instance.value - entry.value) > 0.0001f)
                            instance.SetValue(entry.value);
                    }
                }

                if (_authoritativeTemperature > 0f)
                {
                    var element = _element ?? GetComponent<PrimaryElement>();
                    if (element != null && Mathf.Abs(element.Temperature - _authoritativeTemperature) > 0.01f)
                        element.Temperature = _authoritativeTemperature;
                }

                var attributes = gameObject.GetAttributes();
                if (attributes != null && _authoritativeAttributes.Count > 0)
                {
                    for (int i = 0; i < _authoritativeAttributes.Count; i++)
                    {
                        var entry = _authoritativeAttributes[i];
                        if (entry.index >= _attributeTable.Count)
                            continue;
                        var attribute = _attributeTable[entry.index];
                        var instance = attributes.Get(attribute.Id) ?? attributes.Add(attribute);
                        if (instance != null
                            && Mathf.Abs(instance.GetTotalDisplayValue() - entry.value) > 0.0001f)
                            ApplyAttributeValue(entry.index, instance, entry.value);
                    }
                }

                if (_hasState)
                    ApplyStateValues();

                ApplyBreathingState();
            }
            finally
            {
                IsApplyingVitals = previous;
            }
        }
    }
}
