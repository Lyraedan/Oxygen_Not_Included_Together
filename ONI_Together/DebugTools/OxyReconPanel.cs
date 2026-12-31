#if DEBUG

using System;
using System.Collections.Generic;
using ImGuiNET;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.OxyRecon;
using UnityEngine;

namespace ONI_Together.DebugTools
{
	internal sealed class OxyReconPanel
	{
		private string _selectedDomain;
		private bool _errorsOnly;
		private bool _pauseEvents;
		private string _searchFilter = string.Empty;
		private string _categoryFilter = "All";
		private readonly List<ReconciliationEvent> _eventCache = new List<ReconciliationEvent>();
		private readonly OxyReconInspectorView _inspector = new OxyReconInspectorView();

		public void Draw()
		{
			_inspector.DrawHeader();
			ImGui.Separator();

			if (!ImGui.BeginTabBar("OxyReconViewTabs"))
				return;
			if (ImGui.BeginTabItem("Domains"))
			{
				DrawDomains();
				ImGui.EndTabItem();
			}
			if (ImGui.BeginTabItem("Location Inspector"))
			{
				_inspector.Draw();
				ImGui.EndTabItem();
			}
			ImGui.EndTabBar();
		}

		private void DrawDomains()
		{
			var engines = ReconciliationDiagnostics.GetAll();
			if (engines.Count == 0)
			{
				ImGui.TextDisabled("No reconciliation engines registered.");
				return;
			}

			var selected = ResolveSelected(engines);
			DrawToolbar(engines, selected);

			float availableHeight = Mathf.Max(380f, ImGui.GetContentRegionAvail().y);
			ImGui.BeginChild("OxyReconSidebar", new Vector2(215f, availableHeight), true);
			DrawSidebar(engines, selected);
			ImGui.EndChild();

			ImGui.SameLine();

			ImGui.BeginChild("OxyReconDetail", new Vector2(0f, availableHeight), true);
			DrawDetail(selected);
			ImGui.EndChild();
		}

		private ReconciliationEngineDiagnostics ResolveSelected(List<ReconciliationEngineDiagnostics> engines)
		{
			if (!string.IsNullOrEmpty(_selectedDomain))
			{
				for (int i = 0; i < engines.Count; i++)
				{
					if (engines[i].DomainName == _selectedDomain)
						return engines[i];
				}
			}
			_selectedDomain = engines[0].DomainName;
			return engines[0];
		}

		private void DrawToolbar(List<ReconciliationEngineDiagnostics> engines, ReconciliationEngineDiagnostics selected)
		{
			ImGui.SetNextItemWidth(260f);
			if (ImGui.BeginCombo("Domain", selected.DomainName))
			{
				for (int i = 0; i < engines.Count; i++)
				{
					bool isSelected = engines[i] == selected;
					if (ImGui.Selectable(engines[i].DomainName, isSelected))
						_selectedDomain = engines[i].DomainName;
					if (isSelected)
						ImGui.SetItemDefaultFocus();
				}
				ImGui.EndCombo();
			}

			ImGui.SameLine();
			DrawRoleBadge();

			ImGui.SameLine();
			if (ImGui.Button("Reset Selected"))
				selected.Reset();
			ImGui.SameLine();
			if (ImGui.Button("Reset All"))
				ReconciliationDiagnostics.ResetAll();
			ImGui.SameLine();
			if (ImGui.Button("Clear Events"))
			{
				ReconciliationDiagnostics.ClearEventsAll();
				_eventCache.Clear();
			}

			ImGui.Separator();
		}

		private static void DrawRoleBadge()
		{
			string role;
			Vector4 color;
			if (MultiplayerSession.IsHost)
			{
				role = "Host";
				color = new Vector4(0.35f, 0.9f, 0.45f, 1f);
			}
			else if (MultiplayerSession.IsClient)
			{
				role = "Client";
				color = new Vector4(0.35f, 0.75f, 1f, 1f);
			}
			else
			{
				role = "Offline";
				color = new Vector4(0.7f, 0.7f, 0.7f, 1f);
			}
			ImGui.TextColored(color, $"[{role}]");
		}

