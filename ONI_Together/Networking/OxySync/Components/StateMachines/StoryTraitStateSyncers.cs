using System.Collections.Generic;
using KSerialization;
using ONI_Together.Networking.Components;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

// Per-trait state machine syncers for the six vanilla story traits. These replace the
// legacy StateMachineStateSyncer entries for FossilHuntInitializer, LonelyMinionHouse
// and MorbRoverMakerStorytrait (state name only) and cover MegaBrainTank,
// GravitasCreatureManipulator, HijackedHeadquarters and the MorbRoverMaker machine
// itself, which were previously unsynced. Each syncer freezes the client state
// machine (StateMachineSyncer base) and replicates its parameters/serialized fields;
// story-level state, popups, quests and unlocks are owned by StorySyncer.

namespace ONI_Together.Networking.OxySync.StateMachines
{
    /// <summary>
    /// FossilHuntInitializer (decompilation: FossilHuntInitializer): parameters
    /// <c>storyCompleted</c> and <c>wasStoryStarted</c> drive Inactive/inProgress/StoryComplete.
    /// </summary>
    [SkipSaveFileSerialization]
    public class FossilHuntStateSyncer : StateMachineSyncer
    {
        private FossilHuntInitializer.Instance _smi;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private bool _storyCompleted;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private bool _wasStoryStarted;

        protected override StateMachine.Instance GetStateMachineInstance() => _smi;

        public override void OnSpawn()
        {
            base.OnSpawn();
            _smi = gameObject.GetSMI<FossilHuntInitializer.Instance>();
            SyncInterval = 0.1f;
        }

        protected override void OnServerSampleExtra()
        {
            if (_smi == null) return;
            _storyCompleted = _smi.sm.storyCompleted.Get(_smi);
            _wasStoryStarted = _smi.sm.wasStoryStarted.Get(_smi);
        }

        protected override void OnClientApplyExtra()
        {
            if (_smi == null) return;
            _smi.sm.storyCompleted.Set(_storyCompleted, _smi);
            _smi.sm.wasStoryStarted.Set(_wasStoryStarted, _smi);
        }

        protected override int SampleCurrentStateId()
        {
            if (_smi == null || _smi.sm == null) return -1;
            var sm = _smi.sm;
            if (_smi.IsInsideState(sm.Active.StoryComplete)) return 2;
            if (_smi.IsInsideState(sm.Active.inProgress)) return 1;
            return 0;
        }

        protected override void ApplyState(int stateId)
        {
            if (_smi == null || _smi.sm == null) return;
            var sm = _smi.sm;
            switch (stateId)
            {
                case 2:
                    if (!_smi.IsInsideState(sm.Active.StoryComplete))
                        _smi.TryGoTo(sm.Active.StoryComplete);
                    break;
                case 1:
                    if (!_smi.IsInsideState(sm.Active.inProgress))
                        _smi.TryGoTo(sm.Active.inProgress);
                    break;
                default:
                    if (!_smi.IsInsideState(sm.Inactive))
                        _smi.TryGoTo(sm.Inactive);
                    break;
            }
        }
    }

    /// <summary>
    /// LonelyMinionHouse (decompilation: LonelyMinionHouse): <c>QuestProgress</c> float
    /// parameter aggregates the three timed quests; quest instances themselves are
    /// synced by StorySyncer.
    /// </summary>
    [SkipSaveFileSerialization]
    public class LonelyMinionHouseStateSyncer : StateMachineSyncer
    {
        private LonelyMinionHouse.Instance _smi;
        private int _lastBlindsCount = -1;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private float _questProgress;

        protected override StateMachine.Instance GetStateMachineInstance() => _smi;

        public override void OnSpawn()
        {
            base.OnSpawn();
            _smi = gameObject.GetSMI<LonelyMinionHouse.Instance>();
            SyncInterval = 0.1f;
        }

        protected override void OnServerSampleExtra()
        {
            if (_smi == null) return;
            _questProgress = _smi.sm.QuestProgress.Get(_smi);
        }

