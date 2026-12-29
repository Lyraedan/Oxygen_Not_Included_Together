using System;
using System.Collections.Generic;
using System.Text;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.World;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// What a duplicant is wearing. Getting dressed is an errand, and those only run on the host.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class EquipmentSyncer : NetworkBehaviour
	{
		private const float CheckInterval = 1f;
		private const float HeartbeatInterval = 10f;
		// Suit lockers (SuitLockerEquipPacket) and unassigning have their own sync, that one goes first.
		private const float GraceTime = 3f;
		private const char ItemSeparator = '\n';
		private const char FieldSeparator = '|';
		private const char BalloonSeparator = ',';

		private static readonly int WornHash = nameof(_worn).GetHashCode();

		private struct Worn
		{
			public int NetId;
			public string Prefab;
			public string Look;
		}

		[MyCmpGet]
		private MinionIdentity _minion;

		// slot|NetId|prefab|look, one line per item
		[SyncVar(Hook = nameof(OnWornChanged), SendMode = (int)PacketSendMode.Reliable)]
		private string _worn = "";

		private readonly Dictionary<string, Worn> _wanted = new Dictionary<string, Worn>();
		private readonly Dictionary<string, float> _wrongFor = new Dictionary<string, float>();
		private bool _hasHostState;
		private int _hostHash;
		private float _timer;
		private float _heartbeatTimer;

		public override void OnSpawn()
		{
			base.OnSpawn();
			InterestGroup = -1;
			// "" could be the real state, so start with something the host never sends.
			_worn = null;
		}

		private void Update()
		{
			if (!inSession || _minion == null)
				return;
			_timer += Time.unscaledDeltaTime;
			if (_timer < CheckInterval)
				return;
			float elapsed = _timer;
			_timer = 0f;

			using var _ = Profiler.Scope();
			var equipment = GetEquipment();
			if (equipment == null)
				return;
			if (isServer)
				UpdateHost(equipment, elapsed);
			else if (_hasHostState)
				UpdateClient(equipment, elapsed);
		}

		private Equipment GetEquipment()
		{
			var proxy = _minion.assignableProxy != null ? _minion.assignableProxy.Get() : null;
			return proxy != null ? proxy.GetComponent<Equipment>() : null;
		}

		private static Equippable GetWorn(AssignableSlotInstance slot)
		{
			return slot.assignable is Equippable item && item != null && item.isEquipped ? item : null;
		}

		private void UpdateHost(Equipment equipment, float elapsed)
		{
			int hash = 17;
			foreach (var slot in equipment.Slots)
			{
				var item = GetWorn(slot);
				if (item != null)
					hash = hash * 31 + item.gameObject.GetInstanceID();
			}
			if (_worn == null || hash != _hostHash)
			{
				_hostHash = hash;
				_worn = Write(equipment);
			}

			// For players who were loading when it changed.
			_heartbeatTimer += elapsed;
			if (_heartbeatTimer < HeartbeatInterval)
				return;
			_heartbeatTimer = 0f;
			MarkSyncVarAsDirty(WornHash);
		}

		private static string Write(Equipment equipment)
		{
			var text = new StringBuilder();
			foreach (var slot in equipment.Slots)
			{
				var item = GetWorn(slot);
				if (item == null)
					continue;
				int netId = item.TryGetComponent<NetworkIdentity>(out var identity) ? identity.NetId : 0;
				text.Append(slot.slot.Id).Append(FieldSeparator).Append(netId).Append(FieldSeparator)
					.Append(item.PrefabID().Name).Append(FieldSeparator).Append(GetLook(item)).Append(ItemSeparator);
			}
			return text.ToString();
		}

		private static string GetLook(Equippable item)
		{
			if (item.TryGetComponent<EquippableBalloon>(out var balloon))
				return balloon.smi.facadeAnim + BalloonSeparator + balloon.smi.symbolID;
			return item.TryGetComponent<EquippableFacade>(out var facade) ? facade.FacadeID : "";
		}

		private void OnWornChanged(string oldValue, string newValue)
		{
			if (isServer || newValue == null)
				return;
			_hasHostState = true;
			_wanted.Clear();
			foreach (var line in newValue.Split(new[] { ItemSeparator }, StringSplitOptions.RemoveEmptyEntries))
			{
				var fields = line.Split(FieldSeparator);
				if (fields.Length == 4 && int.TryParse(fields[1], out int netId))
					_wanted[fields[0]] = new Worn { NetId = netId, Prefab = fields[2], Look = fields[3] };
			}
		}

		private void UpdateClient(Equipment equipment, float elapsed)
		{
			for (int i = 0; i < equipment.Slots.Count; i++)
			{
				var slot = equipment.Slots[i];
				string id = slot.slot.Id;
				var item = GetWorn(slot);
				bool wanted = _wanted.TryGetValue(id, out var worn);
				if (wanted ? item != null && item.PrefabID().Name == worn.Prefab : item == null)
				{
					_wrongFor.Remove(id);
					continue;
				}

				_wrongFor.TryGetValue(id, out float time);
				_wrongFor[id] = time += elapsed;
				if (time < GraceTime)
					continue;
				_wrongFor.Remove(id);
				Change(equipment, item, wanted ? worn : (Worn?)null);
			}
		}

		private void Change(Equipment equipment, Equippable old, Worn? worn)
		{
			// Its patches would send every step of this back to the host.
			bool wasApplying = AssignmentPacket.IsApplying;
			AssignmentPacket.IsApplying = true;
			try
			{
				if (old != null)
					old.Unassign(); // drops it, the ground item sync knows if it is really there
				if (!(worn is Worn next))
					return;

				var item = NetworkIdentityRegistry.TryGetComponent<Equippable>(next.NetId, out var existing) && existing != null && !existing.isEquipped
					? existing
					: Create(next);
				if (item == null)
					return;
				item.Assign(equipment.GetComponent<MinionAssignablesProxy>());
				if (!item.isEquipped)
					equipment.Equip(item);
			}
			catch (Exception ex)
			{
				DebugConsole.LogWarning($"[EquipmentSyncer] Could not change the equipment of {name}: {ex}");
			}
			finally
			{
				AssignmentPacket.IsApplying = wasApplying;
			}
		}

		private Equippable Create(Worn worn)
		{
			var prefab = Assets.GetPrefab(worn.Prefab);
			if (prefab == null || !prefab.TryGetComponent<Equippable>(out _))
				return null;

			bool wasReconciling = GroundItemLifecycleSyncer.IsApplyingReconciliation;
			GroundItemLifecycleSyncer.IsApplyingReconciliation = true;
			try
			{
				var go = Util.KInstantiate(prefab, transform.GetPosition());
				if (worn.NetId != 0)
					go.AddOrGet<NetworkIdentity>().NetId = worn.NetId;
				go.SetActive(true);
				if (worn.NetId != 0)
					go.GetComponent<NetworkIdentity>().OverrideNetId(worn.NetId);

				var item = go.GetComponent<Equippable>();
				ApplyLook(item, worn.Look);
				return item;
			}
			finally
			{
				GroundItemLifecycleSyncer.IsApplyingReconciliation = wasReconciling;
			}
		}

		// Can come from a DLC or a mod that this player doesn't have. Then it keeps the normal look.
		private static void ApplyLook(Equippable item, string look)
		{
			if (string.IsNullOrEmpty(look))
				return;
			if (item.TryGetComponent<EquippableBalloon>(out var balloon))
			{
				var parts = look.Split(BalloonSeparator);
				if (parts.Length != 2 || !Assets.TryGetAnim(parts[0], out _))
					return;
				balloon.smi.facadeAnim = parts[0];
				balloon.smi.symbolID = parts[1];
			}
			else if (Db.GetEquippableFacades().TryGet(look) != null)
			{
				EquippableFacade.AddFacadeToEquippable(item, look);
			}
		}
	}
}
