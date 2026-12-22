using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using HarmonyLib;
using Klei.AI;
using ONI_Together.DebugTools;
using ONI_Together.Menus;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Scripts.Creatures;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.Critters
{
	internal class EntityTemplatesPatch
	{
		private static void EnsureCreatureNetworkComponents(GameObject go)
		{
			if (go == null || go.HasTag(GameTags.BaseMinion))
				return;

			go.AddOrGet<OxySyncEntityPositionHandler>();
			go.AddOrGet<NetworkIdentity>();
			go.AddOrGet<AnimStateSyncer>();
			if (go.GetComponent<WorkerBase>() != null)
				go.AddOrGet<WorkerToolEffectSyncer>();
			if (go.GetComponent<Modifiers>() != null && go.GetComponent<PrimaryElement>() != null)
				go.AddOrGet<VitalStatsSyncer>();
			go.AddOrGet<CreatureMultiplayerInitializer>();
		}

		[HarmonyPatch(typeof(EntityTemplates), nameof(EntityTemplates.ExtendEntityToBasicCreature), new Type[] { typeof(EntityTemplates.ExtendEntityToBasicCreatureData) })]
		public static class ExtendEntityToBasicCreature_Patch
		{
			public static void Postfix(GameObject __result)
			{
				using var _ = Profiler.Scope();
				try
				{
					EnsureCreatureNetworkComponents(__result);
				}
				catch (Exception ex)
				{
					DebugConsole.LogError($"[EntityTemplatesPatch.ExtendEntityToBasicCreature_Patch] {ex}");
				}
			}
		}

		[HarmonyPatch(typeof(EntityTemplates), nameof(EntityTemplates.AddCreatureBrain))]
		public static class AddCreatureBrain_Patch
		{
			public static void Postfix(GameObject prefab)
			{
				using var _ = Profiler.Scope();
				try
				{
					EnsureCreatureNetworkComponents(prefab);
				}
				catch (Exception ex)
				{
					DebugConsole.LogError($"[EntityTemplatesPatch.AddCreatureBrain_Patch] {ex}");
				}
			}
		}
	}
}
