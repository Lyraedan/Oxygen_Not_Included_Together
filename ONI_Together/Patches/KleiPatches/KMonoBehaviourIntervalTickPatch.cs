using HarmonyLib;
using ONI_Together.Misc;
using Shared.Intervals;

namespace ONI_Together.Patches.KleiPatches
{
    [HarmonyPatch(typeof(KMonoBehaviour), nameof(KMonoBehaviour.Spawn))]
    public static class KMonoBehaviourSpawnIntervalTickPatch
    {
        public static void Postfix(KMonoBehaviour __instance)
        {
            if (__instance is IIntervalTickable tickable)
                IntervalTickScheduler.Register(tickable);
        }
    }

    [HarmonyPatch(typeof(KMonoBehaviour), nameof(KMonoBehaviour.OnDestroy))]
    public static class KMonoBehaviourDestroyIntervalTickPatch
    {
        public static void Prefix(KMonoBehaviour __instance)
        {
            if (__instance is IIntervalTickable tickable)
                IntervalTickScheduler.Unregister(tickable);
        }
    }
}
