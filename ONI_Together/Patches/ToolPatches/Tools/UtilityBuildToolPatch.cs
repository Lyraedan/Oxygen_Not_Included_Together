using ONI_Together.Networking.OxySync.Building;
using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.Packets.Tools.Build;
using System;
using System.Collections.Generic;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Build
{
	[HarmonyPatch(typeof(BaseUtilityBuildTool), nameof(BaseUtilityBuildTool.BuildPath))]
	public static class UtilityBuildToolPatch
	{
		public static void Postfix(BaseUtilityBuildTool __instance)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || BuildingLifecycleSyncer.IsApplyingLifecycle)
				return;
			if (UtilityBuildPacket.ProcessingIncoming)
				return;
			if (!MultiplayerSession.IsClient || __instance == null)
				return;

			try
			{
				if (__instance.path == null || __instance.def == null || __instance.path.Count == 0)
					return;

				bool instantBuild = DebugHandler.InstantBuildMode
					|| (Game.Instance.SandboxModeActive && SandboxToolParameterMenu.instance.settings.InstantBuild);
				PrioritySetting priority = PlanScreen.Instance != null
					? PlanScreen.Instance.GetBuildingPriority()
					: new PrioritySetting(PriorityScreen.PriorityClass.basic, 5);

				var materialTags = new List<string>();
				if (__instance.selectedElements != null)
				{
					foreach (var tag in __instance.selectedElements)
					{
						if (tag.IsValid)
							materialTags.Add(tag.ToString());
					}
				}

				BuildingLifecycleSyncer.RequestPlaceUtilityPath(
					__instance.def.PrefabID,
					BuildingUtils.EncodeUtilityPathWithValidity(__instance.path),
					materialTags,
					__instance.facadeID ?? string.Empty,
					priority,
					instantBuild);
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[UtilityBuildToolPatch] Failed to send utility build request: {ex}");
			}
		}
	}
}
