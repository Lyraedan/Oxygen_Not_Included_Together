using System;
using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

[HarmonyPatch]
public static class KBatchedAnimEventTogglerPatch
{
	[HarmonyPatch(typeof(KBatchedAnimEventToggler), nameof(KBatchedAnimEventToggler.Enable))]
	[HarmonyPrefix]
	private static bool Prefix_Enable(KBatchedAnimEventToggler __instance)
	{
		using var _ = Profiler.Scope();

		return HandleToggle(__instance, true);
	}

	[HarmonyPatch(typeof(KBatchedAnimEventToggler), nameof(KBatchedAnimEventToggler.Disable))]
	[HarmonyPrefix]
	private static bool Prefix_Disable(KBatchedAnimEventToggler __instance)
	{
		using var _ = Profiler.Scope();

		return HandleToggle(__instance, false);
	}

	private static bool HandleToggle(KBatchedAnimEventToggler toggler, bool enable)
	{
		using var _ = Profiler.Scope();

		if (IsSyncedLaserToggler(toggler))
		{
			// Synced workers receive their beam state and target from WorkerToolEffectSyncer.
			// Block the client's local MultitoolController from independently toggling the beam.
			if (MultiplayerSession.InActiveSession && MultiplayerSession.IsClient
				&& !WorkerToolEffectSyncer.IsApplyingSyncedEffect && !AnimStateSyncer.IsApplyingSnapshot)
				return false;

			return true;
		}

		if (MultiplayerSession.InActiveSession && MultiplayerSession.IsClient
			&& !AnimStateSyncer.IsApplyingSnapshot
			&& toggler != null)
		{
			var syncer = toggler.GetComponentInParent<AnimStateSyncer>();
			if (syncer != null && syncer.IsReady)
				return false;
		}

		NotifyHostEffect(toggler, enable);
		return true;
	}

	private static bool IsSyncedLaserToggler(KBatchedAnimEventToggler toggler)
	{
		if (toggler == null
			|| toggler.enableEvent != nameof(GameHashes.LaserOn)
			|| toggler.disableEvent != nameof(GameHashes.LaserOff))
			return false;

		var identity = toggler.GetComponentInParent<NetworkIdentity>();
		return identity != null && identity.TryGetComponent<WorkerToolEffectSyncer>(out _);
	}

	private static void NotifyHostEffect(KBatchedAnimEventToggler toggler, bool enable)
	{
		using var _ = Profiler.Scope();

		if (!MultiplayerSession.IsHost || toggler == null || !toggler.isActiveAndEnabled || toggler.eventSource == null)
			return;

		var identity = toggler.GetComponentInParent<NetworkIdentity>();
		if (identity == null || !identity.TryGetComponent<AnimStateSyncer>(out var syncer) || syncer == null)
			return;

		var handler = toggler.GetComponentInParent<AnimEventHandler>();
		if (handler == null)
			return;

		try
		{
			var context = handler.GetContext();
			if (enable && !context.IsValid)
				return;

			// Disable must still be sent after StandardWorker clears the handler context
			// before stopping the MultitoolController.
			int contextHash = context.IsValid ? context.HashValue : 0;
			syncer.NotifyHostEffectToggle(toggler.enableEvent, toggler.disableEvent, contextHash, enable);
		}
		catch (Exception)
		{
			// Silently ignore - animation context may not be ready yet
		}
	}
}
