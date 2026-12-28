using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using System;
using Shared.Profiling;

namespace ONI_Together.Patches.KleiPatches
{
	// Animation mutation hooks follow KAnimControllerBase.Play/Queue/ClearQueue/Stop/
	// StartQueuedAnim and KBatchedAnimController.TriggerStop (decomp: KAnimControllerBase.cs,
	// KBatchedAnimController.cs). Clients block local writes and apply the host snapshot instead.
	internal class KAnimControllerBase_Patches
	{
		private static bool InInternalStop;

		private static bool CanMutateLocally(KAnimControllerBase instance)
		{
			try
			{
				if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
					return true;
				if (AnimStateSyncer.IsApplyingSnapshot || InInternalStop)
					return true;
				if (instance == null)
					return true;
				return !instance.TryGetComponent<AnimStateSyncer>(out var syncer)
					|| syncer == null
					|| !syncer.IsReady;
			}
			catch (Exception)
			{
				return true;
			}
		}

		private static void NotifyHost(KAnimControllerBase instance)
		{
			try
			{
				if (AnimStateSyncer.IsApplyingSnapshot)
					return;
				AnimStateSyncer.NotifyHostChanged(instance);
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[KAnimControllerBase_Patches.NotifyHost] {ex}");
			}
		}

		[HarmonyPatch(typeof(KAnimControllerBase), nameof(KAnimControllerBase.Play), [typeof(HashedString), typeof(KAnim.PlayMode), typeof(float), typeof(float)])]
		public class KAnimControllerBase_Play_Patch
		{
			public static bool Prefix(KAnimControllerBase __instance)
			{
				using var _ = Profiler.Scope();
				try
				{
					return CanMutateLocally(__instance);
				}
				catch (Exception ex)
				{
					DebugConsole.LogError($"[KAnimControllerBase_Play_Patch.Prefix] {ex}");
					return true;
				}
			}

			public static void Postfix(KAnimControllerBase __instance)
			{
				NotifyHost(__instance);
			}
		}

		[HarmonyPatch(typeof(KAnimControllerBase), nameof(KAnimControllerBase.Play), [typeof(HashedString[]), typeof(KAnim.PlayMode)])]
		public class KAnimControllerBase_PlayRange_Patch
		{
			public static bool Prefix(KAnimControllerBase __instance)
			{
				using var _ = Profiler.Scope();
				try
				{
					return CanMutateLocally(__instance);
				}
				catch (Exception ex)
				{
					DebugConsole.LogError($"[KAnimControllerBase_PlayRange_Patch.Prefix] {ex}");
					return true;
				}
			}

			public static void Postfix(KAnimControllerBase __instance)
			{
				NotifyHost(__instance);
			}
		}

		[HarmonyPatch(typeof(KAnimControllerBase), nameof(KAnimControllerBase.Queue))]
		public class KAnimControllerBase_Queue_Patch
		{
			public static bool Prefix(KAnimControllerBase __instance)
			{
				using var _ = Profiler.Scope();
				try
				{
					return CanMutateLocally(__instance);
				}
				catch (Exception ex)
				{
					DebugConsole.LogError($"[KAnimControllerBase_Queue_Patch.Prefix] {ex}");
					return true;
				}
			}

			public static void Postfix(KAnimControllerBase __instance)
			{
				NotifyHost(__instance);
			}
		}

		[HarmonyPatch(typeof(KAnimControllerBase), nameof(KAnimControllerBase.ClearQueue))]
		public class KAnimControllerBase_ClearQueue_Patch
		{
			public static bool Prefix(KAnimControllerBase __instance)
			{
				return CanMutateLocally(__instance);
			}

			public static void Postfix(KAnimControllerBase __instance)
			{
				NotifyHost(__instance);
			}
		}

		[HarmonyPatch(typeof(KAnimControllerBase), nameof(KAnimControllerBase.Stop))]
		public class KAnimControllerBase_Stop_Patch
		{
			public static bool Prefix(KAnimControllerBase __instance, out bool __state)
			{
				__state = InInternalStop;
				return CanMutateLocally(__instance);
			}

