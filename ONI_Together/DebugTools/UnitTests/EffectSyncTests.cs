using ONI_Together.Networking;
using ONI_Together.Patches.Duplicant;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class EffectSyncTests
	{
		[UnitTest(name: "Effects: gas exposure simulation is host-only", category: "Effects")]
		public static UnitTestResult GasExposureClientGate()
		{
			bool oldInSession = MultiplayerSession.InActiveSession;
			bool oldIsHost = MultiplayerSession.IsHost;
			try
			{
				MultiplayerSession.InActiveSession = false;
				MultiplayerSession.IsHost = false;
				if (!GasLiquidExposureMonitorPatch.GasLiquidExposureMonitor_UpdateExposure_Patch.Prefix())
					return UnitTestResult.Fail("Gas exposure monitor should run outside a session");

				MultiplayerSession.InActiveSession = true;
				MultiplayerSession.IsHost = true;
				if (!GasLiquidExposureMonitorPatch.GasLiquidExposureMonitor_UpdateExposure_Patch.Prefix())
					return UnitTestResult.Fail("Gas exposure monitor should run on the host");

				MultiplayerSession.IsHost = false;
				if (GasLiquidExposureMonitorPatch.GasLiquidExposureMonitor_UpdateExposure_Patch.Prefix())
					return UnitTestResult.Fail("Gas exposure monitor should not run on clients");

				return UnitTestResult.Pass("Gas exposure simulation is host-only");
			}
			finally
			{
				MultiplayerSession.InActiveSession = oldInSession;
				MultiplayerSession.IsHost = oldIsHost;
			}
		}
	}
}
