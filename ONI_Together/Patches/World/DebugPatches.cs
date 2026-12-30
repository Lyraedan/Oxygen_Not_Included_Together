using System.Collections.Generic;
using HarmonyLib;
using Klei.AI;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync;
using ONI_Together.Networking.OxySync.Components;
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
			public static bool Prefix() => DebugSyncer.IsApplying || !IsClient || DebugSyncer.Instance.CheckAllowed();

			public static void Postfix(bool __runOriginal)
			{
				if (__runOriginal && !DebugSyncer.IsApplying && IsClient)
					DebugSyncer.Instance.RequestInstantBuild();
			}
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
						if (!DebugSyncer.Instance.CheckAllowed())
							return false;
						// Let the tool work out what it wants to do, then send that instead of doing it.
						_painted = new List<DebugPaint>();
						return true;
					case DebugTool.Type.StoreSubstance:
						return false;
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

		// Templates are files on the player's own computer, the host may not have them.
		[HarmonyPatch(typeof(StampTool), nameof(StampTool.Stamp))]
		public static class StampTool_Stamp_Patch
		{
			public static bool Prefix() => !IsClient;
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

			public static void Postfix(Geyser __instance, Geyser.TimeShiftStep step)
			{
				if (MultiplayerSession.IsHostInSession && DebugSyncer.Instance != null)
					DebugSyncer.Instance.SendGeyserShift(Grid.PosToCell(__instance), (int)step);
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
