using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Klei.AI;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Patches.GamePatches;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	internal static class DebugPatches
	{
		private static bool IsClient => MultiplayerSession.InActiveSession && MultiplayerSession.IsClient && DebugSyncer.Instance != null;

		// --- Keys ---

		[HarmonyPatch(typeof(DebugHandler), nameof(DebugHandler.OnKeyDown))]
		public static class DebugHandler_OnKeyDown_Patch
		{
			public static bool Prefix(KButtonEvent e)
			{
				if (!DebugHandler.enabled || !IsClient)
					return true;
				foreach (var key in DebugSyncer.Keys)
				{
					if (!e.TryConsume(key))
						continue;
					DebugSyncer.Instance.RequestKey(key);
					return false;
				}
				return true;
			}
		}

		[HarmonyPatch(typeof(DebugHandler), nameof(DebugHandler.GetMouseCell))]
		public static class DebugHandler_GetMouseCell_Patch
		{
			public static bool Prefix(ref int __result)
			{
				if (DebugSyncer.MouseCell is not int cell)
					return true;
				__result = cell;
				return false;
			}
		}

		[HarmonyPatch(typeof(DebugHandler), nameof(DebugHandler.GetMousePos))]
		public static class DebugHandler_GetMousePos_Patch
		{
			public static bool Prefix(ref Vector3 __result)
			{
				if (DebugSyncer.MouseCell == null)
					return true;
				__result = DebugSyncer.MousePosition;
				return false;
			}
		}

		[HarmonyPatch(typeof(DebugHandler), nameof(DebugHandler.ToggleInstantBuildMode))]
		public static class DebugHandler_ToggleInstantBuildMode_Patch
		{
			public static void Postfix()
			{
				if (!DebugSyncer.IsApplying && IsClient)
					DebugSyncer.Instance.RequestInstantBuild();
			}
		}

		[HarmonyPatch(typeof(LoadScreen), nameof(LoadScreen.ForceStopGame))]
		public static class LoadScreen_ForceStopGame_Patch
		{
			[HarmonyPriority(Priority.First)]
			public static void Prefix() => DebugSyncer.IsLeaving = true;

			public static void Finalizer() => DebugSyncer.IsLeaving = false;
		}

		// The debug key also spawns everything that is still hidden in the map.
		[HarmonyPatch(typeof(WorldGenSpawner), nameof(WorldGenSpawner.SpawnEverything))]
		public static class WorldGenSpawner_SpawnEverything_Patch
		{
			public static bool Prefix()
			{
				if (!IsClient)
					return true;
				DebugSyncer.Instance.RequestDevTool(DevToolAction.SpawnEverything, 0);
				return false;
			}
		}

		// --- Paint tool ---

		private static List<DebugPaint> _painted;
		private static int? _storeCell;

		[HarmonyPatch(typeof(DebugTool), nameof(DebugTool.OnDragTool))]
		public static class DebugTool_OnDragTool_Patch
		{
			public static bool Prefix(DebugTool __instance, int cell)
			{
				if (!IsClient || !Grid.IsValidCell(cell))
					return true;
				switch (__instance.type)
				{
					case DebugTool.Type.ReplaceSubstance:
					case DebugTool.Type.FillReplaceSubstance:
						// Let the tool work out what it wants to do, then send that instead of doing it.
						_painted = new List<DebugPaint>();
						return true;
					case DebugTool.Type.StoreSubstance:
						_storeCell = cell;
						return true;
				}
				if (!DebugActions.IsSimpleTool(__instance.type))
					return true;
				DebugSyncer.Instance.RequestTool(__instance.type, cell);
				return false;
			}

			public static void Finalizer()
			{
				var painted = _painted;
				_painted = null;
				_storeCell = null;
				if (painted != null && painted.Count > 0 && DebugSyncer.Instance != null)
					DebugSyncer.Instance.RequestPaint(painted);
			}
		}

		[HarmonyPatch(typeof(SimMessages), nameof(SimMessages.ReplaceElement))]
		public static class SimMessages_ReplaceElement_Patch
		{
			public static bool Prefix(int gameCell, SimHashes new_element, float mass, float temperature, byte diseaseIdx, int diseaseCount)
			{
				if (_painted == null)
					return true;
				_painted.Add(new DebugPaint
				{
					Cell = gameCell, Element = (int)new_element, Mass = mass, Temperature = temperature, Disease = diseaseIdx, DiseaseCount = diseaseCount,
				});
				return false;
			}
		}

		[HarmonyPatch]
		public static class Storage_AddElement_Patch
		{
			private static IEnumerable<MethodBase> TargetMethods()
			{
				yield return AccessTools.Method(typeof(Storage), nameof(Storage.AddOre));
				yield return AccessTools.Method(typeof(Storage), nameof(Storage.AddLiquid));
				yield return AccessTools.Method(typeof(Storage), nameof(Storage.AddGasChunk));
			}

			public static bool Prefix(SimHashes element, float mass, float temperature, byte disease_idx, int disease_count)
			{
				if (_storeCell is not int cell)
					return true;
				DebugSyncer.Instance.RequestStore(new DebugPaint
				{
					Cell = cell, Element = (int)element, Mass = mass, Temperature = temperature, Disease = disease_idx, DiseaseCount = disease_count,
				});
				return false;
			}
		}

		[HarmonyPatch(typeof(StampTool), nameof(StampTool.Stamp))]
		public static class StampTool_Stamp_Patch
		{
			public static bool Prefix(StampTool __instance, Vector2 pos)
			{
				if (!IsClient)
					return true;
				if (__instance.stampTemplate != null)
					DebugSyncer.Instance.RequestStamp(__instance.stampTemplate, pos);
				if (__instance.deactivateOnStamp)
					__instance.DeactivateTool();
				return false;
			}
		}

		// The buttons that connect a building to power, pipes and items.
		[HarmonyPatch]
		public static class DevAutoPlumber_Patch
		{
			private static IEnumerable<MethodBase> TargetMethods()
			{
				yield return AccessTools.Method(typeof(DevAutoPlumber), nameof(DevAutoPlumber.AutoPlumbBuilding));
				yield return AccessTools.Method(typeof(DevAutoPlumber), nameof(DevAutoPlumber.DoElectricalPlumbing));
				yield return AccessTools.Method(typeof(DevAutoPlumber), nameof(DevAutoPlumber.DoLiquidAndGasPlumbing));
				yield return AccessTools.Method(typeof(DevAutoPlumber), nameof(DevAutoPlumber.SetupSolidOreDelivery));
			}

			public static bool Prefix(global::Building building, MethodBase __originalMethod)
			{
				if (!IsClient)
					return true;
				DebugSyncer.Instance.RequestDevTool(DevToolAction.AutoPlumb, DebugActions.GetNetId(building), __originalMethod.Name);
				return false;
			}
		}

		[HarmonyPatch(typeof(AutoPlumberSideScreen), nameof(AutoPlumberSideScreen.SpawnMinion))]
		public static class AutoPlumberSideScreen_SpawnMinion_Patch
		{
			public static bool Prefix(AutoPlumberSideScreen __instance)
			{
				if (!IsClient)
					return true;
				DebugSyncer.Instance.RequestMinion(Grid.PosToCell(__instance.building));
				return false;
			}
		}

		[HarmonyPatch]
		public static class DevLightGenerator_SetSliderValue_Patch
		{
			private static IEnumerable<MethodBase> TargetMethods()
			{
				yield return AccessTools.Method(typeof(DevLightGenerator.LuxController), nameof(DevLightGenerator.LuxController.SetSliderValue));
				yield return AccessTools.Method(typeof(DevLightGenerator.RangeController), nameof(DevLightGenerator.RangeController.SetSliderValue));
				yield return AccessTools.Method(typeof(DevLightGenerator.FalloffController), nameof(DevLightGenerator.FalloffController.SetSliderValue));
			}

			public static void Postfix(ISliderControl __instance, float value)
			{
				if (DebugSyncer.IsApplying || !MultiplayerSession.InActiveSession || DebugSyncer.Instance == null)
					return;
				Light2D light = __instance is DevLightGenerator.LuxController lux ? lux.target
					: __instance is DevLightGenerator.RangeController range ? range.target
					: (__instance as DevLightGenerator.FalloffController)?.target;
				if (light is DevLightGenerator generator)
					DebugSyncer.Instance.SendDevLight(DebugActions.GetNetId(light), System.Array.IndexOf(generator.sliderControls, __instance), value);
			}
		}

		// --- Dev tools ---

		// The same methods are used all over the game. Only a click in a dev tool window is meant for the host.
		private static bool _inDevTool;

		[HarmonyPatch(typeof(global::DevTool), nameof(global::DevTool.DoImGui))]
		public static class DevTool_DoImGui_Patch
		{
			public static void Prefix() => _inDevTool = IsClient;
			public static void Finalizer() => _inDevTool = false;
		}

		private static bool Redirect(DevToolAction action, Component target, string id = "", float value = 0f)
		{
			if (!_inDevTool)
				return true;
			DebugSyncer.Instance.RequestDevTool(action, DebugActions.GetNetId(target), id, value);
			return false;
		}

		[HarmonyPatch(typeof(Amount), nameof(Amount.DebugSetValue))]
		public static class Amount_DebugSetValue_Patch
		{
			public static bool Prefix(AmountInstance instance, float value) => Redirect(DevToolAction.SetAmount, instance.gameObject.transform, instance.amount.Id, value);
		}

		[HarmonyPatch(typeof(Effects), nameof(Effects.Add), new[] { typeof(Effect), typeof(bool) })]
		public static class Effects_Add_Patch
		{
			public static bool Prefix(Effects __instance, Effect newEffect) => Redirect(DevToolAction.AddEffect, __instance, newEffect.Id);
		}

		[HarmonyPatch(typeof(Effects), nameof(Effects.Remove), new[] { typeof(Effect) })]
		public static class Effects_Remove_Patch
		{
			public static bool Prefix(Effects __instance, Effect effect) => Redirect(DevToolAction.RemoveEffect, __instance, effect.Id);
		}

		[HarmonyPatch(typeof(AttributeLevel), nameof(AttributeLevel.LevelUp))]
		public static class AttributeLevel_LevelUp_Patch
		{
			public static bool Prefix(AttributeLevel __instance, AttributeLevels levels) => Redirect(DevToolAction.LevelUp, levels, __instance.attribute.Attribute.Id);
		}

		[HarmonyPatch(typeof(Traits), nameof(Traits.Add))]
		public static class Traits_Add_Patch
		{
			public static bool Prefix(Traits __instance, Trait trait) => Redirect(DevToolAction.AddTrait, __instance, trait.Id);
		}

		[HarmonyPatch(typeof(Traits), nameof(Traits.Remove))]
		public static class Traits_Remove_Patch
		{
			public static bool Prefix(Traits __instance, Trait trait) => Redirect(DevToolAction.RemoveTrait, __instance, trait.Id);
		}

		[HarmonyPatch(typeof(DeathMonitor.Instance), nameof(DeathMonitor.Instance.Kill))]
		public static class DeathMonitor_Kill_Patch
		{
			public static bool Prefix(DeathMonitor.Instance __instance, Death death) => Redirect(DevToolAction.Kill, __instance.gameObject.transform, death.Id);
		}

		[HarmonyPatch(typeof(PrimaryElement), nameof(PrimaryElement.AddDisease))]
		public static class PrimaryElement_AddDisease_Patch
		{
			public static bool Prefix(PrimaryElement __instance, byte disease_idx) => Redirect(DevToolAction.AddGerms, __instance, value: disease_idx);
		}

		[HarmonyPatch(typeof(Sicknesses), nameof(Sicknesses.Infect))]
		public static class Sicknesses_Infect_Patch
		{
			public static bool Prefix(Sicknesses __instance, SicknessExposureInfo exposure_info) => Redirect(DevToolAction.Infect, __instance.gameObject.transform, exposure_info.sicknessID);
		}

		[HarmonyPatch(typeof(SicknessInstance), nameof(SicknessInstance.Cure))]
		public static class SicknessInstance_Cure_Patch
		{
			public static bool Prefix(SicknessInstance __instance) => Redirect(DevToolAction.Cure, __instance.gameObject.transform, __instance.Sickness.Id);
		}

		[HarmonyPatch(typeof(MinionResume), nameof(MinionResume.AddExperience))]
		public static class MinionResume_AddExperience_Patch
		{
			public static bool Prefix(MinionResume __instance, float amount) => Redirect(DevToolAction.AddExperience, __instance, value: amount);
		}

		[HarmonyPatch(typeof(MinionResume), nameof(MinionResume.ForceAddSkillPoint))]
		public static class MinionResume_ForceAddSkillPoint_Patch
		{
			public static bool Prefix(MinionResume __instance) => Redirect(DevToolAction.AddSkillPoint, __instance);
		}

		[HarmonyPatch(typeof(MinionResume), nameof(MinionResume.MasterSkill))]
		public static class MinionResume_MasterSkill_Patch
		{
			[HarmonyPriority(Priority.First)]
			public static bool Prefix(MinionResume __instance, string skillId) => Redirect(DevToolAction.MasterSkill, __instance, skillId);
		}

		[HarmonyPatch(typeof(MinionResume), nameof(MinionResume.UnmasterSkill))]
		public static class MinionResume_UnmasterSkill_Patch
		{
			[HarmonyPriority(Priority.First)]
			public static bool Prefix(MinionResume __instance, string skillId) => Redirect(DevToolAction.UnmasterSkill, __instance, skillId);
		}

		[HarmonyPatch(typeof(JoyBehaviourMonitor.Instance), nameof(JoyBehaviourMonitor.Instance.GoToOverjoyed))]
		public static class JoyBehaviourMonitor_GoToOverjoyed_Patch
		{
			public static bool Prefix(JoyBehaviourMonitor.Instance __instance) => Redirect(DevToolAction.MakeOverjoyed, __instance.gameObject.transform);
		}

		[HarmonyPatch(typeof(DebugGoToMonitor.Instance), nameof(DebugGoToMonitor.Instance.GoToCell))]
		public static class DebugGoToMonitor_GoToCell_Patch
		{
			public static bool Prefix(DebugGoToMonitor.Instance __instance, int cellIndex) => Redirect(DevToolAction.GoTo, __instance.gameObject.transform, value: cellIndex);
		}

		[HarmonyPatch(typeof(CreatureDebugGoToMonitor.Instance), nameof(CreatureDebugGoToMonitor.Instance.GoToCell))]
		public static class CreatureDebugGoToMonitor_GoToCell_Patch
		{
			public static bool Prefix(CreatureDebugGoToMonitor.Instance __instance, int cellIndex) => Redirect(DevToolAction.GoTo, __instance.gameObject.transform, value: cellIndex);
		}

		[HarmonyPatch(typeof(TechItem), nameof(TechItem.POIUnlocked))]
		public static class TechItem_POIUnlocked_Patch
		{
			public static bool Prefix(TechItem __instance) => Redirect(DevToolAction.UnlockTech, null, __instance.Id);
		}

		// These two windows write the values directly, so compare before and after.
		[HarmonyPatch(typeof(DevToolResearchDebugger), nameof(DevToolResearchDebugger.RenderTo))]
		public static class DevToolResearchDebugger_RenderTo_Patch
		{
			public static void Prefix(out Dictionary<string, float> __state)
			{
				var research = _inDevTool ? Research.Instance.GetActiveResearch() : null;
				__state = research == null ? null : new Dictionary<string, float>(research.progressInventory.PointsByTypeID);
			}

			public static void Postfix(Dictionary<string, float> __state)
			{
				var research = __state == null ? null : Research.Instance.GetActiveResearch();
				if (research == null)
					return;
				foreach (var entry in new Dictionary<string, float>(research.progressInventory.PointsByTypeID))
					if (__state.TryGetValue(entry.Key, out float points) && !Mathf.Approximately(points, entry.Value))
						DebugSyncer.Instance.RequestDevTool(DevToolAction.SetResearchPoints, 0, entry.Key, entry.Value);
			}
		}

		[HarmonyPatch(typeof(DevToolPrintingPodDebug), nameof(DevToolPrintingPodDebug.RenderTo))]
		public static class DevToolPrintingPodDebug_RenderTo_Patch
		{
			public static void Prefix(out float __state) => __state = _inDevTool && Immigration.Instance != null ? Immigration.Instance.timeBeforeSpawn : -1f;

			public static void Postfix(float __state)
			{
				if (__state >= 0f && Immigration.Instance.timeBeforeSpawn != __state)
					DebugSyncer.Instance.RequestDevTool(DevToolAction.SetPrinterTime, 0, "", Immigration.Instance.timeBeforeSpawn);
			}
		}

		[HarmonyPatch(typeof(Geyser), nameof(Geyser.ShiftTimeTo))]
		public static class Geyser_ShiftTimeTo_Patch
		{
			public static bool Prefix(Geyser __instance, Geyser.TimeShiftStep step)
			{
				if (!_inDevTool)
					return true;
				DebugSyncer.Instance.RequestDevTool(DevToolAction.ShiftGeyser, Grid.PosToCell(__instance), "", (int)step);
				return false;
			}
		}

		[HarmonyPatch(typeof(Geyser), nameof(Geyser.AlterTime))]
		public static class Geyser_AlterTime_Patch
		{
			// The restore button. The host knows the time without a shift, too.
			public static bool Prefix(Geyser __instance)
			{
				if (!_inDevTool)
					return true;
				DebugSyncer.Instance.RequestDevTool(DevToolAction.RestoreGeyser, Grid.PosToCell(__instance));
				return false;
			}

			public static void Postfix(Geyser __instance)
			{
				if (MultiplayerSession.IsHostInSession && DebugSyncer.Instance != null)
					DebugSyncer.Instance.SendGeyserTime(Grid.PosToCell(__instance), __instance.timeShift);
			}
		}

		[HarmonyPatch(typeof(DevToolGeyserModifiers), nameof(DevToolGeyserModifiers.RenderTo))]
		public static class DevToolGeyserModifiers_RenderTo_Patch
		{
			public static void Prefix(DevToolGeyserModifiers __instance, out (Geyser geyser, float[] rolls) __state)
			{
				var geyser = MultiplayerSession.InActiveSession ? __instance.selectedGeyser : null;
				__state = (geyser, geyser == null ? null : DebugActions.GetRolls(geyser));
			}

			public static void Postfix((Geyser geyser, float[] rolls) __state)
			{
				if (__state.geyser == null || DebugSyncer.Instance == null)
					return;
				var rolls = DebugActions.GetRolls(__state.geyser);
				for (int i = 0; i < rolls.Length; i++)
				{
					if (rolls[i] == __state.rolls[i])
						continue;
					DebugSyncer.Instance.SendGeyserRolls(Grid.PosToCell(__state.geyser), rolls);
					return;
				}
			}
		}

		[HarmonyPatch(typeof(DevToolEntity), nameof(DevToolEntity.RenderTo))]
		public static class DevToolEntity_RenderTo_Patch
		{
			private static WildnessMonitor.Instance GetWildness(DevToolEntity tool)
			{
				if (!_inDevTool || tool.currentTargetOpt.IsNone()
					|| !(tool.currentTargetOpt.Unwrap() is DevToolEntityTarget.ForWorldGameObject target) || target.gameObject == null)
					return null;
				return target.gameObject.GetSMI<WildnessMonitor.Instance>();
			}

			public static void Prefix(DevToolEntity __instance, out (WildnessMonitor.Instance wildness, bool tame) __state)
			{
				var wildness = GetWildness(__instance);
				__state = (wildness, wildness != null && wildness.IsInsideState(wildness.sm.tame));
			}

			public static void Postfix((WildnessMonitor.Instance wildness, bool tame) __state)
			{
				if (__state.wildness.IsNullOrDestroyed())
					return;
				bool tame = __state.wildness.IsInsideState(__state.wildness.sm.tame);
				if (tame != __state.tame)
					Redirect(DevToolAction.SetTamed, __state.wildness.gameObject.transform, value: tame ? 1f : 0f);
			}
		}

		// "Destroy all ladders" and so on.
		private static List<int> _destroyed;

		[HarmonyPatch(typeof(DevToolBigBaseMutations), nameof(DevToolBigBaseMutations.RenderTo))]
		public static class DevToolBigBaseMutations_RenderTo_Patch
		{
			public static void Prefix() => _destroyed = _inDevTool ? new List<int>() : null;

			public static void Finalizer()
			{
				var destroyed = _destroyed;
				_destroyed = null;
				if (destroyed != null && destroyed.Count > 0)
					DebugSyncer.Instance.RequestDestroy(destroyed);
			}
		}

		[HarmonyPatch(typeof(Util), nameof(Util.KDestroyGameObject), new[] { typeof(Component) })]
		public static class Util_KDestroyGameObject_Patch
		{
			public static bool Prefix(Component original)
			{
				if (_destroyed == null)
					return true;
				_destroyed.Add(DebugActions.GetNetId(original));
				return false;
			}
		}

		[HarmonyPatch(typeof(ChoreConsumer), nameof(ChoreConsumer.AddUrge))]
		public static class ChoreConsumer_AddUrge_Patch
		{
			public static bool Prefix(ChoreConsumer __instance, Urge urge) => Redirect(DevToolAction.AddUrge, __instance, urge.Id);
		}

		[HarmonyPatch(typeof(ChoreConsumer), nameof(ChoreConsumer.RemoveUrge))]
		public static class ChoreConsumer_RemoveUrge_Patch
		{
			public static bool Prefix(ChoreConsumer __instance, Urge urge) => Redirect(DevToolAction.RemoveUrge, __instance, urge.Id);
		}

		[HarmonyPatch(typeof(SicknessInstance), nameof(SicknessInstance.SetPercentCured))]
		public static class SicknessInstance_SetPercentCured_Patch
		{
			public static bool Prefix(SicknessInstance __instance, float pct) => Redirect(DevToolAction.SetPercentCured, __instance.gameObject.transform, __instance.Sickness.Id, pct);
		}

		[HarmonyPatch(typeof(LoreBearer), nameof(LoreBearer.Debug_ResetSearched))]
		public static class LoreBearer_Debug_ResetSearched_Patch
		{
			public static bool Prefix(LoreBearer __instance) => Redirect(DevToolAction.ResetLore, __instance);
		}

		[HarmonyPatch(typeof(DevToolEntityDebug), nameof(DevToolEntityDebug.DrawEffects))]
		public static class DevToolEntityDebug_DrawEffects_Patch
		{
			public static void Prefix(Modifiers entity, out Dictionary<string, float> __state)
			{
				__state = null;
				if (!_inDevTool || !entity.TryGetComponent<Effects>(out var effects))
					return;
				__state = new Dictionary<string, float>();
				foreach (var effect in effects.effects)
					__state[effect.effect.Id] = effect.timeRemaining;
			}

			public static void Postfix(Modifiers entity, Dictionary<string, float> __state)
			{
				if (__state == null || !entity.TryGetComponent<Effects>(out var effects))
					return;
				foreach (var effect in effects.effects)
					if (__state.TryGetValue(effect.effect.Id, out float time) && time != effect.timeRemaining)
						Redirect(DevToolAction.SetEffectTime, effects, effect.effect.Id, effect.timeRemaining);
			}
		}

		[HarmonyPatch(typeof(DevToolEntityDebug), nameof(DevToolEntityDebug.DrawStomach))]
		public static class DevToolEntityDebug_DrawStomach_Patch
		{
			public static void Prefix(Modifiers entity, out Dictionary<string, float> __state)
			{
				var calories = _inDevTool ? entity.GetSMI<CreatureCalorieMonitor.Instance>() : null;
				__state = calories == null ? null : new Dictionary<string, float>();
				if (__state != null)
					foreach (var entry in calories.stomach.GetCalorieEntries())
						__state[entry.tag.Name] = entry.calories;
			}

			public static void Postfix(Modifiers entity, Dictionary<string, float> __state)
			{
				if (__state == null)
					return;
				foreach (var entry in entity.GetSMI<CreatureCalorieMonitor.Instance>().stomach.GetCalorieEntries())
					if (__state.TryGetValue(entry.tag.Name, out float calories) && calories != entry.calories)
						Redirect(DevToolAction.SetStomach, entity, entry.tag.Name, entry.calories);
			}
		}

		// Both directions. The printing pod keeps its options until someone takes one, so let go of them first.
		[HarmonyPatch(typeof(ImmigrantScreen), nameof(ImmigrantScreen.DebugShuffleOptionsInstant))]
		public static class ImmigrantScreen_DebugShuffleOptionsInstant_Patch
		{
			public static void Prefix()
			{
				if (MultiplayerSession.InActiveSession)
					ImmigrantScreenPatch.ClearOptionsLock();
			}

			public static void Postfix(ImmigrantScreen __instance)
			{
				if (MultiplayerSession.InActiveSession)
					__instance.StartCoroutine(SendOptions());
			}

			// The new cards need a moment until they are filled.
			private static IEnumerator SendOptions()
			{
				yield return new WaitForSecondsRealtime(0.5f);
				ImmigrantScreenPatch.BroadcastReshuffledOptions();
			}
		}

		[HarmonyPatch(typeof(Geyser), nameof(Geyser.AddModification))]
		public static class Geyser_AddModification_Patch
		{
			public static bool Prefix(Geyser __instance, Geyser.GeyserModification modification) => RedirectModification(__instance, modification, true);
		}

		[HarmonyPatch(typeof(Geyser), nameof(Geyser.RemoveModification))]
		public static class Geyser_RemoveModification_Patch
		{
			public static bool Prefix(Geyser __instance, Geyser.GeyserModification modification) => RedirectModification(__instance, modification, false);
		}

		private static bool RedirectModification(Geyser geyser, Geyser.GeyserModification modification, bool add)
		{
			if (!_inDevTool)
				return true;
			DebugSyncer.Instance.RequestGeyserModification(Grid.PosToCell(geyser), modification, add);
			return false;
		}
	}
}
