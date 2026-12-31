using System.Collections.Generic;
using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// Radbolts in flight. Clients fly copies that hit nothing by themselves, the host says when one hits.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[SyncPriority(200)]
	public class RadboltSyncer : NetworkBehaviour
	{
		public static RadboltSyncer Instance { get; private set; }

		private readonly Dictionary<HighEnergyParticle, int> _sent = new Dictionary<HighEnergyParticle, int>();
		private readonly List<HighEnergyParticle> _gone = new List<HighEnergyParticle>();
		private readonly Dictionary<int, HighEnergyParticle> _copies = new Dictionary<int, HighEnergyParticle>();
		private readonly HashSet<HighEnergyParticle> _isCopy = new HashSet<HighEnergyParticle>();
		private int _nextId;

		public override void OnSpawn()
		{
			NetId = nameof(RadboltSyncer).GetHashCode();
			base.OnSpawn();
			Instance = this;
		}

		public override void OnCleanUp()
		{
			if (Instance == this)
				Instance = null;
			base.OnCleanUp();
		}

		internal bool IsCopy(HighEnergyParticle radbolt) => _isCopy.Contains(radbolt);

		private void Update()
		{
			if (!inSession)
			{
				_sent.Clear();
				_copies.Clear();
				_isCopy.Clear();
				return;
			}
			if (!isServer)
				return;

			// Here and not in OnSpawn, the launchers set payload and direction after that.
			foreach (HighEnergyParticle radbolt in global::Components.HighEnergyParticles)
				if (!_sent.ContainsKey(radbolt))
					Publish(radbolt);

			foreach (var radbolt in _sent.Keys)
				if (radbolt == null)
					_gone.Add(radbolt);
			foreach (var radbolt in _gone)
			{
				CallClientRpc(nameof(RpcRemove), _sent[radbolt]);
				_sent.Remove(radbolt);
			}
			_gone.Clear();
		}

		private void Publish(HighEnergyParticle radbolt)
		{
			_sent[radbolt] = ++_nextId;
			CallClientRpc(nameof(RpcSpawn), _nextId, radbolt.transform.GetPosition(), (int)radbolt.direction, radbolt.payload);
		}

		internal void OnHit(HighEnergyParticle radbolt, HighEnergyParticle.CollisionType type)
		{
			if (!inSession || !isServer)
				return;
			if (!_sent.ContainsKey(radbolt))
				Publish(radbolt);
			CallClientRpc(nameof(RpcHit), _sent[radbolt], radbolt.transform.GetPosition(), (int)type);
		}

		[ClientRpc(InterestGroup = -1, SendMode = (int)PacketSendMode.Reliable)]
		private void RpcSpawn(int id, Vector3 position, int direction, float payload)
		{
			using var _ = Profiler.Scope();
			if (isServer || Game.Instance == null)
				return;
			var go = GameUtil.KInstantiate(Assets.GetPrefab(HighEnergyParticleConfig.ID), position, Grid.SceneLayer.FXFront2);
			var radbolt = go.GetComponent<HighEnergyParticle>();
			_copies[id] = radbolt;
			_isCopy.Add(radbolt);
			radbolt.payload = payload;
			go.SetActive(true);
			radbolt.SetDirection((EightDirection)direction);
		}

		[ClientRpc(InterestGroup = -1, SendMode = (int)PacketSendMode.Reliable)]
		private void RpcHit(int id, Vector3 position, int type)
		{
			using var _ = Profiler.Scope();
			if (!_copies.TryGetValue(id, out var radbolt) || radbolt == null)
				return;
			var collision = (HighEnergyParticle.CollisionType)type;
			radbolt.transform.SetPosition(position);
			// Without a payload the explosion leaves no fallout here.
			if (collision != HighEnergyParticle.CollisionType.PassThrough && collision != HighEnergyParticle.CollisionType.CaptureAndRelease)
				radbolt.payload = 0f;
			radbolt.Collide(collision);
		}

		[ClientRpc(InterestGroup = -1, SendMode = (int)PacketSendMode.Reliable)]
		private void RpcRemove(int id)
		{
			if (!_copies.TryGetValue(id, out var radbolt))
				return;
			_copies.Remove(id);
			_isCopy.Remove(radbolt);
			// An explosion removes itself when it's done.
			if (radbolt != null && radbolt.collision == HighEnergyParticle.CollisionType.None)
				radbolt.DestroyNow();
		}

		internal static void Fly(HighEnergyParticle radbolt, float dt)
		{
			if (radbolt.collision != HighEnergyParticle.CollisionType.None)
				return;
			radbolt.transform.SetPosition(radbolt.transform.GetPosition() + EightDirectionUtil.GetNormal(radbolt.direction) * radbolt.speed * dt);
		}
	}
}