			public static void Postfix(KAnimControllerBase __instance, bool __state)
			{
				InInternalStop = __state;
				NotifyHost(__instance);
			}
		}

		[HarmonyPatch(typeof(KBatchedAnimController), nameof(KBatchedAnimController.TriggerStop))]
		public class KBatchedAnimController_TriggerStop_Patch
		{
			public static bool Prefix()
			{
				InInternalStop = true;
				return true;
			}

			public static void Finalizer()
			{
				InInternalStop = false;
			}
		}

		[HarmonyPatch(typeof(KAnimControllerBase), nameof(KAnimControllerBase.StartQueuedAnim))]
		public class KAnimControllerBase_StartQueuedAnim_Patch
		{
			public static void Postfix(KAnimControllerBase __instance)
			{
				NotifyHost(__instance);
			}
		}

		[HarmonyPatch(typeof(KAnimControllerBase), "set_PlaySpeedMultiplier")]
		public class KAnimControllerBase_SetPlaySpeedMultiplier_Patch
		{
			public static bool Prefix(KAnimControllerBase __instance)
			{
				return CanMutateLocally(__instance);
			}

			public static void Postfix(KAnimControllerBase __instance)
			{
				NotifyHost(__instance);
			}
		}

		[HarmonyPatch(typeof(KAnimControllerBase), "set_PlayMode")]
		public class KAnimControllerBase_SetPlayMode_Patch
		{
			public static bool Prefix(KAnimControllerBase __instance)
			{
				return CanMutateLocally(__instance);
			}

			public static void Postfix(KAnimControllerBase __instance)
			{
				NotifyHost(__instance);
			}
		}

		[HarmonyPatch(typeof(KAnimControllerBase), nameof(KAnimControllerBase.SetSymbolVisiblity))]
		public class KAnimControllerBase_SetSymbolVisiblity_Patch
		{
			public static bool Prefix(KAnimControllerBase __instance)
			{
				return CanMutateLocally(__instance);
			}

			public static void Postfix(KAnimControllerBase __instance)
			{
				NotifyHost(__instance);
			}
		}

		[HarmonyPatch(typeof(KAnimControllerBase), nameof(KAnimControllerBase.BatchSetSymbolsVisiblity))]
		public class KAnimControllerBase_BatchSetSymbolsVisiblity_Patch
		{
			public static bool Prefix(KAnimControllerBase __instance)
			{
				return CanMutateLocally(__instance);
			}

			public static void Postfix(KAnimControllerBase __instance)
			{
				NotifyHost(__instance);
			}
		}

		[HarmonyPatch(typeof(KAnimControllerBase), nameof(KAnimControllerBase.AddAnimOverrides))]
		public class KAnimControllerBase_AddAnimOverrides_Patch
		{
			public static bool Prefix(KAnimControllerBase __instance, KAnimFile kanim_file)
			{
				using var _ = Profiler.Scope();
				try
				{
					if (!CanMutateLocally(__instance))
						return false;
					return kanim_file != null;
				}
				catch (Exception ex)
				{
					DebugConsole.LogError($"[KAnimControllerBase_AddAnimOverrides_Patch.Prefix] {ex}");
					return true;
				}
			}

			public static void Postfix(KAnimControllerBase __instance)
			{
				NotifyHost(__instance);
			}
		}

		[HarmonyPatch(typeof(KAnimControllerBase), nameof(KAnimControllerBase.RemoveAnimOverrides))]
		public class KAnimControllerBase_RemoveAnimOverrides_Patch
		{
			public static bool Prefix(KAnimControllerBase __instance, KAnimFile kanim_file)
			{
				using var _ = Profiler.Scope();
				try
				{
					if (!CanMutateLocally(__instance))
						return false;
					return kanim_file != null;
				}
				catch (Exception ex)
				{
					DebugConsole.LogError($"[KAnimControllerBase_RemoveAnimOverrides_Patch.Prefix] {ex}");
					return true;
				}
			}

			public static void Postfix(KAnimControllerBase __instance)
			{
				NotifyHost(__instance);
			}
		}
	}
}
