using ONI_Together.DebugTools;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Social;
using System;
using System.IO;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.Packets.World
{
	/// <summary>
	/// Host -> clients: spawn a duplicant with the host-assigned NetId and the exact host MinionStartingStats.
	/// </summary>
	public class MinionSpawnPacket : IPacket
	{
		public int NetId;
		public Vector3 Pos;
		public float ArrivalTime;
		public int SkillPoints;
		public ImmigrantOptionEntry EntityData;

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();

			writer.Write(NetId);
			writer.Write(Pos);
			writer.Write(ArrivalTime);
			writer.Write(SkillPoints);
			EntityData.Serialize(writer);
		}

		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();

			NetId = reader.ReadInt32();
			Pos = reader.ReadVector3();
			ArrivalTime = reader.ReadSingle();
			SkillPoints = reader.ReadInt32();
			EntityData = ImmigrantOptionEntry.Deserialize(reader);
		}

		public void OnDispatched()
		{
			using var _ = Profiler.Scope();

			if (MultiplayerSession.IsHost)
				return;

			try
			{
				if (NetId != 0 && NetworkIdentityRegistry.TryGet(NetId, out var existing) && existing != null)
					return;

				var deliverable = EntityData.ToGameDeliverable();
				if (!(deliverable is MinionStartingStats stats))
				{
					DebugConsole.LogWarning($"[MinionSpawnPacket] Could not reconstruct stats for NetId {NetId}");
					return;
				}

				GameObject prefab = Assets.GetPrefab(BaseMinionConfig.GetMinionIDForModel(stats.personality.model));
				if (prefab == null)
				{
					DebugConsole.LogWarning($"[MinionSpawnPacket] Minion prefab not found for {stats.personality.model}");
					return;
				}

				GameObject go = Util.KInstantiate(prefab);
				if (go == null)
					return;

				go.name = prefab.name;
				if (Immigration.Instance != null)
					Immigration.Instance.ApplyDefaultPersonalPriorities(go);
				go.transform.SetLocalPosition(Pos);

				var identity = go.GetNetIdentity();
				if (identity != null)
					identity.NetId = NetId;

				go.SetActive(true);

				var resume = go.GetComponent<MinionResume>();
				if (resume != null)
				{
					for (int i = 0; i < SkillPoints; i++)
						resume.ForceAddSkillPoint();
				}

				stats.Apply(go);

				var minionIdentity = go.GetComponent<MinionIdentity>();
				if (minionIdentity != null)
					minionIdentity.arrivalTime = ArrivalTime;

				go.GetMyWorld()?.SetDupeVisited();

				if (identity?.NetId != NetId)
					identity?.OverrideNetId(NetId);

				DebugConsole.Log($"[MinionSpawnPacket] Spawned '{stats.Name}' (NetId: {NetId}) on client");
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[MinionSpawnPacket] Failed to spawn minion: {ex}");
			}
		}
	}
}
