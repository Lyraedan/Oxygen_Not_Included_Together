using System.Collections.Generic;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Codecs.Diagnostics;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World.Diagnostics
{
	[HarmonyPatch(typeof(ColonyDiagnosticUtility), nameof(ColonyDiagnosticUtility.OnPrefabInit))]
	public static class ColonyDiagnosticSyncerAttachPatch
	{
		public static void Postfix(ColonyDiagnosticUtility __instance)
		{
			using var _ = Profiler.Scope();

			if (__instance == null)
				return;
			if (!__instance.TryGetComponent<ColonyDiagnosticSyncer>(out var existing) || existing == null)
				__instance.gameObject.AddComponent<ColonyDiagnosticSyncer>();
		}
	}

	[HarmonyPatch(typeof(ColonyDiagnostic), nameof(ColonyDiagnostic.Evaluate))]
	public static class ColonyDiagnosticEvaluateSyncPatch
	{
		public static bool Prefix(ColonyDiagnostic __instance, ref ColonyDiagnostic.DiagnosticResult __result)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.IsClient)
				return true;

			var syncer = ColonyDiagnosticSyncer.Instance;
			if (syncer != null && syncer.TryGetResult(__instance, out var result))
			{
				__result = result;
				return false;
			}

			__result = new ColonyDiagnostic.DiagnosticResult(ColonyDiagnostic.DiagnosticResult.Opinion.Normal, string.Empty);
			return false;
		}
	}

	[HarmonyPatch(typeof(ColonyDiagnostic), nameof(ColonyDiagnostic.GetNextClickThroughObject))]
	public static class ColonyDiagnosticNextClickThroughSyncPatch
	{
		public static bool Prefix(ColonyDiagnostic __instance, ref GameObject __result)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.IsClient)
				return true;

			var syncer = ColonyDiagnosticSyncer.Instance;
			if (syncer == null || !syncer.TryGetNextClickThroughObject(__instance, out var result))
				return true;

			__result = result;
			return false;
		}
	}

	[HarmonyPatch(typeof(ColonyDiagnosticScreen.DiagnosticRow), nameof(ColonyDiagnosticScreen.DiagnosticRow.Update))]
	public static class ColonyDiagnosticRowUpdateSyncPatch
	{
		public static void Postfix(ColonyDiagnosticScreen.DiagnosticRow __instance)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.IsClient || __instance == null || __instance.diagnostic == null)
				return;

			var syncer = ColonyDiagnosticSyncer.Instance;
			if (syncer == null || !syncer.TryGetRecord(__instance.worldID, __instance.diagnostic.id, out var record))
				return;

			bool showCurrent = __instance.diagnostic.presentationSetting == ColonyDiagnostic.PresentationSetting.CurrentValue;
			string text = showCurrent ? record.CurrentValueText : record.AverageValueText;
			__instance.valueLabel?.SetText(text ?? string.Empty);
		}
	}

	[HarmonyPatch(typeof(AllDiagnosticsScreen), nameof(AllDiagnosticsScreen.RefreshRows))]
	public static class AllDiagnosticsScreenRowsSyncPatch
	{
		public static void Postfix(AllDiagnosticsScreen __instance)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.IsClient || __instance == null || ClusterManager.Instance == null)
				return;

			var syncer = ColonyDiagnosticSyncer.Instance;
			if (syncer == null || __instance.diagnosticRows == null)
				return;

			int worldId = ClusterManager.Instance.activeWorldId;
			foreach (var pair in __instance.diagnosticRows)
			{
				if (pair.Value == null || !syncer.TryGetRecord(worldId, pair.Key, out var record))
					continue;

				var references = pair.Value.GetComponent<HierarchyReferences>();
				var label = references?.GetReference<LocText>("AvailableLabel");
				if (label != null)
					label.SetText(record.AverageValueText ?? string.Empty);
			}
		}
	}

	[HarmonyPatch(typeof(Tracker), nameof(Tracker.ChartableData))]
	public static class TrackerChartableDataSyncPatch
	{
		public static bool Prefix(Tracker __instance, float periodLength, ref List<ChartPoint> __result)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.IsClient)
				return true;

			var syncer = ColonyDiagnosticSyncer.Instance;
			if (syncer == null || !syncer.TryGetChartPoints(__instance, periodLength, out var points))
				return true;

			__result = points;
			return false;
		}
	}
}
