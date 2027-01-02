using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;
using Shared.Profiling;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using UnityEngine;

namespace ONI_Together.Networking.Orders
{
	internal struct PlanningStatusKey : IEquatable<PlanningStatusKey>
	{
		public int InstanceId;
		public string StatusId;

		public bool Equals(PlanningStatusKey other) => InstanceId == other.InstanceId && StatusId == other.StatusId;
		public override bool Equals(object obj) => obj is PlanningStatusKey other && Equals(other);
		public override int GetHashCode() => (InstanceId * 397) ^ (StatusId != null ? StatusId.GetHashCode() : 0);
	}

	[SerializationConfig(MemberSerialization.OptIn)]
	public sealed class PlanningStatusOwnerSave : KMonoBehaviour
	{
		[SerializationConfig(MemberSerialization.OptIn)]
		public sealed class SavedEntry
		{
			[Serialize] public int InstanceId;
			[Serialize] public string StatusId = string.Empty;
			[Serialize] public int OwnerIdLow;
			[Serialize] public int OwnerIdHigh;
			[Serialize] public Color SavedColor = Color.white;
		}

		[Serialize]
		public List<SavedEntry> Entries = new List<SavedEntry>();

		[OnSerializing]
		private void OnSerializing()
		{
			Entries = PlanningStatusOwners.ExportSavedEntries();
		}

		public override void OnSpawn()
		{
			base.OnSpawn();
			PlanningStatusOwners.LoadSavedEntries(Entries);
		}
	}

	public sealed class PlanningStatusOwnerPacket : IPacket, IBulkablePacket
	{
		public int MaxPackSize => 64;
		public uint IntervalMs => 100;
		public int TargetNetId;
		public int TargetInstanceId;
		public string StatusId = string.Empty;
		public ulong OwnerId;
		public Color OwnerColor = Color.white;

		public void Serialize(BinaryWriter writer)
		{
			writer.Write(TargetNetId);
			writer.Write(TargetInstanceId);
			writer.Write(StatusId ?? string.Empty);
			writer.Write(OwnerId);
			writer.Write(OwnerColor);
		}

		public void Deserialize(BinaryReader reader)
		{
			TargetNetId = reader.ReadInt32();
			TargetInstanceId = reader.ReadInt32();
			StatusId = reader.ReadString();
			OwnerId = reader.ReadUInt64();
			OwnerColor = reader.ReadColor();
		}

		public void OnDispatched()
		{
			using var _ = Profiler.Scope();
			if (string.IsNullOrEmpty(StatusId) || OwnerId == 0)
				return;

			PlanningStatusOwners.ApplyRemote(TargetNetId, TargetInstanceId, StatusId, OwnerId, OwnerColor);
		}
	}

	internal static class PlanningStatusOwners
	{
		private struct OwnerEntry
		{
			public ulong OwnerId;
			public Color SavedColor;
		}

		private static readonly HashSet<string> OrderStatusIds = new HashSet<string>
		{
			"PendingClear",
			"PendingClearNoStorage",
			"OrderAttack",
			"OrderCapture",
			"MarkedForDisinfection",
			"PendingHarvest",
			"PendingUproot",
			"MarkedForMove",
			"MoveStorageUnreachable",
			"PendingDeconstruction",
			"PendingDemolition",
			"EmptyLiquidConduit",
			"EmptyGasConduit",
		};

		private static readonly Dictionary<PlanningStatusKey, OwnerEntry> Entries =
			new Dictionary<PlanningStatusKey, OwnerEntry>();

		public static string CanonicalStatusId(string statusId)
		{
			if (string.IsNullOrEmpty(statusId))
				return string.Empty;
			if (statusId.StartsWith("ONIT_Sync_", StringComparison.Ordinal))
				statusId = statusId.Substring("ONIT_Sync_".Length);
			if (statusId == "PendingClearNoStorage")
				return "PendingClear";
			if (statusId == "MoveStorageUnreachable")
				return "MarkedForMove";
			return statusId;
		}

