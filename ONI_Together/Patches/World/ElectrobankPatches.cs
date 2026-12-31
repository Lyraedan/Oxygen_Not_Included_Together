using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
	[HarmonyPatch(typeof(Electrobank), nameof(Electrobank.OnSpawn))]
	public static class Electrobank_OnSpawn_Patch
	{
		public static void Postfix(Electrobank __instance)
		{
			using var _ = Profiler.Scope();
			__instance.gameObject.AddOrGet<ElectrobankSyncer>();
		}
	}

	// Every client rolled its own dice for water damage and blew up its own copy.
	// One explosion per power bank is fucking enough.
	[HarmonyPatch]
	public static class Electrobank_HostOnly_Patch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			yield return AccessTools.Method(typeof(Electrobank), nameof(Electrobank.EvaluateWaterDamage));
			yield return AccessTools.Method(typeof(Electrobank), nameof(Electrobank.Explode));
			yield return AccessTools.Method(typeof(SelfChargingElectrobank), nameof(SelfChargingElectrobank.Explode));
		}

		public static bool Prefix() => !MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient;
	}
}
