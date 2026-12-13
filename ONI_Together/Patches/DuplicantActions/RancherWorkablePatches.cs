using HarmonyLib;
using ONI_Together.Networking;
using Shared.Profiling;
using static RancherChore;

namespace ONI_Together.Patches.DuplicantActions
{
	/// <summary>
	/// Prevents client-side NullReferenceExceptions in <see cref="RancherWorkable"/> when
	/// <see cref="StandardWorker.StartWork"/> is replayed from the host.
	/// On clients, <c>RancherWorkable.ranch</c> and <c>ranch.activeRanchable</c> are not
	/// populated by a local <see cref="RancherChore"/>, so vanilla work callbacks crash when
	/// trying to drive the station SMI or complete ranching locally.
	/// Skipping the host-authoritative callbacks on clients lets the worker play ranching
	/// animations and display synced progress bars safely while the host owns the ranching logic.
	/// </summary>
	internal static class RancherWorkablePatches
	{
		[HarmonyPatch(typeof(RancherWorkable), nameof(RancherWorkable.OnStartWork))]
		public static class OnStartWork_Patch
		{
			public static bool Prefix(RancherWorkable __instance)
			{
				using var _ = Profiler.Scope();
				if (MultiplayerSession.InActiveSession && MultiplayerSession.IsClient)
					return false;
				return true;
			}
		}

		[HarmonyPatch(typeof(RancherWorkable), nameof(RancherWorkable.OnWorkTick))]
		public static class OnWorkTick_Patch
		{
			public static bool Prefix(ref bool __result)
			{
				using var _ = Profiler.Scope();
				if (MultiplayerSession.InActiveSession && MultiplayerSession.IsClient)
				{
					// Returning false keeps the worker in the working state until the host sends StopWork.
					__result = false;
					return false;
				}
				return true;
			}
		}

		[HarmonyPatch(typeof(RancherWorkable), nameof(RancherWorkable.OnPendingCompleteWork))]
		public static class OnPendingCompleteWork_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();
				if (MultiplayerSession.InActiveSession && MultiplayerSession.IsClient)
					return false;
				return true;
			}
		}

		[HarmonyPatch(typeof(RancherWorkable), nameof(RancherWorkable.OnAbortWork))]
		public static class OnAbortWork_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();
				if (MultiplayerSession.InActiveSession && MultiplayerSession.IsClient)
					return false;
				return true;
			}
		}
	}
}
