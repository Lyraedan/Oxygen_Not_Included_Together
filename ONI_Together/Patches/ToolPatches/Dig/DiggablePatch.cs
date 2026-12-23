using HarmonyLib;

namespace ONI_Together.Patches.ToolPatches.Dig
{
	[HarmonyPatch(typeof(Diggable), nameof(Diggable.GetConversationTopic))]
	public static class Diggable_GetConversationTopic_Patch
	{
		public static bool Prefix(Diggable __instance, ref string __result)
		{
			if (__instance.originalDigElement != null)
				return true;

			__result = null;
			return false;
		}
	}
}
