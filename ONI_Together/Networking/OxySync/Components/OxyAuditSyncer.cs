using System.Collections.Generic;
using System.Text;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Networking.OxySync.OxyAudit;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// Finds storages whose contents differ between host and client. It only reports, it never repairs.
	// The client walks through the 16x16 chunks it has in view and sends one hash per chunk.
	// Contents are only sent back for chunks where the hash differs.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class OxyAuditSyncer : NetworkBehaviour
	{
		private const float CheckInterval = 0.25f;
		private const float MinPassDuration = 2f;
		private const int MaxBlobBytes = 800;

		public static OxyAuditSyncer Instance { get; private set; }

		private readonly AuditFindings _findings = new AuditFindings();
		private readonly Queue<int> _pendingGroups = new Queue<int>();
		private float _checkTimer;
		private float _passStart;

		// Off by default. Turned on by the client in the dev tools.
		internal bool Enabled { get; private set; }
		internal int ChunksChecked { get; private set; }
		internal int ChunksDifferent { get; private set; }
		internal AuditFindings Findings => _findings;

		public override void OnSpawn()
		{
			NetId = nameof(OxyAuditSyncer).GetHashCode();
			base.OnSpawn();
			Instance = this;
		}

		public override void OnCleanUp()
		{
			if (Instance == this)
				Instance = null;
			base.OnCleanUp();
		}

		internal void SetEnabled(bool enabled)
		{
			Enabled = enabled;
			ChunksChecked = 0;
			ChunksDifferent = 0;
			_pendingGroups.Clear();
			_findings.Clear();
		}

		private void Update()
		{
			if (!Enabled)
				return;
			if (!isClient || !inSession || GameClient.IsHardSyncInProgress || Game.Instance == null)
			{
				_pendingGroups.Clear();
				_findings.Clear();
				return;
			}

			_checkTimer += Time.unscaledDeltaTime;
			if (_checkTimer < CheckInterval)
				return;
			_checkTimer = 0f;
			CheckNextChunk();
		}

		private void CheckNextChunk()
		{
			using var _ = Profiler.Scope();

			if (_pendingGroups.Count == 0)
			{
				if (Time.unscaledTime - _passStart < MinPassDuration)
					return;
				_passStart = Time.unscaledTime;
				var visible = InterestGroupManager.GetGroupsPlayerIsIn(MultiplayerSession.LocalUserID);
				_findings.KeepGroups(new HashSet<int>(visible));
				foreach (int group in visible)
					_pendingGroups.Enqueue(group);
			}

			while (_pendingGroups.Count > 0)
			{
				int group = _pendingGroups.Dequeue();
				var records = CaptureGroup(group);
				if (records.Count == 0)
					continue;
				ChunksChecked++;
				CallCommand(nameof(CmdCheckStorages), MultiplayerSession.LocalUserID, group, StorageAudit.Hash(records));
				return;
			}
		}

		private static List<StorageAuditRecord> CaptureGroup(int groupId)
		{
			var records = new List<StorageAuditRecord>();
			if (OxySyncManager.Instance == null)
				return records;
			foreach (var behaviour in OxySyncManager.Instance.GetBehavioursInGroup(groupId))
			{
				if (behaviour is NativeSyncBehaviour native && !native.IsDestroyed
					&& native.Native is StorageSyncer syncer && syncer.Storage != null && syncer.NetId != 0)
					records.Add(StorageAudit.Capture(syncer.NetId, syncer.Storage));
			}
			return records;
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdCheckStorages(ulong requesterId, int groupId, ulong clientHash)
		{
			using var _ = Profiler.Scope();
			if (!isServer || GameServerHardSync.IsHardSyncInProgress
				|| !MultiplayerSession.ConnectedPlayers.ContainsKey(requesterId)
				|| groupId == -1 || !InterestGroupManager.IsPlayerInGroup(requesterId, groupId))
				return;

			var records = CaptureGroup(groupId);
			if (records.Count == 0 || StorageAudit.Hash(records) == clientHash)
			{
				CallTargetRpc(requesterId, nameof(TargetChunkMatches), groupId);
				return;
			}
			foreach (var blob in StorageAudit.Encode(records, MaxBlobBytes))
				CallTargetRpc(requesterId, nameof(TargetChunkDiffers), groupId, blob);
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetChunkMatches(int groupId)
		{
			_findings.ClearGroup(groupId);
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetChunkDiffers(int groupId, byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (isServer || !Enabled)
				return;
			if (!StorageAudit.TryDecode(blob, out var hostRecords))
			{
				DebugConsole.LogWarning("[OxyAudit] Ignored malformed storage data");
				return;
			}

			bool different = false;
			foreach (var host in hostRecords)
			{
				// Missing buildings are OxyRecon's job.
				if (!NetworkIdentityRegistry.TryGetComponent<StorageSyncer>(host.NetId, out var syncer) || syncer.Storage == null)
					continue;
				var differences = StorageAudit.Compare(host, StorageAudit.Capture(host.NetId, syncer.Storage));
				different |= differences.Count > 0;
				var confirmed = _findings.Report(host.NetId, groupId, differences, Time.unscaledTime);
				if (confirmed != null)
					DebugConsole.LogWarning($"[OxyAudit] {Describe(confirmed)}");
			}
			if (different)
				ChunksDifferent++;
		}

		internal static string Describe(AuditFinding finding)
		{
			var text = new StringBuilder();
			if (NetworkIdentityRegistry.TryGet(finding.NetId, out var identity) && identity != null)
			{
				Grid.CellToXY(Grid.PosToCell(identity.gameObject), out int x, out int y);
				text.Append($"{identity.gameObject.GetProperName()} at {x},{y}");
			}
			text.Append($" (NetId {finding.NetId}):");
			foreach (var difference in finding.Differences)
			{
				var prefab = Assets.TryGetPrefab(new Tag(difference.ItemHash));
				string item = prefab != null ? prefab.GetProperName() : difference.ItemHash.ToString();
				text.Append($" {item} host {difference.HostMass:0.##} kg, client {difference.ClientMass:0.##} kg;");
			}
			return global::STRINGS.UI.StripLinkFormatting(text.ToString());
		}
	}
}