        protected override void OnClientApplyExtra()
        {
            if (_smi == null) return;

            _smi.sm.QuestProgress.Set(_questProgress, _smi, silenceEvents: true);

            // Mirrors the blinds animation advance in LonelyMinionHouse.OnQuestProgressChanged.
            int count = Mathf.RoundToInt(_questProgress * 3f);
            if (count != _lastBlindsCount)
            {
                _lastBlindsCount = count;
                var blinds = _smi.blinds;
                if (blinds != null && blinds.meterController != null && count > 0)
                    blinds.meterController.Queue($"meter_blinds_{count - 1}");
            }
        }

        protected override int SampleCurrentStateId()
        {
            if (_smi == null || _smi.sm == null) return -1;
            var sm = _smi.sm;
            if (_smi.IsInsideState(sm.Active.StoryComplete)) return 2;
            if (_smi.IsInsideState(sm.Active)) return 1;
            return 0;
        }

        protected override void ApplyState(int stateId)
        {
            if (_smi == null || _smi.sm == null) return;
            var sm = _smi.sm;
            switch (stateId)
            {
                case 2:
                    if (!_smi.IsInsideState(sm.Active.StoryComplete))
                        _smi.TryGoTo(sm.Active.StoryComplete);
                    break;
                case 1:
                    if (!_smi.IsInsideState(sm.Active))
                        _smi.TryGoTo(sm.Active);
                    break;
                default:
                    if (!_smi.IsInsideState(sm.Inactive))
                        _smi.TryGoTo(sm.Inactive);
                    break;
            }
        }
    }

    /// <summary>
    /// MorbRoverMakerStorytrait (decompilation: MorbRoverMakerStorytrait): the story
    /// trait machine only carries the <c>HasAnyBioBotBeenReleased</c> parameter; its
    /// single root state never changes.
    /// </summary>
    [SkipSaveFileSerialization]
    public class MorbRoverMakerStorytraitSyncer : StateMachineSyncer
    {
        private MorbRoverMakerStorytrait.Instance _smi;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private bool _hasAnyBioBotBeenReleased;

        protected override StateMachine.Instance GetStateMachineInstance() => _smi;

        public override void OnSpawn()
        {
            base.OnSpawn();
            _smi = gameObject.GetSMI<MorbRoverMakerStorytrait.Instance>();
            SyncInterval = 0.1f;
        }

        protected override void OnServerSampleExtra()
        {
            if (_smi == null) return;
            _hasAnyBioBotBeenReleased = _smi.sm.HasAnyBioBotBeenReleased.Get(_smi);
        }

        protected override void OnClientApplyExtra()
        {
            if (_smi == null) return;
            _smi.sm.HasAnyBioBotBeenReleased.Set(_hasAnyBioBotBeenReleased, _smi);
        }

        protected override int SampleCurrentStateId() => 0;

        protected override void ApplyState(int stateId)
        {
        }
    }

    /// <summary>
    /// MorbRoverMaker machine (decompilation: MorbRoverMaker): germ intake and rover
    /// crafting. Parameters <c>Germs</c>, <c>CraftProgress</c>,
    /// <c>UncoverOrderRequested</c> and <c>WasUncoverByDuplicant</c> mirror the host;
    /// rover spawns themselves stay suppressed on clients (RoverPatches).
    /// </summary>
    [SkipSaveFileSerialization]
    public class MorbRoverMakerStateSyncer : StateMachineSyncer
    {
        private MorbRoverMaker.Instance _smi;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private long _germs;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private float _craftProgress;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private bool _uncoverOrderRequested;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private bool _wasUncoverByDuplicant;

        protected override StateMachine.Instance GetStateMachineInstance() => _smi;

        public override void OnSpawn()
        {
            base.OnSpawn();
            _smi = gameObject.GetSMI<MorbRoverMaker.Instance>();
            SyncInterval = 0.1f;
        }

        protected override void OnServerSampleExtra()
        {
            if (_smi == null) return;
            _germs = _smi.sm.Germs.Get(_smi);
            _craftProgress = _smi.sm.CraftProgress.Get(_smi);
            _uncoverOrderRequested = _smi.sm.UncoverOrderRequested.Get(_smi);
            _wasUncoverByDuplicant = _smi.sm.WasUncoverByDuplicant.Get(_smi);
        }

