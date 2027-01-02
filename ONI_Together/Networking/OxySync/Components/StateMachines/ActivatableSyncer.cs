using Shared.OxySync;
using Shared.OxySync.Attributes;

namespace ONI_Together.Networking.OxySync.StateMachines
{
    /// <summary>
    /// The "Activate" order and result of buildings like the story trait POIs
    /// (Activatable, KnockKnock).
    /// </summary>
    [SkipSaveFileSerialization]
    public class ActivatableSyncer : NetworkBehaviour
    {
        private Activatable _activatable;
        private bool _applying;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private bool _hasHostState;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private bool _ordered;

        [SyncVar(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private bool _activated;

        public override void OnSpawn()
        {
            base.OnSpawn();
            _activatable = GetComponent<Activatable>();
            SyncInterval = 0.1f;
        }

        /// <summary>Returns true when a client handed the button press to the host.</summary>
        public static bool TryRequestToggle(Activatable activatable)
        {
            if (!MultiplayerSession.IsClient || !activatable.TryGetComponent<ActivatableSyncer>(out var syncer) || syncer._applying)
                return false;

            syncer.CallCommand(nameof(CmdSetOrdered), activatable.activateChore == null);
            return true;
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private void CmdSetOrdered(bool ordered)
        {
            if (isServer && !_activatable.activated && (_activatable.activateChore != null) != ordered)
                _activatable.OnSidescreenButtonPressed();
        }

        private void Update()
        {
            if (!inSession || _activatable == null)
                return;

            if (isServer)
            {
                _activated = _activatable.activated;
                _ordered = !_activated && _activatable.activateChore != null;
                _hasHostState = true;
                return;
            }

            if (!_hasHostState)
                return;

            if (!_activatable.activated && (_activatable.activateChore != null) != _ordered)
            {
                _applying = true;
                try
                {
                    _activatable.OnSidescreenButtonPressed();
                }
                finally
                {
                    _applying = false;
                }
            }

            if (_activated && !_activatable.activated)
            {
                // onActivate stays on the host; it starts the story there.
                _activatable.activated = true;
                _activatable.awaitingActivation = false;
                _activatable.UpdateFlag();
            }
        }
    }
}