		private void DrawSidebar(List<ReconciliationEngineDiagnostics> engines, ReconciliationEngineDiagnostics selected)
		{
			ImGui.TextDisabled("Engines");
			ImGui.Separator();

			for (int i = 0; i < engines.Count; i++)
			{
				var d = engines[i];
				bool isSelected = d == selected;
				int records = MultiplayerSession.IsHost ? d.HostRecordCount : d.LocalRecordCount;
				string label = d.ErrorCount > 0
					? $"{d.DomainName}  [{records}] !"
					: $"{d.DomainName}  [{records}]";

				ImGui.PushID(i);
				if (d.ErrorCount > 0)
					ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 0.45f, 0.45f, 1f));
				else
					ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.9f, 0.9f, 0.9f, 1f));
				bool clicked = ImGui.Selectable(label, isSelected, 0, new Vector2(0f, 26f));
				ImGui.PopStyleColor();
				if (clicked)
					_selectedDomain = d.DomainName;

				ImGui.TextDisabled($"  snaps {d.SnapshotsApplied + d.SnapshotsSent}  skip {d.SnapshotSkippedUnchanged}");
				if (_inspector.HasLocation)
				{
					if (MultiplayerSession.IsHost)
					{
						ImGui.TextDisabled("  Authoritative");
					}
					else if (_inspector.TryGetCachedState(d.DomainName, out var state))
					{
						ImGui.TextColored(OxyReconInspectorView.StateColor(state),
							"  " + OxyReconInspectorView.StateLabel(state));
					}
				}
				ImGui.PopID();
			}
		}

		private void DrawDetail(ReconciliationEngineDiagnostics d)
		{
			ImGui.TextColored(new Vector4(0.4f, 0.9f, 1f, 1f), d.DomainName);
			DrawKpis(d);
			ImGui.Separator();

			if (ImGui.BeginTabBar("OxyReconDetailTabs"))
			{
				if (ImGui.BeginTabItem("Overview"))
				{
					DrawOverview(d);
					ImGui.EndTabItem();
				}
				if (ImGui.BeginTabItem("Host"))
				{
					DrawHost(d);
					ImGui.EndTabItem();
				}
				if (ImGui.BeginTabItem("Client"))
				{
					DrawClient(d);
					ImGui.EndTabItem();
				}
				if (ImGui.BeginTabItem("Performance"))
				{
					DrawPerformance(d);
					ImGui.EndTabItem();
				}
				if (ImGui.BeginTabItem("Events"))
				{
					DrawEvents(d);
					ImGui.EndTabItem();
				}
				ImGui.EndTabBar();
			}
		}

		private static void DrawKpis(ReconciliationEngineDiagnostics d)
		{
			bool host = MultiplayerSession.IsHost;
			int records = host ? d.HostRecordCount : d.LocalRecordCount;
			int chunks = host ? d.HostChunkCount : d.LocalChunkCount;
			int skipped = d.SnapshotSkippedUnchanged + d.SnapshotSkippedFog;

			if (!ImGui.BeginTable("OxyReconKpis", 6,
				ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg))
				return;
			for (int col = 0; col < 6; col++)
				ImGui.TableSetupColumn($"##kpi{col}", ImGuiTableColumnFlags.WidthStretch);
			ImGui.TableHeadersRow();

			var labels = new[] { "Records", "Chunks", "Snapshots", "Skipped", "Pending", "Errors" };
			var values = new[]
			{
				records.ToString(),
				chunks.ToString(),
				(host ? d.SnapshotsSent : d.SnapshotsApplied).ToString(),
				skipped.ToString(),
				(d.PendingRegionAccumulators + d.PendingSnapshotAccumulators).ToString(),
				d.ErrorCount.ToString(),
			};

			ImGui.TableNextRow();
			for (int i = 0; i < labels.Length; i++)
			{
				ImGui.TableNextColumn();
				ImGui.TextDisabled(labels[i]);
				if (i == 5 && d.ErrorCount > 0)
					ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f), values[i]);
				else
					ImGui.Text(values[i]);
			}
			ImGui.EndTable();
		}

		private static void DrawOverview(ReconciliationEngineDiagnostics d)
		{
			ImGui.TextDisabled(MultiplayerSession.IsHost
				? "Host-side reconciliation state"
				: MultiplayerSession.IsClient ? "Client-side reconciliation state" : "Offline state");

			if (!ImGui.BeginTable("OxyReconOverview", 2,
				ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable))
				return;
			ImGui.TableSetupColumn("Metric", ImGuiTableColumnFlags.WidthFixed, 240f);
			ImGui.TableSetupColumn("Value", ImGuiTableColumnFlags.WidthStretch);
			ImGui.TableHeadersRow();

			if (MultiplayerSession.IsHost)
			{
				Row("Host records", d.HostRecordCount.ToString());
				Row("Host worlds / regions / chunks", $"{d.HostWorldCount} / {d.HostRegionCount} / {d.HostChunkCount}");
				Row("Host / manifest revision", $"{d.HostRevision} / {d.HostManifestRevision}");
				Row("Host upserts / removes", $"{d.HostUpsertCount} / {d.HostRemoveCount}");
				Row("Host sweeps", d.HostSweepCount.ToString());
			}
			else
			{
				Row("Local records", d.LocalRecordCount.ToString());
				Row("Local worlds / regions / chunks", $"{d.LocalWorldCount} / {d.LocalRegionCount} / {d.LocalChunkCount}");
				Row("Applied revision", d.ClientAppliedRevision.ToString());
				Row("Local refreshes", d.LocalRefreshCount.ToString());
				Row("Suppressed chunks", d.SuppressedChunkCount.ToString());
			}

			Row("Pending accumulators", $"regions={d.PendingRegionAccumulators}, snapshots={d.PendingSnapshotAccumulators}");
			Row("Snapshot skips", $"unchanged={d.SnapshotSkippedUnchanged}, fog={d.SnapshotSkippedFog}, stale={d.SnapshotStaleSkipped}");
			Row("Fog reveals", d.FogRevealRequests.ToString());
			Row("Malformed / errors", $"{d.MalformedCount} / {d.ErrorCount}");
			Row("Recent events", d.EventCount.ToString());

			ImGui.EndTable();
		}

		private static void DrawHost(ReconciliationEngineDiagnostics d)
		{
			if (MultiplayerSession.IsClient && !MultiplayerSession.IsHost)
			{
				ImGui.TextDisabled("Host metrics are only recorded on the host.");
				return;
			}

			if (!ImGui.BeginTable("OxyReconHost", 6,
				ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable))
				return;
			ImGui.TableSetupColumn("Operation", ImGuiTableColumnFlags.WidthStretch);
			ImGui.TableSetupColumn("Count", ImGuiTableColumnFlags.WidthFixed, 70f);
			ImGui.TableSetupColumn("Details", ImGuiTableColumnFlags.WidthFixed, 180f);
			ImGui.TableSetupColumn("Bytes", ImGuiTableColumnFlags.WidthFixed, 90f);
			ImGui.TableSetupColumn("Last ms", ImGuiTableColumnFlags.WidthFixed, 70f);
			ImGui.TableSetupColumn("Max ms", ImGuiTableColumnFlags.WidthFixed, 70f);
			ImGui.TableHeadersRow();

			Row6("Sweeps", d.HostSweepCount.ToString(), $"lastRecords={d.HostLastSweepRecords}", "-",
				d.HostLastSweepMs, d.HostMaxSweepMs);
			Row6("Upserts", d.HostUpsertCount.ToString(), "-", "-", "-", "-");
			Row6("Removes", d.HostRemoveCount.ToString(), "-", "-", "-", "-");
			Row6("World manifests", d.WorldManifestPublishes.ToString(), "published",
				Utils.FormatBytes(d.WorldManifestBytes), d.HostWorldManifestLastMs, d.HostWorldManifestMaxMs);
			Row6("Region manifests", d.RegionManifestsSent.ToString(), "parts",
				Utils.FormatBytes(d.RegionManifestBytes), d.HostRegionManifestLastMs, d.HostRegionManifestMaxMs);
			Row6("Chunk manifests", d.ChunkManifestsSent.ToString(), "parts",
				Utils.FormatBytes(d.ChunkManifestBytes), d.HostChunkManifestLastMs, d.HostChunkManifestMaxMs);
			Row6("Snapshots sent", d.SnapshotsSent.ToString(),
				$"parts={d.SnapshotPartsSent}, recs={d.SnapshotRecordsSent}",
				Utils.FormatBytes(d.SnapshotBytesSent), d.SnapshotSendLastMs, d.SnapshotSendMaxMs);

			ImGui.EndTable();
		}

		private static void DrawClient(ReconciliationEngineDiagnostics d)
		{
			if (MultiplayerSession.IsHost && !MultiplayerSession.IsClient)
			{
				ImGui.TextDisabled("Client metrics are only recorded on clients.");
				return;
			}

			if (!ImGui.BeginTable("OxyReconClient", 6,
				ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable))
				return;
			ImGui.TableSetupColumn("Operation", ImGuiTableColumnFlags.WidthStretch);
			ImGui.TableSetupColumn("Count", ImGuiTableColumnFlags.WidthFixed, 70f);
			ImGui.TableSetupColumn("Details", ImGuiTableColumnFlags.WidthFixed, 230f);
			ImGui.TableSetupColumn("Bytes", ImGuiTableColumnFlags.WidthFixed, 90f);
			ImGui.TableSetupColumn("Last ms", ImGuiTableColumnFlags.WidthFixed, 70f);
			ImGui.TableSetupColumn("Max ms", ImGuiTableColumnFlags.WidthFixed, 70f);
			ImGui.TableHeadersRow();

			Row6("Local refreshes", d.LocalRefreshCount.ToString(), $"records={d.LocalRecordCount}", "-",
				d.LocalRefreshLastMs, d.LocalRefreshMaxMs);
			Row6("World manifests", d.WorldManifestsProcessed.ToString(), $"lastMismatchWorlds={d.LastWorldMismatches}", "-",
				d.WorldManifestLastMs, d.WorldManifestMaxMs);
			Row6("Region batches", d.RegionBatchesReceived.ToString(), $"lastMismatchRegions={d.LastRegionMismatches}", "-",
				d.RegionManifestLastMs, d.RegionManifestMaxMs);
			Row6("Chunk batches", d.ChunkBatchesReceived.ToString(), $"lastMismatchChunks={d.LastChunkMismatches}", "-",
				d.ChunkManifestLastMs, d.ChunkManifestMaxMs);
			Row6("Snapshot parts", d.SnapshotPartsReceived.ToString(), $"pending={d.PendingSnapshotAccumulators}",
				Utils.FormatBytes(d.SnapshotPartsBytes), "-", "-");
			Row6("Snapshots applied", d.SnapshotsApplied.ToString(),
				$"records={d.SnapshotRecordsApplied}, stale={d.SnapshotStaleSkipped}",
				"-", d.SnapshotApplyLastMs, d.SnapshotApplyMaxMs);
			Row6("Snapshots skipped", (d.SnapshotSkippedUnchanged + d.SnapshotSkippedFog).ToString(),
				$"unchanged={d.SnapshotSkippedUnchanged}, fog={d.SnapshotSkippedFog}", "-", "-", "-");
			Row6("Requests sent",
				(d.RequestsWorldManifest + d.RequestsRegionManifest + d.RequestsChunkManifest + d.RequestsChunkSnapshot).ToString(),
				$"w={d.RequestsWorldManifest}, r={d.RequestsRegionManifest}, c={d.RequestsChunkManifest}, s={d.RequestsChunkSnapshot}",
				"-", "-", "-");
			Row6("Reconcile", d.ReconcileCount.ToString(),
				$"removed={d.ReconcileRemoved}, spawned={d.ReconcileSpawned}, updated={d.ReconcileUpdated}",
				"-", d.ReconcileLastMs, d.ReconcileMaxMs);
			Row6("Fog suppression", d.SuppressedChunkCount.ToString(), $"revealRequests={d.FogRevealRequests}", "-", "-", "-");
			Row6("Malformed / errors", d.MalformedCount.ToString(), $"errors={d.ErrorCount}", "-", "-", "-");

			ImGui.EndTable();
		}

		private static void DrawPerformance(ReconciliationEngineDiagnostics d)
		{
			ImGui.TextDisabled("Rolling history (last 120 samples)");
			DrawHistoryPlot("Snapshot apply", d.SnapshotApplyHistory, d.SnapshotApplyLastMs, d.SnapshotApplyMaxMs);
			DrawHistoryPlot("Chunk reconcile", d.ReconcileHistory, d.ReconcileLastMs, d.ReconcileMaxMs);
			DrawHistoryPlot("Local presence refresh", d.LocalRefreshHistory, d.LocalRefreshLastMs, d.LocalRefreshMaxMs);
		}

		private static void DrawHistoryPlot(string label, float[] history, float lastMs, float maxMs)
		{
			if (history == null || history.Length == 0)
				return;
			float peak = maxMs;
			for (int i = 0; i < history.Length; i++)
			{
				if (history[i] > peak)
					peak = history[i];
			}
			float scaleMax = Mathf.Max(peak * 1.1f, 1f);
			ImGui.TextColored(new Vector4(0.75f, 0.85f, 0.95f, 1f), label);
			string overlay = $"last {lastMs:0.00}ms  max {maxMs:0.00}ms";
			ImGui.PlotLines($"##{label}", ref history[0], history.Length, 0, overlay, 0f, scaleMax,
				new Vector2(0f, 85f));
		}

		private void DrawEvents(ReconciliationEngineDiagnostics d)
		{
			if (!_pauseEvents)
			{
				_eventCache.Clear();
				_eventCache.AddRange(d.GetRecentEvents());
			}

			if (ImGui.Button(_pauseEvents ? "Resume Events" : "Pause Events"))
				_pauseEvents = !_pauseEvents;
			ImGui.SameLine();
			ImGui.Checkbox("Errors only", ref _errorsOnly);
			ImGui.SameLine();
			ImGui.SetNextItemWidth(160f);
			DrawCategoryFilter();
			ImGui.SameLine();
			ImGui.SetNextItemWidth(180f);
			ImGui.InputText("Search", ref _searchFilter, 128);

			if (_eventCache.Count == 0)
			{
				ImGui.TextDisabled("No events recorded.");
				return;
			}

			float tableHeight = Mathf.Max(160f, ImGui.GetContentRegionAvail().y);
			if (!ImGui.BeginTable("OxyReconEvents", 8,
				ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable |
				ImGuiTableFlags.ScrollY | ImGuiTableFlags.NoSavedSettings, new Vector2(0f, tableHeight)))
				return;

			ImGui.TableSetupColumn("Age", ImGuiTableColumnFlags.WidthFixed, 60f);
			ImGui.TableSetupColumn("Role", ImGuiTableColumnFlags.WidthFixed, 48f);
			ImGui.TableSetupColumn("Category", ImGuiTableColumnFlags.WidthFixed, 105f);
			ImGui.TableSetupColumn("Chunk", ImGuiTableColumnFlags.WidthFixed, 95f);
			ImGui.TableSetupColumn("Recs", ImGuiTableColumnFlags.WidthFixed, 45f);
			ImGui.TableSetupColumn("Bytes", ImGuiTableColumnFlags.WidthFixed, 75f);
			ImGui.TableSetupColumn("ms", ImGuiTableColumnFlags.WidthFixed, 60f);
			ImGui.TableSetupColumn("Detail", ImGuiTableColumnFlags.WidthStretch);
			ImGui.TableHeadersRow();

			for (int i = 0; i < _eventCache.Count; i++)
			{
				var evt = _eventCache[i];
				if (_errorsOnly && !evt.IsError)
					continue;
				if (_categoryFilter != "All" && evt.Category != _categoryFilter)
					continue;
				if (!string.IsNullOrEmpty(_searchFilter)
					&& (evt.Detail ?? string.Empty).IndexOf(_searchFilter, StringComparison.OrdinalIgnoreCase) < 0
					&& (evt.Category ?? string.Empty).IndexOf(_searchFilter, StringComparison.OrdinalIgnoreCase) < 0)
					continue;

				ImGui.TableNextRow();
				ImGui.TableSetColumnIndex(0);
				ImGui.Text(FormatAge(evt.Time));
				ImGui.TableSetColumnIndex(1);
				ImGui.Text(evt.IsHost ? "Host" : "Client");
				ImGui.TableSetColumnIndex(2);
				ImGui.Text(evt.Category ?? string.Empty);
				ImGui.TableSetColumnIndex(3);
				ImGui.Text(evt.HasChunk ? $"{evt.Chunk.WorldId}:{evt.Chunk.ChunkX},{evt.Chunk.ChunkY}" : "-");
				ImGui.TableSetColumnIndex(4);
				ImGui.Text(evt.Records.ToString());
				ImGui.TableSetColumnIndex(5);
				ImGui.Text(Utils.FormatBytes(evt.Bytes));
				ImGui.TableSetColumnIndex(6);
				ImGui.Text($"{evt.DurationMs:0.00}");
				ImGui.TableSetColumnIndex(7);
				if (evt.IsError)
					ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f), evt.Detail ?? string.Empty);
				else
					ImGui.Text(evt.Detail ?? string.Empty);
			}

			ImGui.EndTable();
		}

		private void DrawCategoryFilter()
		{
			if (!ImGui.BeginCombo("##CategoryFilter", _categoryFilter))
				return;

			if (ImGui.Selectable("All", _categoryFilter == "All"))
				_categoryFilter = "All";

			var categories = new HashSet<string>();
			for (int i = 0; i < _eventCache.Count; i++)
			{
				string category = _eventCache[i].Category;
				if (!string.IsNullOrEmpty(category))
					categories.Add(category);
			}
			foreach (var category in categories)
			{
				if (ImGui.Selectable(category, _categoryFilter == category))
					_categoryFilter = category;
			}
			ImGui.EndCombo();
		}

		private static string FormatAge(float eventTime)
		{
			float delta = Mathf.Max(0f, Time.unscaledTime - eventTime);
			if (delta < 10f)
				return $"{delta:0.0}s";
			if (delta < 60f)
				return $"{delta:0}s";
			return $"{delta / 60f:0}m";
		}

		private static void Row(string label, string value)
		{
			ImGui.TableNextRow();
			ImGui.TableSetColumnIndex(0);
			ImGui.Text(label);
			ImGui.TableSetColumnIndex(1);
			ImGui.Text(value);
		}

		private static void Row6(string a, string b, string c, string d, float lastMs, float maxMs)
		{
			ImGui.TableNextRow();
			ImGui.TableSetColumnIndex(0);
			ImGui.Text(a);
			ImGui.TableSetColumnIndex(1);
			ImGui.Text(b);
			ImGui.TableSetColumnIndex(2);
			ImGui.Text(c);
			ImGui.TableSetColumnIndex(3);
			ImGui.Text(d);
			ImGui.TableSetColumnIndex(4);
			ImGui.Text(lastMs < 0f ? "-" : $"{lastMs:0.00}");
			ImGui.TableSetColumnIndex(5);
			ImGui.Text(maxMs < 0f ? "-" : $"{maxMs:0.00}");
		}

		private static void Row6(string a, string b, string c, string d, string last, string max)
		{
			ImGui.TableNextRow();
			ImGui.TableSetColumnIndex(0);
			ImGui.Text(a);
			ImGui.TableSetColumnIndex(1);
			ImGui.Text(b);
			ImGui.TableSetColumnIndex(2);
			ImGui.Text(c);
			ImGui.TableSetColumnIndex(3);
			ImGui.Text(d);
			ImGui.TableSetColumnIndex(4);
			ImGui.Text(last);
			ImGui.TableSetColumnIndex(5);
			ImGui.Text(max);
		}
	}
}

#endif