        protected override void OnClientApplyExtra()
        {
            if (_smi == null) return;
            _smi.sm.Germs.Set(_germs, _smi);
            _smi.sm.CraftProgress.Set(_craftProgress, _smi);
            _smi.sm.UncoverOrderRequested.Set(_uncoverOrderRequested, _smi);
            _smi.sm.WasUncoverByDuplicant.Set(_wasUncoverByDuplicant, _smi);
            _smi.UpdateMeters();
        }

        protected override int SampleCurrentStateId()
        {
            if (_smi == null || _smi.sm == null) return -1;
            var sm = _smi.sm;
            var op = sm.operational;
            if (_smi.IsInsideState(op.doctor.working)) return 11;
            if (_smi.IsInsideState(op.doctor.needed)) return 10;
            if (_smi.IsInsideState(op.finish)) return 12;
            if (_smi.IsInsideState(op.waitingForMorb)) return 9;
            if (_smi.IsInsideState(op.crafting.pst)) return 8;
            if (_smi.IsInsideState(op.crafting.loop)) return 7;
            if (_smi.IsInsideState(op.crafting.pre)) return 6;
            if (_smi.IsInsideState(op.crafting.conflict)) return 5;
            if (_smi.IsInsideState(op.crafting)) return 6;
            if (_smi.IsInsideState(op.idle)) return 4;
            if (_smi.IsInsideState(op.covered.complete)) return 3;
            if (_smi.IsInsideState(op.covered.careOrderGiven)) return 2;
            if (_smi.IsInsideState(op.covered.idle)) return 1;
            if (_smi.IsInsideState(op.covered)) return 1;
            if (_smi.IsInsideState(op)) return 4;
            return 0;
        }

        protected override void ApplyState(int stateId)
        {
            if (_smi == null || _smi.sm == null) return;
            var sm = _smi.sm;
            var op = sm.operational;
            StateMachine.BaseState target;
            switch (stateId)
            {
                case 11: target = op.doctor.working; break;
                case 10: target = op.doctor.needed; break;
                case 9: target = op.waitingForMorb; break;
                case 8: target = op.crafting.pst; break;
                case 7: target = op.crafting.loop; break;
                case 6: target = op.crafting.pre; break;
                case 5: target = op.crafting.conflict; break;
                case 4: target = op.idle; break;
                case 3: target = op.covered.complete; break;
                case 2: target = op.covered.careOrderGiven; break;
                case 1: target = op.covered.idle; break;
                default: target = sm.no_operational; break;
            }

            if (!_smi.IsInsideState(target))
                _smi.TryGoTo(target);
        }
    }

    /// <summary>
    /// MegaBrainTank (decompilation: MegaBrainTank.States): dormant/idle/active plus
    /// the serialized <c>introDisplayed</c> flag and the pending completion
    /// notification. Journal storage/consumption flows through the generic building
    /// and storage syncers.
    /// </summary>
    [SkipSaveFileSerialization]
    public class MegaBrainTankStateSyncer : StateMachineSyncer
    {
        private MegaBrainTank _tank;
        private MegaBrainTank.StatesInstance _smi;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private bool _introDisplayed;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private bool _endNotificationPending;

        public bool IsIntroDisplayed => _introDisplayed;
        public bool IsEndNotificationPending => _endNotificationPending;

        protected override StateMachine.Instance GetStateMachineInstance() => _smi;

        public override void OnSpawn()
        {
            base.OnSpawn();
            _tank = GetComponent<MegaBrainTank>();
            _smi = gameObject.GetSMI<MegaBrainTank.StatesInstance>();
            SyncInterval = 0.1f;
        }

        protected override void OnServerSampleExtra()
        {
            if (_tank == null || _smi == null) return;
            _introDisplayed = _tank.introDisplayed;
            _endNotificationPending = _smi.eventComplete != null;
        }

        protected override void OnClientApplyExtra()
        {
            if (_tank == null) return;
            _tank.introDisplayed = _introDisplayed;
        }

        protected override int SampleCurrentStateId()
        {
            if (_smi == null || _smi.sm == null) return -1;
            var sm = _smi.sm;
            if (_smi.IsInsideState(sm.common.active)) return 2;
            if (_smi.IsInsideState(sm.common.idle)) return 1;
            return 0;
        }

