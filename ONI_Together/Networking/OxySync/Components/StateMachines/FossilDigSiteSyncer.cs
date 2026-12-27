using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.StateMachines
{
    /// <summary>
    /// Dig order and progress of the fossil hunt dig sites (MajorFossilDigSite,
    /// MinorFossilDigSite). Clients follow the host and send their dig orders to it.
    /// </summary>
    [SkipSaveFileSerialization]
    public class FossilDigSiteSyncer : NetworkBehaviour
    {
        private MajorFossilDigSite.Instance _major;
        private MinorFossilDigSite.Instance _minor;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private bool _hasHostState;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private bool _markedForDig;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private bool _revealed;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private bool _questCompleted;

        private bool IsMarkedForDig => _major != null ? _major.sm.MarkedForDig.Get(_major) : _minor != null && _minor.sm.MarkedForDig.Get(_minor);

        public override void OnSpawn()
        {
            base.OnSpawn();
            _major = gameObject.GetSMI<MajorFossilDigSite.Instance>();
            _minor = gameObject.GetSMI<MinorFossilDigSite.Instance>();
            SyncInterval = 0.1f;
        }

        /// <summary>Returns true when a client handed the button press to the host.</summary>
        public static bool TryRequestToggle(GameObject site)
        {
            if (!MultiplayerSession.IsClient || !site.TryGetComponent<FossilDigSiteSyncer>(out var syncer))
                return false;

            syncer.CallCommand(nameof(CmdSetMarkedForDig), !syncer.IsMarkedForDig);
            return true;
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private void CmdSetMarkedForDig(bool marked)
        {
            if (!isServer || IsMarkedForDig == marked)
                return;

            _major?.OnExcavateButtonPressed();
            _minor?.OnExcavateButtonPressed();
        }

        private void Update()
        {
            if (!inSession)
                return;

            if (isServer)
                SampleHost();
            else if (_hasHostState && _major != null)
                ApplyMajor();
            else if (_hasHostState && _minor != null)
                ApplyMinor();
        }

        private void SampleHost()
        {
            _markedForDig = IsMarkedForDig;
            if (_major != null)
            {
                _revealed = _major.sm.IsRevealed.Get(_major);
                _questCompleted = _major.sm.IsQuestCompleted.Get(_major);
            }
            else if (_minor != null)
            {
                _revealed = _minor.sm.IsRevealed.Get(_minor);
                _questCompleted = _minor.sm.IsQuestCompleted.Get(_minor);
            }
            _hasHostState = true;
        }

        // IsRevealed is set before the state is entered: Reveal() then skips the
        // notification and the loot, which come from the host.
        private void ApplyMajor()
        {
            var sm = _major.sm;
            sm.IsRevealed.Set(_revealed, _major);
            sm.IsQuestCompleted.Set(_questCompleted, _major);
            if (sm.MarkedForDig.Get(_major) != _markedForDig)
            {
                sm.MarkedForDig.Set(_markedForDig, _major);
                _major.excavateWorkable.SetShouldShowSkillPerkStatusItem(_markedForDig && !_revealed);
            }

            if (_major.IsInsideState(sm.Completed))
                return;
            if (_questCompleted)
                _major.GoTo(sm.Completed);
            else if (_revealed && !_major.IsInsideState(sm.WaitingForQuestCompletion))
                _major.GoTo(sm.WaitingForQuestCompletion);
        }

        private void ApplyMinor()
        {
            var sm = _minor.sm;
            sm.IsRevealed.Set(_revealed, _minor);
            sm.IsQuestCompleted.Set(_questCompleted, _minor);
            if (sm.MarkedForDig.Get(_minor) != _markedForDig)
            {
                sm.MarkedForDig.Set(_markedForDig, _minor);
                _minor.workable.SetShouldShowSkillPerkStatusItem(_markedForDig && !_revealed);
            }

            if (_minor.IsInsideState(sm.Completed))
                return;
            if (_questCompleted)
                _minor.GoTo(sm.Completed);
            else if (_revealed && !_minor.IsInsideState(sm.WaitingForQuestCompletion))
                _minor.GoTo(sm.WaitingForQuestCompletion);
        }
    }
}
