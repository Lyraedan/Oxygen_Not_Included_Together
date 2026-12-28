using System;
using System.IO;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Codecs.Entities;
using ONI_Together.Networking.Packets.World;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// What sits in an incubator (egg or hatchling) and what was ordered.
	// Clients delete an egg when the host stores it, so they get their own copy in the incubator here.
	[SkipSaveFileSerialization]
	public class IncubatorSyncer : NetworkBehaviour
	{
		private const float CheckInterval = 0.25f;
		// A hatchling that grew up is removed a moment before the new state arrives.
		private const float SpawnDelay = 1f;
		// Not longer: a dupe that carries the hatchling away hides it too.
		private const float ShowTime = 2f;

		internal struct State
		{
			public int OccupantNetId;
			public int OccupantPrefab;
			public int RequestedTag;
			public bool Ordered;
		}

		[MyCmpGet]
		private EggIncubator _incubator;

		[SyncVar(Hook = nameof(OnStateChanged), SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _blob = Array.Empty<byte>();

		private float _timer;
		private int _missingNetId;
		private float _missingSince;
		private float _storedAt = float.NegativeInfinity;

		public override void OnSpawn()
		{
			base.OnSpawn();
			SyncInterval = 0.1f;
		}

		private void Update()
		{
			if (!inSession || _incubator == null)
				return;
			_timer += Time.unscaledDeltaTime;
			if (_timer < CheckInterval)
				return;
			_timer = 0f;

			if (isServer)
			{
				byte[] next = Encode(ReadState());
				if (!Utils.ByteArraysEqual(next, _blob))
					_blob = next;
			}
			else if (InterestGroupManager.IsPlayerInGroup(MultiplayerSession.LocalUserID, InterestGroup))
			{
				// Again and again, because the packet that deletes the egg may arrive after the state.
				// Out of view the state may be old.
				ApplyState();
			}
		}

		private State ReadState()
		{
			return new State
			{
				OccupantNetId = GetNetId(_incubator.Occupant),
				OccupantPrefab = _incubator.Occupant != null ? _incubator.Occupant.PrefabID().GetHashCode() : 0,
				RequestedTag = _incubator.requestedEntityTag.IsValid ? _incubator.requestedEntityTag.GetHashCode() : 0,
				Ordered = _incubator.fetchChore != null,
			};
		}

		private static int GetNetId(GameObject go)
		{
			return go != null && go.TryGetComponent<NetworkIdentity>(out var identity) ? identity.NetId : 0;
		}

		public void RequestRemove()
		{
			int occupant = GetNetId(_incubator.Occupant);
			if (occupant != 0)
				CallCommand(nameof(CmdRemove), occupant);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRemove(int occupantNetId)
		{
			using var _ = Profiler.Scope();
			// It may have hatched or changed since the click.
			if (isServer && _incubator != null && GetNetId(_incubator.Occupant) == occupantNetId)
				_incubator.OrderRemoveOccupant();
		}

		private void OnStateChanged(byte[] oldValue, byte[] newValue) => ApplyState();

		private void ApplyState()
		{
			using var _ = Profiler.Scope();
			if (isServer || _incubator == null || !_incubator.isSpawned || !TryDecode(_blob, out var state))
				return;

			var local = ReadState();
			if (local.OccupantNetId == state.OccupantNetId && local.RequestedTag == state.RequestedTag && local.Ordered == state.Ordered)
			{
				_missingNetId = 0;
				// Clients hide critters that the host stores, and that packet may arrive after the state.
				if (_incubator.Occupant != null && !_incubator.Occupant.activeSelf && Time.unscaledTime - _storedAt < ShowTime)
					Show(_incubator.Occupant);
				return;
			}

			// Otherwise the patches on the receptacle would send this back to the host.
			BuildingConfigPacket.BeginApplyingPacket();
			try
			{
				if (local.OccupantNetId != state.OccupantNetId)
					ShowOccupant(state);
				ShowOrder(state);
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[IncubatorSyncer] Could not apply the state of {name}: {ex}");
			}
			finally
			{
				BuildingConfigPacket.EndApplyingPacket();
			}
			if (!ReadState().Equals(local))
				RefreshDetails();
		}

		private void ShowOccupant(State state)
		{
			if (state.OccupantNetId == 0)
			{
				// Drops it. If it no longer exists on the host, the entity sync removes it.
				_incubator.ClearOccupant();
				return;
			}

			var old = _incubator.Occupant;
			GameObject occupant;
			if (NetworkIdentityRegistry.TryGet(state.OccupantNetId, out var identity) && identity != null)
			{
				occupant = identity.gameObject;
			}
			else
			{
				if (_missingNetId != state.OccupantNetId)
				{
					_missingNetId = state.OccupantNetId;
					_missingSince = Time.unscaledTime;
				}
				if (Time.unscaledTime - _missingSince < SpawnDelay)
					return;
				_missingNetId = 0;
				occupant = SpawnOccupant(state);
			}
			if (occupant == null)
				return;

			Show(occupant);
			// Drops the old egg, puts the new occupant in and tells the building about it.
			_incubator.StoreBaby(occupant);
			_storedAt = Time.unscaledTime;
			_incubator.storage.allowItemRemoval = !occupant.HasTag(GameTags.Egg);
			_incubator.PositionOccupyingObject();
			_incubator.UpdateActive();
			// Hatched
			if (old != null && old != occupant)
				Util.KDestroyGameObject(old);
		}

		private static void Show(GameObject occupant)
		{
			occupant.SetActive(true);
			if (occupant.TryGetComponent<Baggable>(out var baggable))
				baggable.SetVisible(true);
		}

		private GameObject SpawnOccupant(State state)
		{
			var prefab = Assets.TryGetPrefab(new Tag(state.OccupantPrefab));
			if (prefab == null)
			{
				DebugConsole.LogWarning($"[IncubatorSyncer] No prefab {state.OccupantPrefab} for {name}");
				return null;
			}
			return EntityLifecycleSyncer.SpawnPrefabEntity(new EntityReconRecord
			{
				NetId = state.OccupantNetId,
				PrefabTag = prefab.PrefabID().Name,
				Kind = prefab.HasTag(GameTags.Egg) ? EntityReconKind.Egg : EntityReconKind.Critter,
				Position = transform.GetPosition(),
				DiseaseIdx = byte.MaxValue,
			});
		}

		private void ShowOrder(State state)
		{
			var requested = state.RequestedTag != 0 ? new Tag(state.RequestedTag) : Tag.Invalid;
			if (_incubator.fetchChore != null && (!state.Ordered || _incubator.requestedEntityTag != requested))
				_incubator.CancelActiveRequest();
			_incubator.requestedEntityTag = requested;
			// No dupe works on it here, but the side screen reads the order from it.
			if (state.Ordered && _incubator.fetchChore == null)
				_incubator.CreateFetchChore(requested, Tag.Invalid);
			_incubator.UpdateStatusItem();
		}

		private void RefreshDetails()
		{
			var details = DetailsScreen.Instance;
			if (details != null && details.target == gameObject && details.gameObject.activeInHierarchy && !Utils.IsEditingInputField())
				details.Refresh(gameObject);
		}

		internal static byte[] Encode(State state)
		{
			using var stream = new MemoryStream(13);
			using var writer = new BinaryWriter(stream);
			writer.Write(state.OccupantNetId);
			writer.Write(state.OccupantPrefab);
			writer.Write(state.RequestedTag);
			writer.Write(state.Ordered);
			return stream.ToArray();
		}

		internal static bool TryDecode(byte[] blob, out State state)
		{
			state = default;
			if (blob == null || blob.Length != 13)
				return false;
			using var reader = new BinaryReader(new MemoryStream(blob));
			state.OccupantNetId = reader.ReadInt32();
			state.OccupantPrefab = reader.ReadInt32();
			state.RequestedTag = reader.ReadInt32();
			state.Ordered = reader.ReadBoolean();
			return true;
		}
	}
}