        protected override void ApplyState(int stateId)
        {
            if (_smi == null || _smi.sm == null) return;
            var sm = _smi.sm;
            switch (stateId)
            {
                case 2:
                    if (!_smi.IsInsideState(sm.common.active))
                        _smi.TryGoTo(sm.common.active);
                    break;
                case 1:
                    if (!_smi.IsInsideState(sm.common.idle))
                        _smi.TryGoTo(sm.common.idle);
                    break;
                default:
                    if (!_smi.IsInsideState(sm.common.dormant))
                        _smi.TryGoTo(sm.common.dormant);
                    break;
            }
        }
    }

    /// <summary>
    /// GravitasCreatureManipulator (decompilation: GravitasCreatureManipulator):
    /// capture/working/cooldown machine plus <c>ScannedSpecies</c>,
    /// <c>m_introPopupSeen</c>, <c>m_morphModeUnlocked</c> and the timers/target.
    /// Morph spawns stay suppressed on clients (EntitySpawnSyncPatches).
    /// </summary>
    [SkipSaveFileSerialization]
    public class GravitasCreatureManipulatorStateSyncer : StateMachineSyncer
    {
        private GravitasCreatureManipulator.Instance _smi;
        private int _lastTargetNetId = -1;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private float _cooldownTimer;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private float _workingTimer;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private int _creatureTargetNetId;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private bool _introPopupSeen;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private bool _morphModeUnlocked;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private bool _endNotificationPending;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private string _scannedSpeciesBlob = string.Empty;

        public bool IsEndNotificationPending => _endNotificationPending;

        protected override StateMachine.Instance GetStateMachineInstance() => _smi;

        public override void OnSpawn()
        {
            base.OnSpawn();
            _smi = gameObject.GetSMI<GravitasCreatureManipulator.Instance>();
            SyncInterval = 0.1f;
        }

        protected override void OnServerSampleExtra()
        {
            if (_smi == null) return;
            _cooldownTimer = _smi.sm.cooldownTimer.Get(_smi);
            _workingTimer = _smi.sm.workingTimer.Get(_smi);

            var target = _smi.sm.creatureTarget.Get(_smi);
            _creatureTargetNetId = target != null ? ResolveNetId(target) : 0;

            _introPopupSeen = _smi.m_introPopupSeen;
            _morphModeUnlocked = _smi.m_morphModeUnlocked;
            _endNotificationPending = _smi.m_endNotification != null;

            var species = new List<string>(_smi.ScannedSpecies.Count);
            foreach (var tag in _smi.ScannedSpecies)
                species.Add(tag.ToString());
            species.Sort();
            _scannedSpeciesBlob = string.Join("\n", species);
        }

        protected override void OnClientApplyExtra()
        {
            if (_smi == null) return;

            _smi.sm.cooldownTimer.Set(_cooldownTimer, _smi);
            _smi.sm.workingTimer.Set(_workingTimer, _smi);
            _smi.m_introPopupSeen = _introPopupSeen;
            _smi.m_morphModeUnlocked = _morphModeUnlocked;

            _smi.ScannedSpecies.Clear();
            if (!string.IsNullOrEmpty(_scannedSpeciesBlob))
            {
                var lines = _scannedSpeciesBlob.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    if (!string.IsNullOrEmpty(lines[i]))
                        _smi.ScannedSpecies.Add(new Tag(lines[i]));
                }
            }

            if (_creatureTargetNetId != _lastTargetNetId)
            {
                _lastTargetNetId = _creatureTargetNetId;
                GameObject target = null;
                if (_creatureTargetNetId != 0
                    && NetworkIdentityRegistry.TryGet(_creatureTargetNetId, out var identity)
                    && identity != null)
                {
                    target = identity.gameObject;
                }
                _smi.sm.creatureTarget.Set(target, _smi);
            }

            _smi.UpdateMeter();

