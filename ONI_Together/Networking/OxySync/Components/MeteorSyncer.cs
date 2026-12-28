using System;
using System.Collections.Generic;
using System.IO;
using KSerialization;
using Klei.AI;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// Meteor showers and the meteors in them. Every client rolled its own ones and smashed its own base with them.
	// How the hell nobody fixed this shit earlier is beyond me, and yes, that includes me.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class MeteorSyncer : NetworkBehaviour
	{
		private const float CheckInterval = 1f;
		private const float RefreshInterval = 10f;

		internal const int Travelling = 0;
		internal const int Snoozing = 1;
		internal const int Bombarding = 2;

		internal struct Shower
		{
			public string EventId;
			public int WorldId;
			public int Phase;
			public float TravelTime, RunTime, BombardTime, SnoozeTime;
		}

		public static MeteorSyncer Instance { get; private set; }

		private static readonly int ShowersHash = nameof(_showers).GetHashCode();

		[SyncVar(SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _showers = Array.Empty<byte>();

		internal bool IsApplying { get; private set; }

		private readonly Dictionary<int, Comet> _copies = new Dictionary<int, Comet>();
		private readonly Dictionary<Comet, int> _sent = new Dictionary<Comet, int>();
		private List<Shower> _last = new List<Shower>();
		private GameplayEventManager _current;
		private byte[] _applied;
		private float _checkTimer, _refreshTimer;
		private int _nextId;

		public override void OnSpawn()
		{
			NetId = nameof(MeteorSyncer).GetHashCode();
			base.OnSpawn();
			SyncInterval = 0.1f;
			Instance = this;
		}

		public override void OnCleanUp()
		{
			if (Instance == this)
				Instance = null;
			base.OnCleanUp();
		}

		private void Update()
		{
			if (!inSession)
			{
				_showers = Array.Empty<byte>();
				_current = null;
				_copies.Clear();
				_sent.Clear();
				return;
			}
			_checkTimer += Time.unscaledDeltaTime;
			_refreshTimer += Time.unscaledDeltaTime;
			if (_checkTimer < CheckInterval)
				return;
			_checkTimer = 0f;

			var manager = GameplayEventManager.Instance;
			if (manager == null || !manager.isSpawned)
				return;
			bool loaded = _current != manager;
			_current = manager;

			if (isServer)
			{
				var showers = Read(manager);
				if (!loaded && SamePhases(showers, _last) && (showers.Count == 0 || _refreshTimer < RefreshInterval))
					return;
				_refreshTimer = 0f;
				_last = showers;
				_showers = Encode(showers);
				return;
			}
			if (loaded)
			{
				_applied = null;
				CallCommand(nameof(CmdRequest));
			}
			if (_showers == _applied)
				return;
			_applied = _showers;
			if (_showers.Length > 0 && TryDecode(_showers, out var remote))
				Apply(manager, remote);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequest()
		{
			if (isServer)
				MarkSyncVarAsDirty(ShowersHash);
		}

		private static List<Shower> Read(GameplayEventManager manager)
		{
			var showers = new List<Shower>();
			foreach (var instance in manager.activeEvents)
			{
				if (!(instance.smi is MeteorShowerEvent.StatesInstance smi))
					continue;
				showers.Add(new Shower
				{
					EventId = smi.gameplayEvent.Id,
					WorldId = instance.worldId,
					Phase = GetPhase(smi),
					TravelTime = smi.clusterTravelDuration,
					RunTime = smi.sm.runTimeRemaining.Get(smi),
					BombardTime = smi.sm.bombardTimeRemaining.Get(smi),
					SnoozeTime = smi.sm.snoozeTimeRemaining.Get(smi),
				});
			}
			return showers;
		}

		private static int GetPhase(MeteorShowerEvent.StatesInstance smi)
		{
			if (smi.IsBombarding)
				return Bombarding;
			return smi.IsInsideState(smi.sm.starMap) ? Travelling : Snoozing;
		}

		private static bool SamePhases(List<Shower> a, List<Shower> b)
		{
			if (a.Count != b.Count)
				return false;
			for (int i = 0; i < a.Count; i++)
				if (a[i].EventId != b[i].EventId || a[i].WorldId != b[i].WorldId || a[i].Phase != b[i].Phase)
					return false;
			return true;
		}

		private void Apply(GameplayEventManager manager, List<Shower> remote)
		{
			using var _ = Profiler.Scope();
			var local = new List<GameplayEventInstance>();
			foreach (var instance in manager.activeEvents)
				if (instance.smi is MeteorShowerEvent.StatesInstance)
					local.Add(instance);

			IsApplying = true;
			try
			{
				foreach (var shower in remote)
				{
					var instance = local.Find(e => e.worldId == shower.WorldId && ((MeteorShowerEvent.StatesInstance)e.smi).gameplayEvent.Id == shower.EventId);
					if (instance != null)
						local.Remove(instance);
					else
						instance = Start(manager, shower);
					if (instance?.smi is MeteorShowerEvent.StatesInstance smi)
						Show(smi, shower);
				}
				foreach (var instance in local)
					manager.RemoveActiveEvent(instance, "The host has no such shower");
			}
			finally
			{
				IsApplying = false;
			}
		}

		private static GameplayEventInstance Start(GameplayEventManager manager, Shower shower)
		{
			var type = Db.Get().GameplayEvents.TryGet(shower.EventId);
			if (type == null || ClusterManager.Instance.GetWorld(shower.WorldId) == null)
				return null;
			return manager.StartNewEvent(type, shower.WorldId, smi => ((MeteorShowerEvent.StatesInstance)smi).clusterTravelDuration = shower.TravelTime);
		}

		private static void Show(MeteorShowerEvent.StatesInstance smi, Shower shower)
		{
			if (GetPhase(smi) != shower.Phase)
			{
				if (shower.Phase == Bombarding)
					smi.GoTo(smi.sm.running.bombarding);
				else if (shower.Phase == Snoozing)
					smi.GoTo(smi.sm.running.snoozing);
				else
					smi.GoTo(smi.sm.starMap);
			}
			// After GoTo, leaving a state rolls new times.
			smi.sm.runTimeRemaining.Set(shower.RunTime, smi);
			smi.sm.bombardTimeRemaining.Set(shower.BombardTime, smi);
			smi.sm.snoozeTimeRemaining.Set(shower.SnoozeTime, smi);
		}

		internal void OnCometSpawned(Comet comet)
		{
			using var _ = Profiler.Scope();
			if (!inSession || !isServer || !comet.TryGetComponent<KBatchedAnimController>(out var anim))
				return;
			_sent[comet] = ++_nextId;
			CallClientRpc(nameof(RpcSpawn), _nextId, comet.PrefabID().GetHashCode(), comet.transform.GetPosition(),
				comet.velocity, comet.offsetPosition, anim.Rotation, anim.FlipX);
		}

		internal void OnCometRemoved(Comet comet)
		{
			if (!_sent.TryGetValue(comet, out int id))
				return;
			_sent.Remove(comet);
			if (inSession && isServer)
				CallClientRpc(nameof(RpcRemove), id, comet.hasExploded, comet.transform.GetPosition());
		}

		[ClientRpc(InterestGroup = -1, SendMode = (int)PacketSendMode.Reliable)]
		private void RpcSpawn(int id, int prefabHash, Vector3 position, Vector2 velocity, Vector3 offset, float rotation, bool flipX)
		{
			using var _ = Profiler.Scope();
			var prefab = isServer || Game.Instance == null ? null : Assets.TryGetPrefab(new Tag(prefabHash));
			if (prefab == null)
				return;
			var go = Util.KInstantiate(prefab, position, Quaternion.identity);
			if (!go.TryGetComponent<Comet>(out var comet))
			{
				Util.KDestroyGameObject(go);
				return;
			}
			MakeHarmless(comet);
			comet.velocity = velocity;
			comet.offsetPosition = offset;
			comet.spawnWithOffset = false;
			if (go.TryGetComponent<KBatchedAnimController>(out var anim))
			{
				anim.Rotation = rotation;
				anim.FlipX = flipX;
			}
			go.SetActive(true);
			_copies[id] = comet;
		}

		// Clients only get the show. Damage, ore, gas and whatever else falls out of it comes from the host.
		private static void MakeHarmless(Comet comet)
		{
			comet.EXHAUST_ELEMENT = SimHashes.Void;
			comet.totalTileDamage = 0f;
			comet.remainingTileDamage = 0f;
			comet.entityDamage = 0;
			comet.addTiles = 0;
			comet.addDiseaseCount = 0;
			comet.explosionOreCount = new Vector2I(0, 0);
			comet.craterPrefabs = null;
			comet.lootOnDestroyedByMissile = null;
		}

		[ClientRpc(InterestGroup = -1, SendMode = (int)PacketSendMode.Reliable)]
		private void RpcRemove(int id, bool exploded, Vector3 position)
		{
			if (!_copies.TryGetValue(id, out var comet))
				return;
			_copies.Remove(id);
			// Usually it hit the ground here a moment ago.
			if (comet == null || comet.hasExploded)
				return;
			if (exploded)
			{
				comet.transform.SetPosition(position);
				comet.Explode();
			}
			else
			{
				Util.KDestroyGameObject(comet.gameObject);
			}
		}

		internal static byte[] Encode(List<Shower> showers)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream);
			writer.Write(showers.Count);
			foreach (var shower in showers)
			{
				writer.Write(shower.EventId);
				writer.Write(shower.WorldId);
				writer.Write(shower.Phase);
				writer.Write(shower.TravelTime);
				writer.Write(shower.RunTime);
				writer.Write(shower.BombardTime);
				writer.Write(shower.SnoozeTime);
			}
			writer.Flush();
			return stream.ToArray();
		}

		internal static bool TryDecode(byte[] blob, out List<Shower> showers)
		{
			showers = new List<Shower>();
			if (blob == null)
				return false;
			try
			{
				using var reader = new BinaryReader(new MemoryStream(blob));
				int count = reader.ReadInt32();
				for (int i = 0; i < count; i++)
					showers.Add(new Shower
					{
						EventId = reader.ReadString(),
						WorldId = reader.ReadInt32(),
						Phase = reader.ReadInt32(),
						TravelTime = reader.ReadSingle(),
						RunTime = reader.ReadSingle(),
						BombardTime = reader.ReadSingle(),
						SnoozeTime = reader.ReadSingle(),
					});
				return true;
			}
			catch (IOException)
			{
				return false;
			}
		}
	}
}
