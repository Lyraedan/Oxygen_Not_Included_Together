using System;
using ONI_Together.Misc;
using System.Reflection;
using UnityEngine;

namespace ONI_Together.Networking.OxySync
{
	internal sealed class MenuButton
	{
		// The game class that adds the button to the menu.
		public Type Owner;
		// null when the object has no such button, or the button has no on/off state.
		public Func<GameObject, int, bool?> Get;
		public Action<GameObject, int, bool> Set;
		// What a client does to show the host's state.
		public Action<GameObject, int, bool> Show;
	}

	// Buttons of the user menu that a client can press. The host and the clients refer to them by index.
	internal static class MenuButtons
	{
		public static readonly MenuButton[] All =
		{
			Toggle<DropAllWorkable>(c => c.Chore != null, (c, on) => c.DropAll()),
			Toggle<Repairable>(c => c.smi != null && c.smi.GetCurrentState() != c.smi.sm.forbidden, (c, on) =>
			{
				if (on)
					c.AllowRepair();
				else
					c.CancelRepair();
			}),
			Toggle<ManualDeliveryKG>(c => c.paused, (c, on) =>
			{
				if (on)
					c.OnPause();
				else
					c.OnResume();
			}),
			Toggle<AutoDisinfectable>(c => c.enableAutoDisinfect, (c, on) =>
			{
				if (on)
					c.EnableAutoDisinfect();
				else
					c.DisableAutoDisinfect();
			}),
			Toggle<Dumpable>(c => c.isMarkedForDumping, (c, on) => c.ToggleDumping()),
			Toggle<Demolishable>(c => c.chore != null, (c, on) => c.OnDemolish()),
			Toggle<Carvable>(c => c.chore != null, (c, on) =>
			{
				if (on)
					c.OnClickCarve();
				else
					c.OnClickCancelCarve();
			}),
			Toggle<Tinkerable>(c => c.userMenuAllowed, (c, on) => c.OnClickToggleTinker()),
			Toggle<Capturable>(c => c.IsMarkedForCapture, (c, on) => c.MarkForCapture(on)),
			Toggle<FactionAlignment>(c => c.IsPlayerTargeted(), (c, on) => c.SetPlayerTargeted(on)),
			Toggle<ComplexFabricator>(c => c.ForbidMutantSeeds, (c, on) => c.ForbidMutantSeeds = on),
			Toggle<TravelTubeEntrance>(c => c.deliverAndUseWax, (c, on) => c.SetWaxUse(on), (c, on) =>
			{
				// SetWaxUse also drops the stored wax, that is up to the host.
				c.deliverAndUseWax = on;
				c.smi.RefreshUIButton();
				c.RefreshStatusItem();
			}),
			SmiToggle<HiveHarvestMonitor, HiveHarvestMonitor.Instance>(s => s.sm.shouldHarvest.Get(s), (s, on) => s.sm.shouldHarvest.Set(on, s)),
			SmiToggle<FishFeeder, FishFeeder.Instance>(s => s.ForbidMutantSeeds, (s, on) => s.ForbidMutantSeeds = on),
			SmiToggle<SpiceGrinder, SpiceGrinder.StatesInstance>(s => s.AllowMutantSeeds, (s, on) => s.AllowMutantSeeds = on),
			Press<Compostable>(ToggleCompost),
			// Not OnCancel, that one also closes the details screen of the host.
			Press<Moppable>(c =>
			{
				SpawnUtils.BroadcastRemoval(c.gameObject);
				c.gameObject.Trigger((int)GameHashes.Cancel);
			}),
			Press<SubstanceChunk>(c => c.OnRelease()),
			Press<Toilet>(c =>
			{
				if (c.smi.GetCurrentState() != c.smi.sm.full && c.smi.IsSoiled && c.smi.cleanChore == null)
					c.smi.GoTo(c.smi.sm.earlyclean);
			}),
			Press<Desalinator>(c =>
			{
				if (c.smi.GetCurrentState() != c.smi.sm.full && c.smi.HasSalt && c.smi.emptyChore == null)
					c.smi.GoTo(c.smi.sm.earlyEmpty);
			}),
		};

		// The callback is a method of the owner or a lambda in a class nested in it.
		public static int IndexOf(MethodInfo callback)
		{
			for (var type = callback?.DeclaringType; type != null; type = type.DeclaringType)
			{
				int index = Array.FindIndex(All, button => button.Owner == type);
				if (index >= 0)
					return index;
			}
			return -1;
		}

		private static MenuButton Toggle<T>(Func<T, bool> get, Action<T, bool> set, Action<T, bool> show = null) where T : Component
		{
			show ??= set;
			return new MenuButton
			{
				Owner = typeof(T),
				Get = (go, slot) => Find<T>(go, slot) is T c ? get(c) : (bool?)null,
				Set = (go, slot, on) => { if (Find<T>(go, slot) is T c) set(c, on); },
				Show = (go, slot, on) => { if (Find<T>(go, slot) is T c) show(c, on); },
			};
		}

		private static MenuButton SmiToggle<TOwner, T>(Func<T, bool> get, Action<T, bool> set) where T : StateMachine.Instance
		{
			return new MenuButton
			{
				Owner = typeof(TOwner),
				Get = (go, slot) => go.GetSMI<T>() is T smi ? get(smi) : (bool?)null,
				Set = (go, slot, on) => { if (go.GetSMI<T>() is T smi) set(smi, on); },
				Show = (go, slot, on) => { if (go.GetSMI<T>() is T smi) set(smi, on); },
			};
		}

		private static MenuButton Press<T>(Action<T> press) where T : Component
		{
			return new MenuButton
			{
				Owner = typeof(T),
				Get = (go, slot) => null,
				Set = (go, slot, on) =>
				{
					if (go.TryGetComponent<T>(out var c))
						press(c);
				},
			};
		}

		// Some buildings have more than one of the same component, for example two deliveries.
		private static T Find<T>(GameObject go, int slot) where T : Component
		{
			var components = go.GetComponents<T>();
			return slot >= 0 && slot < components.Length ? components[slot] : null;
		}

		// The game selects the new item afterwards. Keep what the host has selected.
		private static void ToggleCompost(Compostable compostable)
		{
			var tool = SelectTool.Instance;
			var selected = tool.selected;
			bool hostLooksAtIt = selected != null && selected.gameObject == compostable.gameObject;
			compostable.OnToggleCompost();
			if (!hostLooksAtIt)
				tool.delayedNextSelection = selected;
		}
	}
}
