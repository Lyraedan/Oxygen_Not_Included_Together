using HarmonyLib;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.DuplicantActions
{
	internal class MultitoolControllerPatches
	{
		private static WorkerToolEffectSyncer GetSyncer(MultitoolController.Instance smi)
		{
			return smi != null ? smi.GetComponent<WorkerToolEffectSyncer>() : null;
		}

		[HarmonyPatch(typeof(MultitoolController.Instance), nameof(MultitoolController.Instance.CreateHitEffect))]
		public static class CreateHitEffect_Patch
		{
			public static void Postfix(MultitoolController.Instance __instance)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.IsHostInSession)
					return;

				var syncer = GetSyncer(__instance);
				if (syncer == null)
					return;

				if (__instance.workable == null)
				{
					syncer.PublishInactive();
					return;
				}

				var handler = __instance.GetComponent<AnimEventHandler>();
				if (handler == null)
				{
					syncer.PublishInactive();
					return;
				}

				var context = handler.GetContext();
				if (!context.IsValid)
				{
					syncer.PublishInactive();
					return;
				}

				syncer.PublishActive(context, __instance.workable.GetTargetPoint());
			}
		}

		[HarmonyPatch(typeof(MultitoolController.Instance), nameof(MultitoolController.Instance.UpdateHitEffectTarget))]
		public static class UpdateHitEffectTarget_Patch
		{
			public static void Postfix(MultitoolController.Instance __instance)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.IsHostInSession)
					return;

				var syncer = GetSyncer(__instance);
				if (syncer == null || __instance.workable == null)
					return;

				syncer.PublishTarget(__instance.workable.GetTargetPoint());
			}
		}

		[HarmonyPatch(typeof(MultitoolController.Instance), nameof(MultitoolController.Instance.DestroyHitEffect))]
		public static class DestroyHitEffect_Patch
		{
			public static void Postfix(MultitoolController.Instance __instance)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.IsHostInSession)
					return;

				GetSyncer(__instance)?.PublishInactive();
			}
		}
	}
}
