using System;
using HarmonyLib;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	internal static class MenuButtonPatches
	{
		// Every button of the user menu goes through here.
		[HarmonyPatch(typeof(UserMenu), nameof(UserMenu.AddButton))]
		public static class UserMenu_AddButton_Patch
		{
			public static void Prefix(GameObject go, KIconButtonMenu.ButtonInfo button)
			{
				using var _ = Profiler.Scope();
				if (!MultiplayerSession.InActiveSession || go == null || button?.onClick == null)
					return;

				var callback = button.onClick;
				int index = MenuButtons.IndexOf(callback.Method);
				if (index < 0)
					return;
				int slot = callback.Target is Component target ? Array.IndexOf(go.GetComponents(target.GetType()), target) : 0;

				button.onClick = () =>
				{
					if (go == null || MenuButtonSyncer.RequestPress(go, index, slot))
						return;
					callback();
					MenuButtonSyncer.Publish(go, index, slot);
				};
			}
		}

		// The rest are changes on the host without a click on the button.
		[HarmonyPatch(typeof(DropAllWorkable), nameof(DropAllWorkable.OnCompleteWork))]
		public static class DropAllWorkable_OnCompleteWork_Patch
		{
			public static void Postfix(DropAllWorkable __instance) =>
				MenuButtonSyncer.Publish(__instance.gameObject, typeof(DropAllWorkable), Array.IndexOf(__instance.GetComponents<DropAllWorkable>(), __instance));
		}

		[HarmonyPatch(typeof(Capturable), nameof(Capturable.MarkForCapture), typeof(bool), typeof(PrioritySetting), typeof(bool))]
		public static class Capturable_MarkForCapture_Patch
		{
			public static void Prefix(Capturable __instance, out bool __state) => __state = __instance.IsMarkedForCapture;

			public static void Postfix(Capturable __instance, bool __state)
			{
				if (__instance.IsMarkedForCapture != __state)
					MenuButtonSyncer.Publish(__instance.gameObject, typeof(Capturable));
			}
		}

		[HarmonyPatch(typeof(FactionAlignment), nameof(FactionAlignment.SetPlayerTargeted))]
		public static class FactionAlignment_SetPlayerTargeted_Patch
		{
			public static void Prefix(FactionAlignment __instance, out bool __state) => __state = __instance.IsPlayerTargeted();

			public static void Postfix(FactionAlignment __instance, bool __state)
			{
				if (__instance.IsPlayerTargeted() != __state)
					MenuButtonSyncer.Publish(__instance.gameObject, typeof(FactionAlignment));
			}
		}

		// Ruins that are no building, and things to carve, aren't covered by the building sync.
		[HarmonyPatch(typeof(Demolishable), nameof(Demolishable.TriggerDestroy))]
		public static class Demolishable_TriggerDestroy_Patch
		{
			public static void Prefix(Demolishable __instance) => RemoveOnClients(__instance);
		}

		[HarmonyPatch(typeof(Carvable), nameof(Carvable.Carve))]
		public static class Carvable_Carve_Patch
		{
			public static void Prefix(Carvable __instance) => RemoveOnClients(__instance);
		}

		private static void RemoveOnClients(Component component)
		{
			if (component != null && MultiplayerSession.IsHostInSession && !component.TryGetComponent<Building>(out _))
				SpawnUtils.BroadcastRemoval(component.gameObject);
		}
	}
}