            // Mirrors GravitasCreatureManipulator.UpdateStatusItems.
            var selectable = gameObject.GetComponent<KSelectable>();
            if (selectable != null)
            {
                selectable.ToggleStatusItem(Db.Get().BuildingStatusItems.CreatureManipulatorProgress, !_morphModeUnlocked, _smi);
                selectable.ToggleStatusItem(Db.Get().BuildingStatusItems.CreatureManipulatorMorphMode, _morphModeUnlocked, _smi);
                selectable.ToggleStatusItem(Db.Get().BuildingStatusItems.CreatureManipulatorMorphModeLocked, !_morphModeUnlocked, _smi);
            }
        }

        protected override int SampleCurrentStateId()
        {
            if (_smi == null || _smi.sm == null) return -1;
            var sm = _smi.sm;
            var op = sm.operational;
            if (_smi.IsInsideState(op.working.pst)) return 5;
            if (_smi.IsInsideState(op.working.loop)) return 4;
            if (_smi.IsInsideState(op.working.pre)) return 3;
            if (_smi.IsInsideState(op.cooldown)) return 6;
            if (_smi.IsInsideState(op.capture)) return 2;
            if (_smi.IsInsideState(op.idle)) return 1;
            return 0;
        }

        protected override void ApplyState(int stateId)
        {
            if (_smi == null || _smi.sm == null) return;
            var sm = _smi.sm;
            var op = sm.operational;
            StateMachine.BaseState target;
            switch (stateId)
            {
                case 6: target = op.cooldown; break;
                case 5: target = op.working.pst; break;
                case 4: target = op.working.loop; break;
                case 3: target = op.working.pre; break;
                case 2: target = op.capture; break;
                case 1: target = op.idle; break;
                default: target = sm.inoperational; break;
            }

            if (!_smi.IsInsideState(target))
                _smi.TryGoTo(target);
        }