		public static bool IsOrderStatus(string statusId) => OrderStatusIds.Contains(CanonicalStatusId(statusId));

		private static bool TryGetInstanceId(GameObject go, out int instanceId)
		{
			instanceId = 0;
			if (go == null)
				return false;
			var kpid = go.GetComponent<KPrefabID>();
			if (kpid == null || kpid.InstanceID == -1)
				return false;
			instanceId = kpid.InstanceID;
			return true;
		}

		public static void TryRecordFromContext(StatusItemGroup group, StatusItem item)
		{
			if (group == null || item == null || !IsOrderStatus(item.Id))
				return;
			string canonicalStatusId = CanonicalStatusId(item.Id);
			bool hasContext = PlanningOrderOwnership.TryGetPlacementOwner(out ulong ownerId, out Color color);
#if DEBUG
			DebugConsole.Log($"[StatusOwner] Record {item.Id} on {group.gameObject?.name} hasContext={hasContext} owner={ownerId} color={color} isHost={MultiplayerSession.IsHost}");
#endif
			if (!hasContext)
				return;
			if (!TryGetInstanceId(group.gameObject, out int instanceId))
				return;

			color = PlanningOrderOwnership.SanitizeColor(color);
			Entries[new PlanningStatusKey { InstanceId = instanceId, StatusId = canonicalStatusId }] = new OwnerEntry
			{
				OwnerId = ownerId,
				SavedColor = color,
			};

			int netId = 0;
			var identity = group.gameObject.GetComponent<NetworkIdentity>();
			if (identity != null)
				netId = identity.NetId;

			// Host keeps the registry and distributes ownership with the normal status-item sync.
			if (MultiplayerSession.InActiveSession && !MultiplayerSession.IsHost)
			{
				PacketSender.SendToHost(new PlanningStatusOwnerPacket
				{
					TargetNetId = netId,
					TargetInstanceId = instanceId,
					StatusId = canonicalStatusId,
					OwnerId = ownerId,
					OwnerColor = color,
				});
			}
		}

		public static void ApplyRemote(int targetNetId, int targetInstanceId, string statusId, ulong ownerId, Color color)
		{
			statusId = CanonicalStatusId(statusId);
			GameObject go = null;
			if (targetNetId != 0 && NetworkIdentityRegistry.TryGet(targetNetId, out var identity) && identity != null)
				go = identity.gameObject;
			if (go == null && targetInstanceId != 0)
			{
				var kpid = KPrefabIDTracker.Get().GetInstance(targetInstanceId);
				if (kpid != null)
					go = kpid.gameObject;
			}

#if DEBUG
			DebugConsole.Log($"[StatusOwner] Remote {statusId} net={targetNetId} inst={targetInstanceId} -> {go?.name} owner={ownerId}");
#endif
			if (go == null || !TryGetInstanceId(go, out int localInstanceId))
				return;

			Entries[new PlanningStatusKey { InstanceId = localInstanceId, StatusId = statusId }] = new OwnerEntry
			{
				OwnerId = ownerId,
				SavedColor = PlanningOrderOwnership.SanitizeColor(color),
			};

			RefreshRenderer(go, statusId);
		}

		public static bool TryGetSavedEntry(GameObject go, string statusId, out ulong ownerId, out Color color)
		{
			ownerId = 0;
			color = Color.white;
			if (!TryGetInstanceId(go, out int instanceId))
				return false;
			var key = new PlanningStatusKey { InstanceId = instanceId, StatusId = CanonicalStatusId(statusId) };
			if (!Entries.TryGetValue(key, out var entry))
				return false;
			ownerId = entry.OwnerId;
			color = entry.SavedColor;
			return true;
		}

