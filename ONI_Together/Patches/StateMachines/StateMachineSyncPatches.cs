using HarmonyLib;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.StateMachines;
using Shared.Profiling;

namespace ONI_Together.Patches.StateMachines
{
	internal class StateMachineSyncPatches
	{
		[HarmonyPatch(typeof(StateMachineController), nameof(StateMachineController.StartSMIS))]
		public static class StateMachineController_StartSMIS_Patch
		{
			public static void Postfix(StateMachineController __instance)
			{
				using var _ = Profiler.Scope();

				if (__instance == null)
					return;

				foreach (var smi in __instance.GetAllSMI<StateMachine.Instance>())
				{
					// Story trait machines are synced by their OxySync syncers
					// (state + parameters/fields); a single building can host
					// both MorbRoverMaker and its story trait machine.
					switch (smi)
					{
						case FossilHuntInitializer.Instance:
							Attach<FossilHuntStateSyncer>(__instance);
							break;
						case MajorFossilDigSite.Instance:
						case MinorFossilDigSite.Instance:
							Attach<FossilDigSiteSyncer>(__instance);
							break;
						case LonelyMinionHouse.Instance:
							Attach<LonelyMinionHouseStateSyncer>(__instance);
							break;
						case MorbRoverMakerStorytrait.Instance:
							Attach<MorbRoverMakerStorytraitSyncer>(__instance);
							break;
						case MorbRoverMaker.Instance:
							Attach<MorbRoverMakerStateSyncer>(__instance);
							break;
						case GravitasCreatureManipulator.Instance:
							Attach<GravitasCreatureManipulatorStateSyncer>(__instance);
							break;
						case HijackedHeadquarters.Instance:
							Attach<HijackedHeadquartersStateSyncer>(__instance);
							break;
					}

					if (!StateMachineStateSyncer.IsSupported(smi))
						continue;

					__instance.gameObject.AddOrGet<NetworkIdentity>();
					__instance.gameObject.AddOrGet<StateMachineStateSyncer>();
					break;
				}
			}

			private static void Attach<TSyncer>(StateMachineController controller) where TSyncer : Shared.OxySync.NetworkBehaviour
			{
				// The syncers need a registered identity before they spawn
				// (same pattern as GraveStateSyncPatches).
				controller.gameObject.AddOrGet<NetworkIdentity>().RegisterIdentity();
				controller.gameObject.AddOrGet<TSyncer>();
			}
		}
	}
}
