using KSerialization;
using ONI_Together.Networking.OxySync.Attributes;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
    [SkipSaveFileSerialization]
    [SyncPriority(0)]
    [EventDrivenSync]
    public class GenericGeneratorSyncer : NetworkBehaviour
    {
        private static readonly int JoulesHash = nameof(_joulesAvailable).GetHashCode();

        private Generator _generator;

        [SyncVar(Hook = nameof(OnJoulesChanged))]
        private float _joulesAvailable;

        public override void OnSpawn()
        {
            base.OnSpawn();
            _generator = GetComponent<Generator>();
        }

        private void Update()
        {
            if (!isServer || _generator == null) return;
            float current = _generator.JoulesAvailable;
            if (Mathf.Abs(current - _joulesAvailable) <= 0.01f) return;
            _joulesAvailable = current;
            MarkSyncVarAsDirty(JoulesHash);
        }

        private void OnJoulesChanged(float oldValue, float newValue)
        {
            if (_generator == null) return;
            _generator.AssignJoulesAvailable(newValue);
        }
    }
}
