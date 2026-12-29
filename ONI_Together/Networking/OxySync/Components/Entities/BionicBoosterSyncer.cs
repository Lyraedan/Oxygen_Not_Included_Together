using System;
using KSerialization;
using ONI_Together.Networking.Packets.World;
using Shared.Intervals;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// Installed boosters, slot by slot. Installing is a chore, so only the host ever did it
	// and our dumb asses never told anyone.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class BionicBoosterSyncer : NetworkBehaviour, IIntervalTickable
	{
		private const float CheckInterval = 1f;
		private const char Separator = ',';

		[SyncVar(Hook = nameof(OnInstalledChanged), SendMode = (int)PacketSendMode.Reliable)]
		private string _installed = "";

		private BionicUpgradesMonitor.Instance _monitor;

		public override void OnSpawn()
		{
			base.OnSpawn();
			InterestGroup = -1;
		}

		// Random start, so not all bionics check in the same frame.
		[Every(CheckInterval, 0f, CheckInterval)]
		private void CheckOnInterval()
		{
			if (!inSession)
				return;

			using var _ = Profiler.Scope();
			if (!TryGetSlots(out var slots))
				return;
			if (isServer)
				_installed = Read(slots);
			// Also catches a value that came before the slots were ready.
			else if (_installed.Length > 0)
				Apply(slots, _installed);
		}

		private void OnInstalledChanged(string oldValue, string newValue)
		{
			using var _ = Profiler.Scope();
			if (!isServer && TryGetSlots(out var slots))
				Apply(slots, newValue);
		}

		private bool TryGetSlots(out BionicUpgradesMonitor.UpgradeComponentSlot[] slots)
		{
			slots = null;
			_monitor ??= gameObject.GetSMI<BionicUpgradesMonitor.Instance>();
			if (_monitor?.upgradeComponentSlots == null)
				return false;
			slots = _monitor.upgradeComponentSlots;
			return Array.TrueForAll(slots, slot => slot != null && slot.HasSpawned);
		}

		private static string Read(BionicUpgradesMonitor.UpgradeComponentSlot[] slots)
			=> string.Join(Separator.ToString(), Array.ConvertAll(slots, slot => slot.HasUpgradeInstalled ? slot.InstalledUpgradeID.Name : ""));

		private void Apply(BionicUpgradesMonitor.UpgradeComponentSlot[] slots, string installed)
		{
			var ids = installed.Split(Separator);
			if (ids.Length != slots.Length || installed == Read(slots))
				return;

			bool wasApplying = AssignmentPacket.IsApplying;
			AssignmentPacket.IsApplying = true; // the assignments below come from the host
			try
			{
				for (int i = 0; i < slots.Length; i++)
				{
					string current = slots[i].HasUpgradeInstalled ? slots[i].InstalledUpgradeID.Name : "";
					if (current == ids[i])
						continue;
					Remove(slots[i]);
					if (ids[i].Length > 0)
						Install(slots[i], ids[i]);
				}
			}
			finally
			{
				AssignmentPacket.IsApplying = wasApplying;
			}
			_monitor.UpdateBatteryMonitorWattageModifiers();
			Game.Instance.Trigger((int)GameHashes.RolesUpdated, _monitor);
		}

		// The host drops the real booster and sends it as an item, so the copy in here just goes.
		private static void Remove(BionicUpgradesMonitor.UpgradeComponentSlot slot)
		{
			if (!slot.HasUpgradeInstalled || slot.installedUpgradeComponent == null)
				return;
			var booster = slot.installedUpgradeComponent.gameObject;
			slot.InternalUninstall();
			Util.KDestroyGameObject(booster);
		}

		private void Install(BionicUpgradesMonitor.UpgradeComponentSlot slot, string id)
		{
			var prefab = Assets.TryGetPrefab(id);
			if (prefab == null)
				return;
			// The booster that was lying around for this slot is inside the duplicant now.
			var assigned = slot.assignedUpgradeComponent;
			if (assigned != null)
				assigned.Unassign();

			var copy = Util.KInstantiate(prefab, transform.position);
			copy.SetActive(true);
			var instance = slot.GetAssignableSlotInstance();
			var owner = instance.assignables.GetComponent<MinionAssignablesProxy>();
			if (copy.TryGetComponent<BionicUpgradeComponent>(out var booster))
				((Assignable)booster).Assign(owner, instance);
			slot.InternalInstall();
			if (!slot.HasUpgradeInstalled)
				Util.KDestroyGameObject(copy);
		}
	}
}
