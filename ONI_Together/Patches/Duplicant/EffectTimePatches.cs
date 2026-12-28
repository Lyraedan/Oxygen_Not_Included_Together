using HarmonyLib;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.Duplicant
{
	[HarmonyPatch(typeof(BaseMinionConfig), nameof(BaseMinionConfig.BaseMinion))]
	public static class EffectTime_BaseMinion_Patch
	{
		public static void Postfix(GameObject __result)
		{
			using var _ = Profiler.Scope();
			__result.AddOrGet<EffectTimeSyncer>();
		}
	}
}
