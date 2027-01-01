using ONI_Together.DebugTools;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Patches.Navigation;
using System;
using System.Collections.Generic;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking
{
	public static class NetworkIdentityRegistry
	{
		private static readonly Dictionary<int, NetworkIdentity> identities = new Dictionary<int, NetworkIdentity>();
		private static readonly System.Random rng = new System.Random();

		private static int _lookupFailCount = 0;
		private static float _lastFailLogTime = 0f;

		public static int Count => identities?.Count ?? 0;

		public static int Register(NetworkIdentity entity)
		{
			using var _ = Profiler.Scope();

			int id, attempt = 0;
			do
			{
				id = Guid.NewGuid().GetHashCode() + attempt++;
			} while (identities.ContainsKey(id));

			identities[id] = entity;
			return id;
		}

		/// <summary>
		/// Unregisters a specific identity, leaving a newer identity that has since taken
		/// over the same NetId alone. Destruction can be deferred, so cleanup for a replaced
		/// object must not delete the replacement's registry entry.
		/// </summary>
		public static void Unregister(NetworkIdentity entity)
		{
			using var _ = Profiler.Scope();
			if (entity == null)
				return;
			int netId = entity.NetId;
			if (identities.TryGetValue(netId, out var current) && !ReferenceEquals(current, entity))
				return;
			identities.Remove(netId);
			PlayAnimPacket.ForgetNetId(netId);
			Overlay.NetIdActivityTracker.Instance?.Forget(netId);
		}

		public static void Unregister(int netId)
		{
			using var _ = Profiler.Scope();

			identities.Remove(netId);
			PlayAnimPacket.ForgetNetId(netId);
			Overlay.NetIdActivityTracker.Instance?.Forget(netId);
		}


		public static void RegisterExisting(NetworkIdentity entity, int netId)
		{
			using var _ = Profiler.Scope();

			if (!identities.TryGetValue(netId, out var existing))
			{
				identities[netId] = entity;
				//DebugConsole.Log($"[NetEntityRegistry] Registered existing entity with net id: {netId}");
			}
			else if (existing == null || existing.IsNullOrDestroyed() || existing.gameObject.IsNullOrDestroyed())
			{
				identities[netId] = entity;
			}
		}

		public static void RegisterOverride(NetworkIdentity entity, int netId)
		{
			using var _ = Profiler.Scope();

			if (identities.TryGetValue(netId, out var existing))
			{
				if (ReferenceEquals(existing, entity))
					return;
				DebugConsole.LogWarning($"[NetEntityRegistry] Overwriting existing entity for NetId {netId}");
				identities[netId] = entity;
			}
			else
			{
				identities.Add(netId, entity);
				DebugConsole.Log($"[NetEntityRegistry] Registered overridden NetId {netId} for {entity.name}");
			}
		}
		public static bool Exists(int netId) => identities.ContainsKey(netId);

		internal static void CollectAll(List<NetworkIdentity> result)
		{
			result.Clear();
			foreach (var kvp in identities)
			{
				if (kvp.Value != null && kvp.Value.gameObject != null)
					result.Add(kvp.Value);
			}
		}

		/// <summary>
		/// Re-index every live NetworkIdentity in the scene under the NetId it carries.
		/// NetworkConfig.Stop clears this registry, but the objects of a loaded world stay,
		/// and RegisterIdentity is guarded by IsRegistered, so after a server restart in the
		/// same world the host resolved nothing: Count went from 5318 to 0 in the log and
		/// crept back only with newly spawned objects until the save was reloaded.
		/// Inactive objects are included: items inside storages are inactive and are
		/// addressed by NetId too. Returns the number of entries.
		/// </summary>
		public static int RebuildFromScene()
		{
			using var _ = Profiler.Scope();

			identities.Clear();
			_lookupFailCount = 0;

			int collisions = 0;
			// Sorted by instance id, so two live objects with one id resolve the same way
			// on every rebuild (the older object, which registered first, wins).
			foreach (var identity in UnityEngine.Object.FindObjectsByType<NetworkIdentity>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID))
			{
				if (identity == null || identity.NetId == 0) continue;
				if (identities.ContainsKey(identity.NetId)) { collisions++; continue; }
				identities[identity.NetId] = identity;
			}

			if (collisions > 0)
				DebugConsole.LogWarning($"[NetEntityRegistry] {collisions} objects share a NetId with another live object; the first one found keeps the id");

			return identities.Count;
		}



		[API_Method]
		public static bool TryGetGameObject(int netId, out GameObject gameObject)
		{
			using var _ = Profiler.Scope();

			gameObject = null;
			if (!TryGet(netId, out var identity))
				return false;
			if (identity.IsNullOrDestroyed() || identity.gameObject.IsNullOrDestroyed())
				return false;

			gameObject = identity.gameObject;
			return true;
		}

		public static bool TryGet(int netId, out NetworkIdentity entity)
		{
			using var _ = Profiler.Scope();

			bool found = identities.TryGetValue(netId, out entity);
			if (!found)
			{
				_lookupFailCount++;
				if (_lookupFailCount <= 3 || _lookupFailCount % 500 == 0 || Time.unscaledTime - _lastFailLogTime > 1f)
				{
					_lastFailLogTime = Time.unscaledTime;
					DebugConsole.LogWarning($"[Registry] Lookup failed (#{_lookupFailCount}): NetId {netId} not found. Count: {identities.Count}");
				}
			}
			
			if (entity.IsNullOrDestroyed() || entity.gameObject.IsNullOrDestroyed())
			{
				identities.Remove(netId);
				entity = null;
				return false;
			}
			
			return found;
		}

		[API_Method]
		public static bool TryGetComponent<T>(int netId, out T component)
		{
			using var _ = Profiler.Scope();

			component = default(T);
			if (!TryGet(netId, out var ni))
				return false;
			if(ni.gameObject.IsNullOrDestroyed())
				return false;
			return ni.gameObject.TryGetComponent<T>(out component);
		}
		public static bool TryGetComponent<T>(NetworkIdentity ni, out T component)
		{
			using var _ = Profiler.Scope();

			component = default(T);
			if (ni.IsNullOrDestroyed() || ni.gameObject.IsNullOrDestroyed())
				return false;
			return ni.gameObject.TryGetComponent<T>(out component);
		}

		public static void Clear()
		{
			using var _ = Profiler.Scope();

			identities.Clear();
			_lookupFailCount = 0;
			StorageItemPacket.ClearPending();

			PlayAnimPacket.ClearState();
		}

		public static IEnumerable<NetworkIdentity> AllIdentities => identities.Values;
	}
}
