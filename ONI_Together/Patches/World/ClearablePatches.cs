using HarmonyLib;

namespace ONI_Together.Patches.World
{
	public static class ClearablePatches
	{
		/// <summary>
		/// Kept for callers that mutate piles while suppressing legacy per-item clear packets.
		/// Planning order state is captured from component state by PlanningOrderSyncer.
		/// </summary>
		internal static int SuppressItemPackets;

		[HarmonyPatch(typeof(Clearable), nameof(Clearable.OnAbsorb))]
		public static class ClearableOnAbsorbPatch
		{
			public static void Prefix()
			{
				SuppressItemPackets++;
			}

			public static void Finalizer()
			{
				SuppressItemPackets--;
			}
		}
	}
}
