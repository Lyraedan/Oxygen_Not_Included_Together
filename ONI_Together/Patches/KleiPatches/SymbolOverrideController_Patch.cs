using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using System;
using Shared.Profiling;

namespace ONI_Together.Patches.KleiPatches
{
	internal class SymbolOverrideController_Patch
	{
		private static bool CanMutateLocally(SymbolOverrideController soc)
		{
			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
				return true;
			if (AnimStateSyncer.IsApplyingSnapshot)
				return true;
			if (soc == null)
				return true;
			return !soc.TryGetComponent<AnimStateSyncer>(out var syncer)
				|| syncer == null
				|| !syncer.IsReady;
		}

		private static void NotifyHost(SymbolOverrideController soc)
		{
			if (AnimStateSyncer.IsApplyingSnapshot)
				return;
			AnimStateSyncer.NotifyHostChanged(soc);
		}

		[HarmonyPatch(typeof(SymbolOverrideController), nameof(SymbolOverrideController.AddSymbolOverride))]
		public class SymbolOverrideController_AddSymbolOverride_Patch
		{
			public static bool Prefix(SymbolOverrideController __instance, ref int __result)
			{
				using var _ = Profiler.Scope();
				try
				{
					if (CanMutateLocally(__instance))
						return true;
					__result = -1;
					return false;
				}
				catch (Exception)
				{
					return true;
				}
			}

			public static void Postfix(SymbolOverrideController __instance)
			{
				NotifyHost(__instance);
			}
		}

		[HarmonyPatch(typeof(SymbolOverrideController), nameof(SymbolOverrideController.RemoveSymbolOverride))]
		public class SymbolOverrideController_RemoveSymbolOverride_Patch
		{
			public static bool Prefix(SymbolOverrideController __instance, ref bool __result)
			{
				using var _ = Profiler.Scope();
				try
				{
					if (CanMutateLocally(__instance))
						return true;
					__result = false;
					return false;
				}
				catch (Exception)
				{
					return true;
				}
			}

			public static void Postfix(SymbolOverrideController __instance)
			{
				NotifyHost(__instance);
			}
		}

		[HarmonyPatch(typeof(SymbolOverrideController), nameof(SymbolOverrideController.RemoveAllSymbolOverrides))]
		public class SymbolOverrideController_RemoveAllSymbolOverrides_Patch
		{
			public static bool Prefix(SymbolOverrideController __instance)
			{
				using var _ = Profiler.Scope();
				try
				{
					return CanMutateLocally(__instance);
				}
				catch (Exception)
				{
					return true;
				}
			}

			public static void Postfix(SymbolOverrideController __instance)
			{
				NotifyHost(__instance);
			}
		}
	}
}