        private static int ResolveNetId(GameObject go)
        {
            if (go == null) return 0;
            var identity = go.GetExistingNetIdentity();
            return identity != null ? identity.NetId : 0;
        }
    }

    /// <summary>
    /// HijackedHeadquarters (decompilation: HijackedHeadquarters): passcode/intercept/
    /// ready-to-print machine plus <c>interceptCharges</c>, <c>passcodeUnlocked</c>,
    /// <c>hasBeenCompleted</c>, <c>m_introPopupSeen</c>, <c>printCounts</c> and
    /// <c>userMaxCapacity</c>. Intercept/print actions from clients are forwarded as
    /// commands on this syncer; printed entities flow through the generic entity
    /// and ground-item reconciliation.
    /// </summary>
    [SkipSaveFileSerialization]
    public class HijackedHeadquartersStateSyncer : StateMachineSyncer
    {
        private HijackedHeadquarters.Instance _smi;
        private bool _lastPasscodeUnlocked;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private int _interceptCharges;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private bool _passcodeUnlocked;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private bool _hasBeenCompleted;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private bool _introPopupSeen;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private bool _endNotificationPending;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private float _userMaxCapacity = 500f;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private string _printCountsBlob = string.Empty;

        public bool IsEndNotificationPending => _endNotificationPending;

        public static void SendInterceptRequest(GameObject go)
        {
            if (go == null) return;
            if (go.TryGetComponent<HijackedHeadquartersStateSyncer>(out var syncer) && syncer != null)
                syncer.CallCommand(nameof(CmdHijackedIntercept));
        }

        public static void SendPrintRequest(GameObject go, string selectedEntityTag)
        {
            if (go == null) return;
            if (go.TryGetComponent<HijackedHeadquartersStateSyncer>(out var syncer) && syncer != null)
                syncer.CallCommand(nameof(CmdHijackedPrint), selectedEntityTag ?? string.Empty);
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private void CmdHijackedIntercept()
        {
            if (!isServer || _smi == null) return;
            _smi.Intercept();
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private void CmdHijackedPrint(string selectedEntityTag)
        {
            if (!isServer || _smi == null || string.IsNullOrEmpty(selectedEntityTag)) return;
            if (PrinterceptorScreen.Instance != null)
                PrinterceptorScreen.Instance.selectedEntityTag = new Tag(selectedEntityTag);
            _smi.Trigger((int)GameHashes.PrinterceptorPrint);
        }

        protected override StateMachine.Instance GetStateMachineInstance() => _smi;

        public override void OnSpawn()
        {
            base.OnSpawn();
            _smi = gameObject.GetSMI<HijackedHeadquarters.Instance>();
            SyncInterval = 0.1f;
        }

        protected override void OnServerSampleExtra()
        {
            if (_smi == null) return;
            _interceptCharges = _smi.sm.interceptCharges.Get(_smi);
            _passcodeUnlocked = _smi.sm.passcodeUnlocked.Get(_smi);
            _hasBeenCompleted = _smi.sm.hasBeenCompleted.Get(_smi);
            _introPopupSeen = _smi.m_introPopupSeen;
            _endNotificationPending = _smi.m_endNotification != null;
            _userMaxCapacity = _smi.userMaxCapacity;

            var lines = new List<string>(_smi.printCounts.Count);
            foreach (var kvp in _smi.printCounts)
                lines.Add(kvp.Key.ToString() + "=" + kvp.Value);
            lines.Sort();
            _printCountsBlob = string.Join("\n", lines);
        }

        protected override void OnClientApplyExtra()
        {
            if (_smi == null) return;

            _smi.sm.interceptCharges.Set(_interceptCharges, _smi);
            _smi.sm.passcodeUnlocked.Set(_passcodeUnlocked, _smi);
            _smi.sm.hasBeenCompleted.Set(_hasBeenCompleted, _smi);
            _smi.m_introPopupSeen = _introPopupSeen;

            if (_passcodeUnlocked && !_lastPasscodeUnlocked)
                _smi.UnlockPrinterceptor();
            _lastPasscodeUnlocked = _passcodeUnlocked;

            if (!Mathf.Approximately(_userMaxCapacity, _smi.userMaxCapacity))
            {
                _smi.userMaxCapacity = _userMaxCapacity;
                _smi.ApplyMaxCapacity();
            }

            _smi.printCounts.Clear();
            if (!string.IsNullOrEmpty(_printCountsBlob))
            {
                var lines = _printCountsBlob.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    int eq = lines[i].IndexOf('=');
                    if (eq <= 0) continue;
                    string tagName = lines[i].Substring(0, eq);
                    if (int.TryParse(lines[i].Substring(eq + 1), out int count))
                        _smi.printCounts[new Tag(tagName)] = count;
                }
            }

            _smi.UpdateMeter();
        }

        protected override int SampleCurrentStateId()
        {
            if (_smi == null || _smi.sm == null) return -1;
            var sm = _smi.sm;
            var op = sm.operational;
            if (_smi.IsInsideState(op.readyToPrint.pst)) return 9;
            if (_smi.IsInsideState(op.readyToPrint.loop)) return 8;
            if (_smi.IsInsideState(op.readyToPrint.pre)) return 7;
            if (_smi.IsInsideState(op.printing)) return 10;
            if (_smi.IsInsideState(op.interceptPst)) return 6;
            if (_smi.IsInsideState(op.interceptLoop)) return 5;
            if (_smi.IsInsideState(op.interceptPre)) return 4;
            if (_smi.IsInsideState(op.passcode.idle_unlocked)) return 3;
            if (_smi.IsInsideState(op.passcode.unlocking)) return 2;
            if (_smi.IsInsideState(op.passcode.idle_locked)) return 1;
            return 0;
        }

        protected override void ApplyState(int stateId)
        {
            if (_smi == null || _smi.sm == null) return;
            var sm = _smi.sm;
            var op = sm.operational;
            StateMachine.BaseState target;
            switch (stateId)
            {
                case 10: target = op.printing; break;
                case 9: target = op.readyToPrint.pst; break;
                case 8: target = op.readyToPrint.loop; break;
                case 7: target = op.readyToPrint.pre; break;
                case 6: target = op.interceptPst; break;
                case 5: target = op.interceptLoop; break;
                case 4: target = op.interceptPre; break;
                case 3: target = op.passcode.idle_unlocked; break;
                case 2: target = op.passcode.unlocking; break;
                case 1: target = op.passcode.idle_locked; break;
                default: target = sm.inoperational; break;
            }

            if (!_smi.IsInsideState(target))
                _smi.TryGoTo(target);
        }
    }
}
