using System.Collections.Generic;
using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// Missiles in flight. They follow their meteor, so the host tells where they are and clients only draw them.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class MissileSyncer : NetworkBehaviour
	{
		private const float SendInterval = 0.1f;
		// Position updates can get lost, and a lost missile shouldn't hang in the sky forever.
		private const float Timeout = 3f;

		private class Copy
		{
			public KBatchedAnimController Controller;
			public Vector3 Target;
			public float LastUpdate;
		}

		public static MissileSyncer Instance { get; private set; }

		private readonly Dictionary<GameObject, int> _flying = new Dictionary<GameObject, int>();
		private readonly Dictionary<int, Copy> _copies = new Dictionary<int, Copy>();
		private readonly List<GameObject> _gone = new List<GameObject>();
		private readonly List<int> _lost = new List<int>();
		private int _nextId;
		private int _lastEnded;
		private float _timer;

		public override void OnSpawn()
		{
			NetId = nameof(MissileSyncer).GetHashCode();
			base.OnSpawn();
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
				_flying.Clear();
				_copies.Clear();
				_lastEnded = 0;
				return;
			}
			if (isServer)
				SendPositions();
			else
				MoveCopies();
		}

		internal void OnLaunched(GameObject missile)
		{
			if (!inSession || !isServer)
				return;
			_flying[missile] = ++_nextId;
			_timer = SendInterval;
		}

		internal void OnExploded(GameObject missile)
		{
			if (!inSession || !isServer || !_flying.TryGetValue(missile, out int id))
				return;
			CallClientRpc(nameof(RpcEnd), id, GetPosition(missile), true);
			_flying.Remove(missile);
		}

		private void SendPositions()
		{
			if (_flying.Count == 0)
				return;
			_timer += Time.deltaTime;
			if (_timer < SendInterval)
				return;
			_timer = 0f;

			using var _ = Profiler.Scope();
			foreach (var entry in _flying)
			{
				// One without a target drops to the ground and is a normal item again.
				if (entry.Key == null || GameComps.Fallers.Has(entry.Key))
					_gone.Add(entry.Key);
				else if (entry.Key.TryGetComponent<KBatchedAnimController>(out var controller))
					CallClientRpc(nameof(RpcMove), entry.Value, entry.Key.PrefabID().GetHashCode(), GetPosition(entry.Key), controller.Rotation);
			}
			foreach (var missile in _gone)
			{
				CallClientRpc(nameof(RpcEnd), _flying[missile], Vector3.zero, false);
				_flying.Remove(missile);
			}
			_gone.Clear();
		}

		private static Vector3 GetPosition(GameObject missile)
			=> missile.transform.GetPosition() + missile.GetComponent<KBatchedAnimController>().Offset;

		[ClientRpc(InterestGroup = -1, SendMode = (int)PacketSendMode.Unreliable)]
		private void RpcMove(int id, int prefabHash, Vector3 position, float rotation)
		{
			using var _ = Profiler.Scope();
			// An update can arrive after the end of its missile.
			if (isServer || Game.Instance == null || (id <= _lastEnded && !_copies.ContainsKey(id)))
				return;
			if (!_copies.TryGetValue(id, out var copy))
			{
				copy = Create(prefabHash, position);
				if (copy == null)
					return;
				_copies[id] = copy;
			}
			copy.Target = position;
			copy.LastUpdate = Time.unscaledTime;
			copy.Controller.Rotation = rotation;
		}

		[ClientRpc(InterestGroup = -1, SendMode = (int)PacketSendMode.Reliable)]
		private void RpcEnd(int id, Vector3 position, bool exploded)
		{
			using var _ = Profiler.Scope();
			if (isServer || Game.Instance == null)
				return;
			_lastEnded = Mathf.Max(_lastEnded, id);
			Remove(id);
			if (!exploded)
				return;
			position.z = Grid.GetLayerZ(Grid.SceneLayer.FXFront2);
			var explosion = FXHelpers.CreateEffect("missile_explosion_kanim", position, null, false, Grid.SceneLayer.FXFront2);
			explosion.destroyOnAnimComplete = true;
			explosion.Play("idle");
		}

		private static Copy Create(int prefabHash, Vector3 position)
		{
			var prefab = Assets.TryGetPrefab(new Tag(prefabHash));
			if (prefab == null || !prefab.TryGetComponent<KBatchedAnimController>(out var original))
				return null;
			var controller = FXHelpers.CreateEffect(original.AnimFiles[0].name, position, null, false, Grid.SceneLayer.BuildingBack);
			controller.destroyOnAnimComplete = false;
			controller.Play(original.initialAnim, KAnim.PlayMode.Loop);
			var smoke = Util.KInstantiate(EffectPrefabs.Instance.MissileSmokeTrailFX, position);
			smoke.transform.SetParent(controller.transform);
			smoke.SetActive(true);
			return new Copy { Controller = controller, Target = position };
		}

		private void MoveCopies()
		{
			foreach (var entry in _copies)
			{
				var copy = entry.Value;
				if (copy.Controller == null || Time.unscaledTime - copy.LastUpdate > Timeout)
				{
					_lost.Add(entry.Key);
					continue;
				}
				var transform = copy.Controller.transform;
				transform.SetPosition(Vector3.Lerp(transform.GetPosition(), copy.Target, Time.deltaTime / SendInterval));
			}
			foreach (int id in _lost)
				Remove(id);
			_lost.Clear();
		}

		private void Remove(int id)
		{
			if (!_copies.TryGetValue(id, out var copy))
				return;
			_copies.Remove(id);
			if (copy.Controller != null)
				Util.KDestroyGameObject(copy.Controller.gameObject);
		}
	}
}