		public static void ApplyAuthoritative(GameObject go, string statusId, bool hasOwner, ulong ownerId, Color color)
		{
			if (!IsOrderStatus(statusId) || !TryGetInstanceId(go, out int instanceId))
				return;
			var key = new PlanningStatusKey { InstanceId = instanceId, StatusId = CanonicalStatusId(statusId) };
			bool existed = Entries.TryGetValue(key, out var existing);
#if DEBUG
			DebugConsole.Log($"[StatusOwner] Authoritative {statusId} on {go?.name} hasOwner={hasOwner} owner={ownerId} existed={existed}");
#endif
			bool wantedOwner = hasOwner && ownerId != 0;
			Color sanitized = PlanningOrderOwnership.SanitizeColor(color);
			if (!wantedOwner)
			{
				if (!existed)
					return;
				Entries.Remove(key);
			}
			else
			{
				if (existed && existing.OwnerId == ownerId && existing.SavedColor == sanitized)
					return;
				Entries[key] = new OwnerEntry { OwnerId = ownerId, SavedColor = sanitized };
			}
			RefreshRenderer(go, statusId);
		}

		public static bool TryGetVisual(Transform transform, string statusId, out Color color)
		{
			color = Color.white;
			if (!PlanningOrderOwnership.PlayerTintsEnabled)
				return false;
			if (transform == null || !TryGetInstanceId(transform.gameObject, out int instanceId))
				return false;
			var key = new PlanningStatusKey { InstanceId = instanceId, StatusId = CanonicalStatusId(statusId) };
			if (!Entries.TryGetValue(key, out var entry))
				return false;
			if (!PlanningOrderOwnership.TryGetLiveColor(entry.OwnerId, out color))
				color = entry.SavedColor;
			color = PlanningOrderOwnership.GetVisualTint(color);
			return true;
		}

		public static void RefreshRenderer(GameObject go, string statusId)
		{
			if (go == null || Game.Instance == null)
				return;
			Game.Instance.statusItemRenderer?.MarkAllDirty();
		}

		public static void RefreshAllRendererEntries()
		{
			if (Game.Instance != null)
				Game.Instance.statusItemRenderer?.MarkAllDirty();
		}

		public static void RefreshAllLoaded()
		{
			if (Entries.Count == 0 || KPrefabIDTracker.Get() == null)
				return;
			var keys = new List<PlanningStatusKey>(Entries.Keys);
			for (int i = 0; i < keys.Count; i++)
			{
				var kpid = KPrefabIDTracker.Get().GetInstance(keys[i].InstanceId);
				if (kpid != null && kpid.gameObject != null)
					RefreshRenderer(kpid.gameObject, keys[i].StatusId);
			}
		}

		public static List<PlanningStatusOwnerSave.SavedEntry> ExportSavedEntries()
		{
			var result = new List<PlanningStatusOwnerSave.SavedEntry>(Entries.Count);
			foreach (var kvp in Entries)
			{
				ulong id = kvp.Value.OwnerId;
				result.Add(new PlanningStatusOwnerSave.SavedEntry
				{
					InstanceId = kvp.Key.InstanceId,
					StatusId = kvp.Key.StatusId,
					OwnerIdLow = unchecked((int)(uint)id),
					OwnerIdHigh = unchecked((int)(uint)(id >> 32)),
					SavedColor = kvp.Value.SavedColor,
				});
			}
			return result;
		}

		public static void LoadSavedEntries(List<PlanningStatusOwnerSave.SavedEntry> saved)
		{
			Entries.Clear();
			if (saved == null)
				return;
			for (int i = 0; i < saved.Count; i++)
			{
				var entry = saved[i];
				if (entry == null || string.IsNullOrEmpty(entry.StatusId))
					continue;
				ulong id = ((ulong)(uint)entry.OwnerIdHigh << 32) | (uint)entry.OwnerIdLow;
				Entries[new PlanningStatusKey { InstanceId = entry.InstanceId, StatusId = entry.StatusId }] = new OwnerEntry
				{
					OwnerId = id,
					SavedColor = entry.SavedColor,
				};
			}
		}
	}
}
