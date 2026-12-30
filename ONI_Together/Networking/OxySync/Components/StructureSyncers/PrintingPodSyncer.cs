using System;
using System.Collections.Generic;
using System.IO;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Networking.Packets.Social;
using ONI_Together.Patches.GamePatches;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
    [SkipSaveFileSerialization]
    [FixedInterestGroup]
    [SyncPriority(180)]
    public class PrintingPodSyncer : NetworkBehaviour
    {
        public static PrintingPodSyncer? Instance { get; private set; }

        private Telepad _telepad;

        [SyncVar(Hook = nameof(OnTimeBeforeSpawnChanged))]
        private float _timeBeforeSpawn;

        public override void OnSpawn()
        {
            // Resolve the identity before NetworkBehaviour registers itself, otherwise the
            // OxySync lookup is indexed under the telepad's previous NetId.
            _telepad = GetComponent<Telepad>();
            NetId = (nameof(Telepad) + "_" + gameObject.GetMyWorldId()).GetHashCode();

            base.OnSpawn();

            Instance = this;
            SyncInterval = 0.2f;
            InterestGroup = -1;
        }

        public static PrintingPodSyncer? GetFor(Telepad telepad)
        {
            return telepad != null ? telepad.GetComponent<PrintingPodSyncer>() : null;
        }

        public override void OnCleanUp()
        {
            if (Instance == this)
                Instance = null;
            base.OnCleanUp();
        }

        public void RequestBroadcastOptions(byte[] optionsBlob, int worldIndex)
        {
            CallCommand(nameof(CmdBroadcastOptions), optionsBlob, worldIndex);
        }

        public void RequestRefreshOptions(byte[] optionsBlob, int worldIndex)
        {
            if (isServer)
            {
                ApplyRefreshedOptions(optionsBlob, worldIndex, applyOnHost: false);
                return;
            }

            CallCommand(nameof(CmdRefreshOptions), optionsBlob, worldIndex);
        }

        public void RequestMakeSelection(byte[] selectionBlob, int worldIndex)
        {
            CallCommand(nameof(CmdMakeSelection), selectionBlob, worldIndex);
        }

        public void RequestRejectAll(int worldIndex)
        {
            CallCommand(nameof(CmdRejectAll), worldIndex);
        }

        public void BroadcastCloseScreen(int reason)
        {
            CallClientRpc(nameof(RpcCloseScreen), reason);
        }

        private void Update()
        {
            if (!isServer || !inSession) return;
            if (Immigration.Instance == null) return;

            float current = Immigration.Instance.GetTimeRemaining();
            if (Math.Abs(current - _timeBeforeSpawn) > 0.001f)
                _timeBeforeSpawn = current;
        }

        private void OnTimeBeforeSpawnChanged(float oldValue, float newValue)
        {
            if (Immigration.Instance != null)
                Immigration.Instance.timeBeforeSpawn = newValue;
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private void CmdBroadcastOptions(byte[] optionsBlob, int worldIndex)
        {
            if (ImmigrantScreenPatch.OptionsLocked) return;
            if (Immigration.Instance == null || !Immigration.Instance.ImmigrantsAvailable) return;

            var options = DeserializeOptionsBlob(optionsBlob);
            if (options == null || options.Count == 0) return;

            ImmigrantScreenPatch.AvailableOptions = options;
            ImmigrantScreenPatch.OptionsLocked = true;

            DebugConsole.Log($"[PrintingPodSync] Server: Locked options, broadcasting {options.Count} options to clients");

            // A client may have opened the pod first. In that case the host is still showing
            // its own locally generated cards and must switch to the winning set.
            var screen = ImmigrantScreen.instance;
            if (screen != null
                && screen.gameObject.activeInHierarchy
                && screen.Telepad != null
                && screen.Telepad.GetMyWorldId() == worldIndex
                && !ImmigrantScreenPatch.ScreenPopulatedByPatch
                && !ImmigrantScreenPatch.ScreenMatchesOptions(screen, options))
            {
                ImmigrantScreenPatch.ApplyOptionsToScreen(screen);
            }

            CallClientRpc(nameof(RpcOptionsReceived), optionsBlob);
        }

        [ClientRpc(InterestGroup = -1, SendMode = (int)PacketSendMode.Reliable)]
        private void RpcOptionsReceived(byte[] optionsBlob)
        {
            if (ImmigrantScreenPatch.OptionsLocked) return;
            if (Immigration.Instance == null || !Immigration.Instance.ImmigrantsAvailable) return;

            var options = DeserializeOptionsBlob(optionsBlob);
            if (options == null || options.Count == 0) return;

            ImmigrantScreenPatch.AvailableOptions = options;
            ImmigrantScreenPatch.OptionsLocked = true;

            DebugConsole.Log($"[PrintingPodSync] Client: Received {options.Count} options, applying to screen");

            var screen = ImmigrantScreen.instance;
            if (screen != null
                && screen.gameObject.activeInHierarchy
                && !ImmigrantScreenPatch.ScreenPopulatedByPatch
                && !ImmigrantScreenPatch.ScreenMatchesOptions(screen, options))
            {
                ImmigrantScreenPatch.ApplyOptionsToScreen(screen);
            }
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private void CmdRefreshOptions(byte[] optionsBlob, int worldIndex)
        {
            if (Immigration.Instance == null || !Immigration.Instance.ImmigrantsAvailable) return;
            ApplyRefreshedOptions(optionsBlob, worldIndex, applyOnHost: true);
        }

        [ClientRpc(InterestGroup = -1, SendMode = (int)PacketSendMode.Reliable)]
        private void RpcOptionsRefreshed(byte[] optionsBlob)
        {
            if (Immigration.Instance == null || !Immigration.Instance.ImmigrantsAvailable) return;

            var options = DeserializeOptionsBlob(optionsBlob);
            if (options == null || options.Count == 0) return;

            ImmigrantScreenPatch.AvailableOptions = options;
            ImmigrantScreenPatch.OptionsLocked = true;

            var screen = ImmigrantScreen.instance;
            if (screen != null
                && screen.gameObject.activeInHierarchy
                && !ImmigrantScreenPatch.ScreenMatchesOptions(screen, options))
            {
                ImmigrantScreenPatch.ApplyOptionsToScreen(screen);
            }

            DebugConsole.Log($"[PrintingPodSync] Client: Refreshed {options.Count} options after reshuffle");
        }

        private void ApplyRefreshedOptions(byte[] optionsBlob, int worldIndex, bool applyOnHost)
        {
            var options = DeserializeOptionsBlob(optionsBlob);
            if (options == null || options.Count == 0) return;

            ImmigrantScreenPatch.AvailableOptions = options;
            ImmigrantScreenPatch.OptionsLocked = true;

            DebugConsole.Log($"[PrintingPodSync] Server: Refreshed {options.Count} options after reshuffle");

            if (applyOnHost)
            {
                var screen = ImmigrantScreen.instance;
                if (screen != null
                    && screen.gameObject.activeInHierarchy
                    && screen.Telepad != null
                    && screen.Telepad.GetMyWorldId() == worldIndex
                    && !ImmigrantScreenPatch.ScreenMatchesOptions(screen, options))
                {
                    ImmigrantScreenPatch.ApplyOptionsToScreen(screen);
                }
            }

            CallClientRpc(nameof(RpcOptionsRefreshed), optionsBlob);
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private void CmdMakeSelection(byte[] selectionBlob, int worldIndex)
        {
            if (Immigration.Instance == null || !Immigration.Instance.ImmigrantsAvailable) return;

            var opt = DeserializeSelectionBlob(selectionBlob);
            if (opt.EntryType < 0) return;

            Telepad telepad = FindTelepad(worldIndex);
            if (telepad == null) return;

            var deliverable = opt.ToGameDeliverable();
            if (deliverable == null) return;

            telepad.OnAcceptDelivery(deliverable);

            ImmigrantScreenPatch.ClearOptionsLock();
            CloseHostScreen();
            CallClientRpc(nameof(RpcCloseScreen), 0);
        }

        [Command(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private void CmdRejectAll(int worldIndex)
        {
            if (Immigration.Instance == null || !Immigration.Instance.ImmigrantsAvailable) return;

            Telepad telepad = FindTelepad(worldIndex);
            if (telepad == null) return;

            telepad.RejectAll();

            ImmigrantScreenPatch.ClearOptionsLock();
            CloseHostScreen();
            CallClientRpc(nameof(RpcCloseScreen), -1);
        }

        // IncludeHost so every peer, including the host, runs the same close/cleanup path.
        // The EndImmigration guard keeps a host that already delivered/rejected from advancing
        // the cycle a second time.
        [ClientRpc(InterestGroup = -1, SendMode = (int)PacketSendMode.Reliable, IncludeHost = true)]
        private void RpcCloseScreen(int reason)
        {
            ImmigrantScreenPatch.ClearOptionsLock();

            if (ImmigrantScreen.instance != null
                && ImmigrantScreen.instance.gameObject.activeInHierarchy)
                ImmigrantScreen.instance.Deactivate();

            if (Immigration.Instance != null && Immigration.Instance.ImmigrantsAvailable)
                Immigration.Instance.EndImmigration();
        }

        private static Telepad FindTelepad(int worldIndex)
        {
            foreach (Telepad existing in global::Components.Telepads.Items)
                if (existing.GetMyWorldId() == worldIndex)
                    return existing;
            return null;
        }

        private static void CloseHostScreen()
        {
            var screen = ImmigrantScreen.instance;
            if (screen != null && screen.gameObject.activeInHierarchy)
                screen.Deactivate();
        }

        public static byte[] SerializeOptionsBlob(List<ImmigrantOptionEntry> options)
        {
            using var ms = new MemoryStream();
            using var writer = new BinaryWriter(ms);
            writer.Write(options.Count);
            foreach (var opt in options)
                opt.Serialize(writer);
            return ms.ToArray();
        }

        public static List<ImmigrantOptionEntry> DeserializeOptionsBlob(byte[] data)
        {
            using var ms = new MemoryStream(data);
            using var reader = new BinaryReader(ms);
            int count = reader.ReadInt32();
            var result = new List<ImmigrantOptionEntry>(count);
            for (int i = 0; i < count; i++)
                result.Add(ImmigrantOptionEntry.Deserialize(reader));
            return result;
        }

        public static byte[] SerializeSelectionBlob(ImmigrantOptionEntry option)
        {
            using var ms = new MemoryStream();
            using var writer = new BinaryWriter(ms);
            option.Serialize(writer);
            return ms.ToArray();
        }

        public static ImmigrantOptionEntry DeserializeSelectionBlob(byte[] data)
        {
            using var ms = new MemoryStream(data);
            using var reader = new BinaryReader(ms);
            return ImmigrantOptionEntry.Deserialize(reader);
        }
    }
}
