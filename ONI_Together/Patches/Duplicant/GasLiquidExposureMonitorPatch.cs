using HarmonyLib;
using ONI_Together.Networking;
using Shared.Profiling;

namespace ONI_Together.Patches.Duplicant
{
	internal class GasLiquidExposureMonitorPatch
	{
		[HarmonyPatch(typeof(GasLiquidExposureMonitor), nameof(GasLiquidExposureMonitor.UpdateExposure))]
		public static class GasLiquidExposureMonitor_UpdateExposure_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				// Clients do not run the exposure simulation. The host owns Minor/MajorIrritation
				// and mirrors the resulting effects through EffectsPatch.
				return !MultiplayerSession.IsClient;
			}
		}
	}
}
