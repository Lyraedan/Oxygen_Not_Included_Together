using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using ImGuiNET;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Profiling;
using Steamworks;
using UnityEngine;

namespace ONI_Together.DebugTools
{
    public class PacketTracker
    {
        private static PacketTracker _instance;
        public static PacketTracker Instance => _instance;
        public int _nextTrackId;
        private bool showWindow = false;

        private string outgoing_filter = string.Empty;
        private string incoming_filter = string.Empty;

        public struct PacketTrackData
        {
            public IPacket packet;
            public int size;
            public int TrackId;
            public float Timestamp;
            public PacketSendMode SendMode;
            public bool HasSendMode;
        }

        private const int BUFFER_CAPACITY = 50000;
        private PacketTrackData[] _incomingBuf = new PacketTrackData[BUFFER_CAPACITY];
        private PacketTrackData[] _outgoingBuf = new PacketTrackData[BUFFER_CAPACITY];
        private int _incomingHead;
        private int _outgoingHead;
        private int _incomingCount;
        private int _outgoingCount;

        private int _ppsInCount;
        private int _ppsOutCount;
        private float _incomingPps;
        private float _outgoingPps;
        private float _lastPpsTime;

        private bool _paused;

        private class InspectWindowState
        {
            public int Id;
            public PacketTrackData Data;
            public bool Open = true;
            public HashSet<string> ExpandedFields = new();
        }
        private List<InspectWindowState> _inspectWindows = new();
        private int _nextWindowId;

        // --- Bandwidth tracking ---
        private const int BW_HISTORY_SECONDS = 60;
        private class TypeBw
        {
            public string Name;
            public long TotalBytes;
            public int TotalCount;
            public float WindowBytes;
            public float WindowCount;
            public float[] History = new float[BW_HISTORY_SECONDS];
            public int HistoryIdx;
        }
        private Dictionary<string, TypeBw> _inBw = new();
        private Dictionary<string, TypeBw> _outBw = new();

        // Combined byte counters (all types aggregated) — avoids per-type summing bugs
        private float _combInBytes;
        private float _combOutBytes;
        private float[] _combInHistory = new float[BW_HISTORY_SECONDS];
        private float[] _combOutHistory = new float[BW_HISTORY_SECONDS];
        private int _combHistoryIdx;
        private int _bwView = 0; // 0 = combined, 1 = incoming, 2 = outgoing

        private int _pageSize = 100;
        private int _inPage;
        private int _outPage;

        private readonly PacketTrafficTracker _traffic = new PacketTrafficTracker();
        private string _rateFilter = string.Empty;
        private string _rateModeFilter = string.Empty;
        private string _modesTextFilter = string.Empty;
        private string _modesModeFilter = string.Empty;
        private int _modesDirection = 0; // 0 = both, 1 = incoming, 2 = outgoing
        private string _outgoingModeFilter = string.Empty;
        private readonly List<string> _outgoingModesCache = new();
        private float _outgoingModesCacheTime;
        private readonly Dictionary<string, ModeSummary> _modeSummaryScratch = new();
        private readonly List<ModeSummary> _modeSummaryRows = new();

        private sealed class ModeSummary
        {
            public string Label;
            public bool Inferred;
            public int InPerSecond;
            public int OutPerSecond;
            public int InTotal;
            public int OutTotal;
        }

        private float _bwSnapshotTimer;
        private const float BW_SNAPSHOT_INTERVAL = 10f;
        private Dictionary<string, float[]> _bwSnapshots = new();

        public static PacketTracker Init()
        {
            using var _ = Profiler.Scope();
            if (_instance != null) return _instance;
            _instance = new PacketTracker();
            return _instance;
        }

        private static void BufferAdd(PacketTrackData[] buf, ref int head, ref int count, PacketTrackData data)
        {
            buf[head] = data;
            head = (head + 1) % BUFFER_CAPACITY;
            if (count < BUFFER_CAPACITY) count++;
        }

        private static PacketTrackData BufferGet(PacketTrackData[] buf, int head, int count, int index)
        {
            int idx = (head - 1 - index + BUFFER_CAPACITY) % BUFFER_CAPACITY;
            return buf[idx];
        }

        private static void RecordBw(Dictionary<string, TypeBw> dict, string name, int bytes)
        {
            if (!dict.TryGetValue(name, out var b))
                dict[name] = b = new TypeBw { Name = name };
            b.TotalBytes += bytes;
            b.TotalCount++;
            b.WindowBytes += bytes;
            b.WindowCount++;
        }

        private static void FinalizeBwSecond()
        {
            foreach (var b in _instance._inBw.Values) FinalizeOne(b);
            foreach (var b in _instance._outBw.Values) FinalizeOne(b);
            var inst = _instance;
            inst._combInHistory[inst._combHistoryIdx] = inst._combInBytes;
            inst._combOutHistory[inst._combHistoryIdx] = inst._combOutBytes;
            inst._combHistoryIdx = (inst._combHistoryIdx + 1) % BW_HISTORY_SECONDS;
            inst._combInBytes = 0;
            inst._combOutBytes = 0;
        }

        private static void FinalizeOne(TypeBw b)
        {
            b.History[b.HistoryIdx] = b.WindowBytes;
            b.HistoryIdx = (b.HistoryIdx + 1) % BW_HISTORY_SECONDS;
            b.WindowBytes = 0;
            b.WindowCount = 0;
        }

        private static void ResetHistory(TypeBw b)
        {
            Array.Clear(b.History, 0, BW_HISTORY_SECONDS);
            b.HistoryIdx = 0;
            b.WindowBytes = 0;
            b.WindowCount = 0;
        }

        public static void TrackSent(PacketTrackData data)
        {
            if (_instance._paused) return;
            data.TrackId = _instance._nextTrackId++;
            data.Timestamp = Time.realtimeSinceStartup;
            BufferAdd(_instance._outgoingBuf, ref _instance._outgoingHead, ref _instance._outgoingCount, data);
            _instance._ppsOutCount++;
            _instance._combOutBytes += data.size;
            RecordBw(_instance._outBw, data.packet.GetType().Name, data.size);
        }

        public static void TrackIncoming(PacketTrackData data)
        {
            if (_instance._paused) return;
            data.TrackId = _instance._nextTrackId++;
            data.Timestamp = Time.realtimeSinceStartup;
            BufferAdd(_instance._incomingBuf, ref _instance._incomingHead, ref _instance._incomingCount, data);
            _instance._ppsInCount++;
            _instance._combInBytes += data.size;
            RecordBw(_instance._inBw, data.packet.GetType().Name, data.size);
        }

        public static void TrackLogicalOutgoing(IPacket packet, PacketSendMode sendMode)
        {
            var instance = _instance;
            if (instance == null || instance._paused) return;
            instance._traffic.RecordOutgoing(packet, sendMode);
        }

        public static void TrackLogicalIncoming(IPacket packet)
        {
            var instance = _instance;
            if (instance == null || instance._paused) return;
            instance._traffic.RecordIncoming(packet);
        }

        public void Clear()
        {
            using var _ = Profiler.Scope();
            _instance._incomingHead = 0;
            _instance._outgoingHead = 0;
            _instance._incomingCount = 0;
            _instance._outgoingCount = 0;
            _instance._ppsInCount = 0;
            _instance._ppsOutCount = 0;
            _instance._incomingPps = 0;
            _instance._outgoingPps = 0;
            _instance._inspectWindows.Clear();
            _instance._inBw.Clear();
            _instance._outBw.Clear();
            _instance._combInBytes = 0;
            _instance._combOutBytes = 0;
            Array.Clear(_instance._combInHistory, 0, BW_HISTORY_SECONDS);
            Array.Clear(_instance._combOutHistory, 0, BW_HISTORY_SECONDS);
            _instance._combHistoryIdx = 0;
            _instance._traffic.Clear();
            _instance._outgoingModesCache.Clear();
            _instance._outgoingModesCacheTime = 0f;
            _paused = false;
        }

        public void CalculatePps()
        {
            float now = Time.realtimeSinceStartup;
            _traffic.Tick(now);
            float elapsed = now - _lastPpsTime;
            if (elapsed >= 1f)
            {
                _incomingPps = _ppsInCount / elapsed;
                _outgoingPps = _ppsOutCount / elapsed;
                _ppsInCount = 0;
                _ppsOutCount = 0;
                _lastPpsTime = now;
                FinalizeBwSecond();
            }
        }

        public static float IncomingPps => _instance._incomingPps;
        public static float OutgoingPps => _instance._outgoingPps;
        public static int IncomingCount => _instance._incomingCount;
        public static int OutgoingCount => _instance._outgoingCount;
        public static float IncomingBandwidth
        {
            get
            {
                var inst = _instance;
                float sum = 0;
                for (int i = 0; i < BW_HISTORY_SECONDS; i++)
                    sum += inst._combInHistory[(inst._combHistoryIdx - 1 - i + BW_HISTORY_SECONDS) % BW_HISTORY_SECONDS];
                return sum / BW_HISTORY_SECONDS;
            }
        }
        public static float OutgoingBandwidth
        {
            get
            {
                var inst = _instance;
                float sum = 0;
                for (int i = 0; i < BW_HISTORY_SECONDS; i++)
                    sum += inst._combOutHistory[(inst._combHistoryIdx - 1 - i + BW_HISTORY_SECONDS) % BW_HISTORY_SECONDS];
                return sum / BW_HISTORY_SECONDS;
            }
        }

        public void Toggle()
        {
            showWindow = !showWindow;
        }

        public void ShowWindow()
        {
            if (!showWindow) return;
            if (ImGui.Begin("Packet Tracker", ref showWindow))
            {
                DrawContent();
            }
            ImGui.End();
        }

        public void ShowInTab()
        {
            DrawContent();
        }

        private void DrawContent()
        {
            if (!MultiplayerSession.InActiveSession)
            {
                if (_incomingCount > 0 || _outgoingCount > 0 || _traffic.EntryCount > 0)
                    Clear();
                ImGui.TextDisabled("Not in a session!");
                return;
            }

            CalculatePps();

            // Top bar
            float lw = ImGui.GetContentRegionAvail().x;
            ImGui.TextColored(new Vector4(0.3f, 1f, 0.3f, 1f),
                $"{IncomingPps:F1}/s");
            ImGui.SameLine();
            ImGui.TextColored(new Vector4(1f, 0.6f, 0.2f, 1f),
                $"{OutgoingPps:F1}/s");
            ImGui.SameLine();
            float totalBwSec = IncomingBandwidth + OutgoingBandwidth;
            ImGui.Text($"  {Utils.FormatBytes((long)totalBwSec)}/s");
            ImGui.SameLine();
            ImGui.Text($"  Tracked: {_incomingCount + _outgoingCount}");
            float buttonsW = ImGui.CalcTextSize("Resume").x + ImGui.CalcTextSize("Clear").x + 40;
            ImGui.SameLine(lw - buttonsW);
            if (ImGui.Button(_paused ? "Resume" : "Pause"))
                _paused = !_paused;
            ImGui.SameLine();
            if (ImGui.Button("Clear"))
                Clear();
            ImGui.Separator();

            if (ImGui.BeginTabBar("PacketTrackerTabs"))
            {
                if (ImGui.BeginTabItem("Rates"))
                {
                    DrawRatesTab();
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("Modes"))
                {
                    DrawModesTab();
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("Incoming"))
                {
                    DrawIncomingTab();
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("Outgoing"))
                {
                    DrawOutgoingTab();
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("Bandwidth"))
                {
                    DrawBandwidth();
                    ImGui.EndTabItem();
                }

                ImGui.EndTabBar();
            }

            ImGui.Separator();
            DrawInspectWindows();
        }

        private static float AvgRecent(TypeBw b)
        {
            float sum = 0;
            for (int i = 0; i < BW_HISTORY_SECONDS; i++)
            {
                float v = b.History[(b.HistoryIdx - 1 - i + BW_HISTORY_SECONDS) % BW_HISTORY_SECONDS];
                sum += v;
            }
            return sum / BW_HISTORY_SECONDS;
        }

        private void DrawRatesTab()
        {
            var rows = _traffic.Snapshot(Time.realtimeSinceStartup);
            var modes = CollectModeLabels(rows);

            ImGui.InputText("Filter##RateFilter", ref _rateFilter, 128);
            ImGui.SameLine();
            DrawModeFilterCombo("RateModeFilter", ref _rateModeFilter, modes);
            ImGui.Separator();

            int shown = 0;
            if (ImGui.BeginTable("packet_rate_table", 7,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable,
                new Vector2(0, 280)))
            {
                SetupTrafficColumns();

                for (int i = 0; i < rows.Count; i++)
                {
                    var entry = rows[i];
                    if (!MatchesTrafficFilter(entry, _rateFilter, _rateModeFilter))
                        continue;

                    shown++;
                    DrawTrafficRow(entry);
                }

                if (shown == 0)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextDisabled(rows.Count == 0 ? "No packets tracked yet." : "No rows match filter.");
                }

                ImGui.EndTable();
            }
        }

        private void DrawModesTab()
        {
            var rows = _traffic.Snapshot(Time.realtimeSinceStartup);
            var modes = CollectModeLabels(rows);

            ImGui.SetNextItemWidth(110);
            string[] directions = { "Both", "Incoming", "Outgoing" };
            ImGui.Combo("Direction##ModesDirection", ref _modesDirection, directions, directions.Length);
            ImGui.SameLine();
            DrawModeFilterCombo("ModesModeFilter", ref _modesModeFilter, modes);
            ImGui.SameLine();
            ImGui.InputText("Filter##ModesFilter", ref _modesTextFilter, 128);
            ImGui.Separator();

            BuildModeSummaries(rows);
            ImGui.Text("By Send Mode");
            ImGui.Separator();

            int totalCounts = 0;
            for (int i = 0; i < _modeSummaryRows.Count; i++)
                totalCounts += _modeSummaryRows[i].InTotal + _modeSummaryRows[i].OutTotal;

            if (ImGui.BeginTable("mode_summary_table", 5,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable,
                new Vector2(0, 180)))
            {
                ImGui.TableSetupColumn("Mode", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("In/s", ImGuiTableColumnFlags.WidthFixed, 60);
                ImGui.TableSetupColumn("Out/s", ImGuiTableColumnFlags.WidthFixed, 60);
                ImGui.TableSetupColumn("Total", ImGuiTableColumnFlags.WidthFixed, 75);
                ImGui.TableSetupColumn("Share", ImGuiTableColumnFlags.WidthFixed, 65);
                ImGui.TableHeadersRow();

                for (int i = 0; i < _modeSummaryRows.Count; i++)
                {
                    var summary = _modeSummaryRows[i];
                    ImGui.TableNextRow();

                    ImGui.TableNextColumn();
                    ImGui.PushID(summary.Label);
                    Vector4 color = summary.Inferred
                        ? new Vector4(0.85f, 0.75f, 0.35f, 1f)
                        : new Vector4(0.85f, 0.85f, 1f, 1f);
                    ImGui.PushStyleColor(ImGuiCol.Text, color);
                    if (ImGui.Selectable(summary.Label, _modesModeFilter == summary.Label, ImGuiSelectableFlags.SpanAllColumns))
                        _modesModeFilter = _modesModeFilter == summary.Label ? string.Empty : summary.Label;
                    ImGui.PopStyleColor();
                    if (summary.Inferred && ImGui.IsItemHovered())
                        ImGui.SetTooltip("Declared OxySync send mode (inferred; send mode is not serialized on the wire).");
                    ImGui.PopID();

                    ImGui.TableNextColumn();
                    DrawCountCell(summary.InPerSecond, new Vector4(0.3f, 1f, 0.3f, 1f));

                    ImGui.TableNextColumn();
                    DrawCountCell(summary.OutPerSecond, new Vector4(1f, 0.6f, 0.2f, 1f));

                    ImGui.TableNextColumn();
                    ImGui.Text((summary.InTotal + summary.OutTotal).ToString());

                    ImGui.TableNextColumn();
                    int modeTotal = summary.InTotal + summary.OutTotal;
                    float share = totalCounts > 0 ? (float)modeTotal / totalCounts : 0f;
                    ImGui.TextUnformatted($"{share * 100f:F1}%");
                }

                if (_modeSummaryRows.Count == 0)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextDisabled("No send mode data yet.");
                }

                ImGui.EndTable();
            }

            ImGui.Text("Packets using selected mode");
            ImGui.Separator();

            int shown = 0;
            if (ImGui.BeginTable("mode_detail_table", 7,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable,
                new Vector2(0, 280)))
            {
                SetupTrafficColumns();

                for (int i = 0; i < rows.Count; i++)
                {
                    var entry = rows[i];
                    if (!MatchesTrafficFilter(entry, _modesTextFilter, _modesModeFilter))
                        continue;
                    if (!MatchesDirection(entry, _modesDirection))
                        continue;

                    shown++;
                    DrawTrafficRow(entry);
                }

                if (shown == 0)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextDisabled(rows.Count == 0 ? "No packets tracked yet." : "No rows match filter.");
                }

                ImGui.EndTable();
            }
        }

        private void DrawIncomingTab()
        {
            ImGui.InputText("Filter##InFilter", ref incoming_filter, 64);
            ImGui.Separator();
            DrawTable("in_table", _incomingBuf, _incomingHead, _incomingCount, incoming_filter, ref _inPage);
        }

        private void DrawOutgoingTab()
        {
            ImGui.InputText("Filter##OutFilter", ref outgoing_filter, 64);
            ImGui.SameLine();
            DrawModeFilterCombo("OutgoingModeFilter", ref _outgoingModeFilter, GetOutgoingModes());
            ImGui.Separator();
            DrawTable("out_table", _outgoingBuf, _outgoingHead, _outgoingCount,
                outgoing_filter, ref _outPage, showMode: true, modeFilter: _outgoingModeFilter);
        }

        private static void SetupTrafficColumns()
        {
            ImGui.TableSetupColumn("Source", ImGuiTableColumnFlags.WidthFixed, 140);
            ImGui.TableSetupColumn("Behaviour / Origin", ImGuiTableColumnFlags.WidthFixed, 190);
            ImGui.TableSetupColumn("Packet / RPC", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Mode", ImGuiTableColumnFlags.WidthFixed, 130);
            ImGui.TableSetupColumn("In/s", ImGuiTableColumnFlags.WidthFixed, 50);
            ImGui.TableSetupColumn("Out/s", ImGuiTableColumnFlags.WidthFixed, 50);
            ImGui.TableSetupColumn("Total", ImGuiTableColumnFlags.WidthFixed, 65);
            ImGui.TableHeadersRow();
        }

        private static void DrawTrafficRow(PacketTrafficTracker.TrafficEntry entry)
        {
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            Vector4 sourceColor = entry.Category == PacketTrafficTracker.SourceCategory.OxyRecon
                ? new Vector4(0.35f, 0.9f, 1f, 1f)
                : entry.Category == PacketTrafficTracker.SourceCategory.OxySync
                    ? new Vector4(0.5f, 1f, 0.55f, 1f)
                    : new Vector4(0.85f, 0.85f, 0.85f, 1f);
            ImGui.TextColored(sourceColor, entry.SourceLabel);

            ImGui.TableNextColumn();
            ImGui.Text(entry.BehaviourLabel);

            ImGui.TableNextColumn();
            ImGui.Text(entry.PacketLabel);

            ImGui.TableNextColumn();
            DrawModeCell(entry.ModeLabel, entry.ModeIsInferred);

            ImGui.TableNextColumn();
            DrawCountCell(entry.InPerSecond, new Vector4(0.3f, 1f, 0.3f, 1f));

            ImGui.TableNextColumn();
            DrawCountCell(entry.OutPerSecond, new Vector4(1f, 0.6f, 0.2f, 1f));

            ImGui.TableNextColumn();
            ImGui.Text((entry.InTotal + entry.OutTotal).ToString());
        }

        private static void DrawCountCell(int count, Vector4 color)
        {
            if (count > 0)
                ImGui.TextColored(color, count.ToString());
            else
                ImGui.TextDisabled("0");
        }

        private static void DrawModeCell(string label, bool inferred)
        {
            Vector4 color = inferred
                ? new Vector4(0.85f, 0.75f, 0.35f, 1f)
                : new Vector4(0.8f, 0.8f, 1f, 1f);
            ImGui.TextColored(color, label);
            if (inferred && ImGui.IsItemHovered())
                ImGui.SetTooltip("Declared OxySync send mode (inferred; send mode is not serialized on the wire).");
        }

        private void BuildModeSummaries(IReadOnlyList<PacketTrafficTracker.TrafficEntry> rows)
        {
            _modeSummaryScratch.Clear();
            _modeSummaryRows.Clear();

            bool includeIn = _modesDirection != 2;
            bool includeOut = _modesDirection != 1;

            for (int i = 0; i < rows.Count; i++)
            {
                var entry = rows[i];
                if (!MatchesTrafficText(entry, _modesTextFilter))
                    continue;
                if (!includeIn && entry.OutTotal == 0)
                    continue;
                if (!includeOut && entry.InTotal == 0)
                    continue;

                if (!_modeSummaryScratch.TryGetValue(entry.ModeLabel, out var summary))
                {
                    summary = new ModeSummary
                    {
                        Label = entry.ModeLabel,
                        Inferred = entry.ModeIsInferred,
                    };
                    _modeSummaryScratch[entry.ModeLabel] = summary;
                    _modeSummaryRows.Add(summary);
                }

                if (includeIn)
                {
                    summary.InPerSecond += entry.InPerSecond;
                    summary.InTotal += entry.InTotal;
                }
                if (includeOut)
                {
                    summary.OutPerSecond += entry.OutPerSecond;
                    summary.OutTotal += entry.OutTotal;
                }
            }

            _modeSummaryRows.Sort((a, b) =>
            {
                int result = (b.InPerSecond + b.OutPerSecond).CompareTo(a.InPerSecond + a.OutPerSecond);
                if (result != 0) return result;
                result = (b.InTotal + b.OutTotal).CompareTo(a.InTotal + a.OutTotal);
                if (result != 0) return result;
                return string.CompareOrdinal(a.Label, b.Label);
            });
        }

        private static List<string> CollectModeLabels(IReadOnlyList<PacketTrafficTracker.TrafficEntry> rows)
        {
            var modes = new List<string>();
            for (int i = 0; i < rows.Count; i++)
            {
                string label = rows[i].ModeLabel;
                if (!modes.Contains(label))
                    modes.Add(label);
            }
            modes.Sort(StringComparer.Ordinal);
            return modes;
        }

        private static void DrawModeFilterCombo(string id, ref string filter, List<string> modes)
        {
            if (!string.IsNullOrEmpty(filter) && !modes.Contains(filter))
                filter = string.Empty;

            string preview = string.IsNullOrEmpty(filter) ? "All modes" : filter;
            ImGui.SetNextItemWidth(180);
            if (ImGui.BeginCombo("Mode##" + id, preview))
            {
                if (ImGui.Selectable("All modes", string.IsNullOrEmpty(filter)))
                    filter = string.Empty;

                for (int i = 0; i < modes.Count; i++)
                {
                    if (ImGui.Selectable(modes[i], filter == modes[i]))
                        filter = modes[i];
                }

                ImGui.EndCombo();
            }
        }

        private List<string> GetOutgoingModes()
        {
            float now = Time.realtimeSinceStartup;
            if (now - _outgoingModesCacheTime >= 1f)
            {
                _outgoingModesCacheTime = now;
                _outgoingModesCache.Clear();
                for (int i = 0; i < _outgoingCount; i++)
                {
                    var entry = BufferGet(_outgoingBuf, _outgoingHead, _outgoingCount, i);
                    string label = GetRawModeLabel(entry);
                    if (!_outgoingModesCache.Contains(label))
                        _outgoingModesCache.Add(label);
                }
                _outgoingModesCache.Sort(StringComparer.Ordinal);
            }
            return _outgoingModesCache;
        }

        private static string GetRawModeLabel(PacketTrackData entry)
        {
            return entry.HasSendMode
                ? PacketTrafficTracker.FormatSendMode(entry.SendMode)
                : "Unknown";
        }

        private static bool MatchesTrafficFilter(PacketTrafficTracker.TrafficEntry entry, string textFilter, string modeFilter)
        {
            if (!string.IsNullOrEmpty(modeFilter) && entry.ModeLabel != modeFilter)
                return false;
            return MatchesTrafficText(entry, textFilter);
        }

        private static bool MatchesTrafficText(PacketTrafficTracker.TrafficEntry entry, string filter)
        {
            if (string.IsNullOrEmpty(filter))
                return true;
            return ContainsIgnoreCase(entry.SourceLabel, filter)
                || ContainsIgnoreCase(entry.BehaviourLabel, filter)
                || ContainsIgnoreCase(entry.PacketLabel, filter)
                || ContainsIgnoreCase(entry.ModeLabel, filter);
        }

        private static bool MatchesDirection(PacketTrafficTracker.TrafficEntry entry, int direction)
        {
            if (direction == 1)
                return entry.InTotal > 0 || entry.InPerSecond > 0;
            if (direction == 2)
                return entry.OutTotal > 0 || entry.OutPerSecond > 0;
            return true;
        }

        private static bool ContainsIgnoreCase(string value, string filter)
        {
            return !string.IsNullOrEmpty(value)
                && value.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public void DrawBandwidth()
        {
            string[] views = { "Combined", "Incoming", "Outgoing" };
            ImGui.Combo("View", ref _bwView, views, views.Length);
            ImGui.Separator();

            var combined = new Dictionary<string, TypeBw>();
            void Merge(Dictionary<string, TypeBw> src)
            {
                foreach (var kv in src)
                {
                    if (!combined.TryGetValue(kv.Key, out var c))
                        combined[kv.Key] = c = new TypeBw { Name = kv.Key };
                    c.TotalBytes += kv.Value.TotalBytes;
                    c.TotalCount += kv.Value.TotalCount;
                    for (int i = 0; i < BW_HISTORY_SECONDS; i++)
                        c.History[i] += kv.Value.History[i];
                }
            }

            List<TypeBw> items;
            if (_bwView == 0)
            {
                Merge(_inBw); Merge(_outBw);
                items = combined.Values.ToList();
            }
            else if (_bwView == 1)
                items = _inBw.Values.ToList();
            else
                items = _outBw.Values.ToList();

            if (items.Count == 0)
            {
                ImGui.TextDisabled("No bandwidth data yet.");
                return;
            }

            items.Sort((a, b) => -a.TotalBytes.CompareTo(b.TotalBytes));

            long grandTotal = items.Sum(i => i.TotalBytes);
            float totalRecentBw = items.Sum(i => AvgRecent(i));
            float totalLifeBw = items.Sum(i => i.TotalBytes) / Mathf.Max(0.1f, Time.realtimeSinceStartup);

            ImGui.Text($"Total: {Utils.FormatBytes((long)totalRecentBw)}/s  |  All time: {Utils.FormatBytes(grandTotal)}");
            ImGui.Spacing();

            float availW = ImGui.GetContentRegionAvail().x;
            if (ImGui.BeginTable("bw_table", 5,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY,
                new Vector2(0, 300)))
            {
                ImGui.TableSetupColumn("Packet Type", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("Share", ImGuiTableColumnFlags.WidthFixed, 55);
                ImGui.TableSetupColumn("Bandwidth", ImGuiTableColumnFlags.WidthFixed, 100);
                ImGui.TableSetupColumn("Pkts/s", ImGuiTableColumnFlags.WidthFixed, 55);
                ImGui.TableSetupColumn("Avg Size", ImGuiTableColumnFlags.WidthFixed, 60);
                ImGui.TableHeadersRow();

                long maxBytes = items[0].TotalBytes;
                float elapsed = Mathf.Max(0.1f, Time.realtimeSinceStartup);
                foreach (var item in items)
                {
                    float curBw = AvgRecent(item);
                    if (curBw <= 0f)
                        curBw = item.TotalBytes / elapsed;

                    float share = totalRecentBw > 0
                        ? AvgRecent(item) / totalRecentBw
                        : (grandTotal > 0 ? (float)item.TotalBytes / grandTotal : 0);

                    float curPps = item.TotalCount / elapsed;
                    int avgSize = item.TotalCount > 0 ? (int)(item.TotalBytes / item.TotalCount) : 0;

                    ImGui.TableNextRow();
                    var rowMin = ImGui.GetCursorScreenPos();

                    ImGui.TableNextColumn();
                    ImGui.Text(item.Name);

                    ImGui.TableNextColumn();
                    float sharePercent = share * 100;
                    ImGui.TextUnformatted($"{sharePercent:F1}%");

                    ImGui.TableNextColumn();
                    ImGui.Text(Utils.FormatBytes((long)curBw) + "/s");

                    ImGui.TableNextColumn();
                    ImGui.Text($"{curPps:F1}");

                    ImGui.TableNextColumn();
                    ImGui.Text(Utils.FormatBytes(avgSize));

                    // Bar overlay on the row
                    if (maxBytes > 0)
                    {
                        var dl = ImGui.GetWindowDrawList();
                        var rowMax = ImGui.GetItemRectMax();
                        float barW = (float)item.TotalBytes / maxBytes * (availW - 10);
                        uint col = ImGui.GetColorU32(new Vector4(0.3f, 0.6f, 1f, 0.25f));
                        dl.AddRectFilled(
                            new Vector2(rowMin.x, rowMin.y),
                            new Vector2(rowMin.x + barW, rowMax.y),
                            col);
                    }
                }
                ImGui.EndTable();
            }

            // Capture display snapshots periodically (don't touch live History)
            _bwSnapshotTimer += ImGui.GetIO().DeltaTime;
            if (_bwSnapshotTimer >= BW_SNAPSHOT_INTERVAL)
            {
                _bwSnapshotTimer = 0f;
                _bwSnapshots.Clear();
                float[] snap = new float[BW_HISTORY_SECONDS];
                foreach (var item in items)
                {
                    for (int i = 0; i < BW_HISTORY_SECONDS; i++)
                        snap[i] = item.History[(item.HistoryIdx + i) % BW_HISTORY_SECONDS];
                    _bwSnapshots[item.Name] = (float[])snap.Clone();
                }
            }

            // Mini bandwidth-over-time sparklines for top 5
            ImGui.Spacing();
            ImGui.Text("Bandwidth history (last 60s)");
            ImGui.Separator();

            // This shit just kinda broke atm
            var top5 = items.Take(5).ToList();
            float totalW = ImGui.GetContentRegionAvail().x;
            float sparkH = 40;

            float[] chrono = new float[BW_HISTORY_SECONDS];
            foreach (var item in top5)
            {
                float[] src;
                if (!_bwSnapshots.TryGetValue(item.Name, out src))
                {
                    for (int i = 0; i < BW_HISTORY_SECONDS; i++)
                        chrono[i] = item.History[(item.HistoryIdx + i) % BW_HISTORY_SECONDS];
                    src = chrono;
                }

                float peak = 0f, sum = 0;
                for (int i = 0; i < BW_HISTORY_SECONDS; i++)
                {
                    if (src[i] > peak) peak = src[i];
                    sum += src[i];
                }
                float avg = sum / BW_HISTORY_SECONDS;
                float scaleMax = Mathf.Max(peak * 1.1f, 1f);

                string overlay = $"{Utils.FormatBytes((long)avg)}/s  pk: {Utils.FormatBytes((long)peak)}/s";
                ImGui.PlotLines($"##bw_{item.Name}", ref src[0], BW_HISTORY_SECONDS, 0,
                    overlay, 0f, scaleMax, new Vector2(totalW, sparkH));
                ImGui.TextColored(new Vector4(0.7f, 0.7f, 0.7f, 1f),
                    $"{item.Name}  -  {overlay}");
            }
        }

        private void OpenInspectWindow(PacketTrackData data)
        {
            _inspectWindows.RemoveAll(w => !w.Open);
            _inspectWindows.Add(new InspectWindowState
            {
                Id = _nextWindowId++,
                Data = data,
                Open = true
            });
        }

        private void DrawInspectWindows()
        {
            _inspectWindows.RemoveAll(w => !w.Open);
            foreach (var win in _inspectWindows)
            {
                if (!win.Open) continue;
                var data = win.Data;
                if (data.packet == null) { win.Open = false; continue; }

                var type = data.packet.GetType();
                string title = $"{type.Name}##inspect_{win.Id}";

                if (ImGui.Begin(title, ref win.Open))
                {
                    string header = $"Track ID: {data.TrackId}  |  Size: {Utils.FormatBytes(data.size)}";
                    if (data.HasSendMode)
                        header += $"  |  Mode: {GetRawModeLabel(data)}";
                    var netIdField = type.GetFields(BindingFlags.Public | BindingFlags.Instance)
                        .FirstOrDefault(f => f.Name.Equals("NetID", StringComparison.OrdinalIgnoreCase));
                    if (netIdField != null)
                    {
                        try
                        {
                            int netId = (int)netIdField.GetValue(data.packet);
                            if (NetworkIdentityRegistry.TryGet(netId, out var identity))
                                header += $"  |  Network Object: {string.Format(global::STRINGS.UI.StripLinkFormatting(identity.gameObject.name))}";
                            else
                                header += "  |  Network Object: ~";
                        }
                        catch { header += "  |  Network Object: ~"; }
                    }
                    ImGui.TextDisabled(header);
                    string sourceDescription = _traffic.Describe(data.packet);
                    if (!string.IsNullOrEmpty(sourceDescription))
                        ImGui.TextDisabled($"Source: {sourceDescription}");
                    ImGui.Separator();

                    var ifaces = type.GetInterfaces()
                        .Where(i => i != typeof(IPacket))
                        .Select(i => i.Name)
                        .ToList();
                    if (ifaces.Count > 0)
                        ImGui.TextColored(new Vector4(0.7f, 0.7f, 0.7f, 1f),
                            $"Implements: {string.Join(", ", ifaces)}");
                    ImGui.Spacing();

                    if (ImGui.BeginTable("pf", 4,
                        ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY))
                    {
                        ImGui.TableSetupColumn("Field", ImGuiTableColumnFlags.WidthStretch);
                        ImGui.TableSetupColumn("Type", ImGuiTableColumnFlags.WidthFixed, 160);
                        ImGui.TableSetupColumn("Size", ImGuiTableColumnFlags.WidthFixed, 50);
                        ImGui.TableSetupColumn("Value", ImGuiTableColumnFlags.WidthStretch);
                        ImGui.TableHeadersRow();

                        var fields = type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                            .OrderBy(f => f.Name)
                            .ToList();

                        if (fields.Count == 0)
                        {
                            ImGui.TableNextRow();
                            ImGui.TableNextColumn();
                            ImGui.TextDisabled("(no public instance fields)");
                        }

                        foreach (var field in fields)
                        {
                            ImGui.TableNextRow();
                            ImGui.TableNextColumn();
                            if (field.IsPublic)
                                ImGui.Text(field.Name);
                            else
                                ImGui.TextColored(new Vector4(0.55f, 0.55f, 0.55f, 1f), field.Name);
                            ImGui.TableNextColumn();
                            try
                            {
                                object val = field.GetValue(data.packet);
                                string typeName = GetFriendlyTypeName(field.FieldType, val);
                                ImGui.Text(typeName);
                                if (ImGui.IsItemHovered() && typeName.Length > 15)
                                    ImGui.SetTooltip(typeName);
                                ImGui.TableNextColumn();
                                ImGui.Text(GetFieldSizeHint(val, field.FieldType));
                                ImGui.TableNextColumn();
                                bool isList = field.FieldType.IsGenericType
                                    && field.FieldType.GetGenericTypeDefinition() == typeof(List<>);
                                bool isArr = field.FieldType.IsArray;
                                bool isDict = field.FieldType.IsGenericType
                                    && field.FieldType.GetGenericTypeDefinition() == typeof(Dictionary<,>);

                                if ((isList || isArr) && val != null)
                                {
                                    var list = (System.Collections.IList)val;
                                    int count = list.Count;
                                    string label = isList ? $"[Count: {count}]" : $"[Length: {count}]";
                                    bool expanded = win.ExpandedFields.Contains(field.Name);
                                    if (ImGui.Selectable(label, expanded))
                                    {
                                        if (expanded) win.ExpandedFields.Remove(field.Name);
                                        else win.ExpandedFields.Add(field.Name);
                                    }

                                    if (expanded)
                                    {
                                        int maxShow = Math.Min(count, 100);
                                        Type elemType = isList
                                            ? field.FieldType.GetGenericArguments()[0]
                                            : field.FieldType.GetElementType();
                                        for (int i = 0; i < maxShow; i++)
                                        {
                                            ImGui.TableNextRow();
                                            ImGui.TableNextColumn();
                                            ImGui.Text($"  [{i}]");
                                            ImGui.TableNextColumn();
                                            try
                                            {
                                                object elemVal = list[i];
                                                string elemTypeName = GetFriendlyTypeName(elemType, elemVal);
                                                ImGui.Text(elemTypeName);
                                                if (ImGui.IsItemHovered() && elemTypeName.Length > 15)
                                                    ImGui.SetTooltip(elemTypeName);
                                                ImGui.TableNextColumn();
                                                ImGui.Text(GetFieldSizeHint(elemVal, elemType));
                                                ImGui.TableNextColumn();
                                                ImGui.Text(FormatFieldValue(elemVal, elemType));
                                            }
                                            catch
                                            {
                                                ImGui.TextDisabled("?");
                                            }
                                        }
                                        if (count > maxShow)
                                        {
                                            ImGui.TableNextRow();
                                            ImGui.TableNextColumn();
                                            ImGui.Text($"  ... and {count - maxShow} more");
                                        }
                                    }
                                }
                                else if (isDict && val != null)
                                {
                                    var dict = (System.Collections.IDictionary)val;
                                    int count = dict.Count;
                                    bool expanded = win.ExpandedFields.Contains(field.Name);
                                    if (ImGui.Selectable($"[Count: {count}]", expanded))
                                    {
                                        if (expanded) win.ExpandedFields.Remove(field.Name);
                                        else win.ExpandedFields.Add(field.Name);
                                    }

                                    if (expanded)
                                    {
                                        int maxShow = Math.Min(count, 100);
                                        Type keyType = field.FieldType.GetGenericArguments()[0];
                                        Type valType = field.FieldType.GetGenericArguments()[1];
                                        int shown = 0;
                                        foreach (System.Collections.DictionaryEntry entry in dict)
                                        {
                                            if (shown >= maxShow) break;
                                            ImGui.TableNextRow();
                                            ImGui.TableNextColumn();
                                            ImGui.Text($"  [{FormatFieldValue(entry.Key, keyType)}]");
                                            ImGui.TableNextColumn();
                                            try
                                            {
                                                string valTypeName = GetFriendlyTypeName(valType, entry.Value);
                                                ImGui.Text(valTypeName);
                                                if (ImGui.IsItemHovered() && valTypeName.Length > 15)
                                                    ImGui.SetTooltip(valTypeName);
                                                ImGui.TableNextColumn();
                                                ImGui.Text(GetFieldSizeHint(entry.Value, valType));
                                                ImGui.TableNextColumn();
                                                ImGui.Text(FormatFieldValue(entry.Value, valType));
                                            }
                                            catch
                                            {
                                                ImGui.TextDisabled("?");
                                            }
                                            shown++;
                                        }
                                        if (count > maxShow)
                                        {
                                            ImGui.TableNextRow();
                                            ImGui.TableNextColumn();
                                            ImGui.Text($"  ... and {count - maxShow} more");
                                        }
                                    }
                                }
                                else
                                {
                                    ImGui.Text(FormatFieldValue(val, field.FieldType));
                                }
                            }
                            catch
                            {
                                ImGui.TextDisabled("?");
                            }
                        }
                        ImGui.EndTable();
                    }
                }
                ImGui.End();
            }
        }

        private void DrawTable(string id, PacketTrackData[] buf, int head, int count, string filter, ref int page,
            bool showMode = false, string modeFilter = null)
        {
            bool hasFilter = !string.IsNullOrEmpty(filter);
            bool hasModeFilter = !string.IsNullOrEmpty(modeFilter);
            List<int> matchedIndices = null;
            bool filtered = hasFilter || hasModeFilter;
            int visibleCount;

            if (filtered)
            {
                matchedIndices = new List<int>(Math.Min(count, 256));
                for (int i = 0; i < count; i++)
                {
                    var entry = BufferGet(buf, head, count, i);
                    string modeLabel = GetRawModeLabel(entry);
                    if (hasModeFilter && modeLabel != modeFilter)
                        continue;

                    if (hasFilter)
                    {
                        string typeName = entry.packet.GetType().Name;
                        string idStr = entry.packet.GetType().GetHashCode().ToString();
                        if (typeName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0
                            && idStr.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0
                            && modeLabel.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            continue;
                        }
                    }

                    matchedIndices.Add(i);
                }
                visibleCount = matchedIndices.Count;
            }
            else
            {
                visibleCount = count;
            }

            int totalPages = Math.Max(1, (visibleCount + _pageSize - 1) / _pageSize);
            page = Math.Clamp(page, 0, totalPages - 1);

            int columnCount = showMode ? 5 : 4;
            if (ImGui.BeginTable(id, columnCount,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY,
                new Vector2(0, 350)))
            {
                ImGui.TableSetupColumn("#", ImGuiTableColumnFlags.WidthFixed, 32);
                ImGui.TableSetupColumn("Packet Type", ImGuiTableColumnFlags.WidthStretch);
                if (showMode)
                    ImGui.TableSetupColumn("Mode", ImGuiTableColumnFlags.WidthFixed, 140);
                ImGui.TableSetupColumn("Size", ImGuiTableColumnFlags.WidthFixed, 60);
                ImGui.TableSetupColumn("Age", ImGuiTableColumnFlags.WidthFixed, 50);
                ImGui.TableHeadersRow();

                int startIdx = page * _pageSize;
                int endIdx = Math.Min(startIdx + _pageSize, visibleCount);

                for (int idx = startIdx; idx < endIdx; idx++)
                {
                    int i = filtered ? matchedIndices[idx] : idx;
                    var entry = BufferGet(buf, head, count, i);
                    DrawRow(entry, count - i, showMode);
                }

                ImGui.EndTable();
            }

            // Page navigation
            if (visibleCount > _pageSize)
            {
                if (ImGui.Button("< Prev") && page > 0)
                    page--;
                ImGui.SameLine();
                ImGui.Text($"  Page {page + 1}/{totalPages}  ({Math.Min(_pageSize, visibleCount - page * _pageSize)} entries)  ");
                ImGui.SameLine();
                if (ImGui.Button("Next >") && page < totalPages - 1)
                    page++;

                ImGui.SameLine();
                if (ImGui.SmallButton("Latest"))
                    page = 0;
                ImGui.SameLine();
                if (ImGui.SmallButton("Oldest"))
                    page = totalPages - 1;
            }
        }

        private void DrawRow(PacketTrackData entry, int index, bool showMode = false)
        {
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            ImGui.TextDisabled($"{index + 1}");

            ImGui.TableNextColumn();
            ImGui.PushID(entry.TrackId);
            if (ImGui.Selectable(entry.packet.GetType().Name, false, ImGuiSelectableFlags.SpanAllColumns))
                OpenInspectWindow(entry);
            ImGui.PopID();

            if (showMode)
            {
                ImGui.TableNextColumn();
                ImGui.Text(GetRawModeLabel(entry));
            }

            ImGui.TableNextColumn();
            ImGui.Text(Utils.FormatBytes(entry.size));

            ImGui.TableNextColumn();
            float age = Time.realtimeSinceStartup - entry.Timestamp;
            if (age < 1f)
                ImGui.TextColored(new Vector4(0.3f, 1f, 0.3f, 1f), $"{age * 1000:F0}ms");
            else if (age < 60f)
                ImGui.Text($"{age:F1}s");
            else
                ImGui.Text($"{age / 60:F1}m");
        }

        private static string GetFriendlyTypeName(Type type)
        {
            if (type.IsGenericType)
            {
                var name = type.GetGenericTypeDefinition().Name;
                name = name.Substring(0, name.IndexOf('`'));
                var args = string.Join(", ", type.GetGenericArguments().Select(t => GetFriendlyTypeName(t)));
                return $"{name}<{args}>";
            }
            if (type.IsEnum) return "enum";
            return type.Name;
        }

        private static string GetFriendlyTypeName(Type type, object val)
        {
            if (type == typeof(Variant))
                return $"Variant ({((Variant)val).Type})";
            return GetFriendlyTypeName(type);
        }

        private static string GetFieldSizeHint(Type type)
        {
            if (type == typeof(bool) || type == typeof(byte) || type == typeof(sbyte)) return "1";
            if (type == typeof(short) || type == typeof(ushort))                   return "2";
            if (type == typeof(int) || type == typeof(uint) || type == typeof(float)) return "4";
            if (type == typeof(long) || type == typeof(ulong) || type == typeof(double)) return "8";
            if (type == typeof(Vector2))  return "8";
            if (type == typeof(Vector3))  return "12";
            if (type == typeof(Vector4) || type == typeof(Quaternion)) return "16";
            if (type == typeof(Color))    return "16";
            if (type == typeof(string))   return "~";
            if (type.IsEnum) return GetFieldSizeHint(Enum.GetUnderlyingType(type));
            if (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(List<>) || type.GetGenericTypeDefinition() == typeof(Dictionary<,>))) return "~";
            if (type.IsArray)  return "~";
            if (type == typeof(Variant)) return "~";
            if (!type.IsValueType) return "~";
            return "?";
        }

        private static string GetFieldSizeHint(object val, Type type)
        {
            if (type == typeof(Variant))
            {
                var v = (Variant)val;
                return v.Type switch
                {
                    Variant.TypeCode.Float   => "4",
                    Variant.TypeCode.Int     => "4",
                    Variant.TypeCode.Byte    => "1",
                    Variant.TypeCode.String  => "~",
                    Variant.TypeCode.Boolean => "1",
                    Variant.TypeCode.Vector3 => "12",
                    Variant.TypeCode.Vector2 => "8",
                    Variant.TypeCode.ByteArray => "~",
                    _ => "?"
                };
            }
            return GetFieldSizeHint(type);
        }

        private static string FormatFieldValue(object val, Type type)
        {
            if (val == null) return "null";
            if (type == typeof(Vector3))
            {
                var v = (Vector3)val;
                return $"({v.x:F3}, {v.y:F3}, {v.z:F3})";
            }
            if (type == typeof(Vector2))
            {
                var v = (Vector2)val;
                return $"({v.x:F3}, {v.y:F3})";
            }
            if (type == typeof(Color))
            {
                var c = (Color)val;
                return $"({c.r:F2}, {c.g:F2}, {c.b:F2}, {c.a:F2})";
            }
            if (type == typeof(string))
            {
                var s = (string)val;
                if (string.IsNullOrEmpty(s)) return "\"\"";
                if (s.Length > 60) return $"\"{s.Substring(0, 60)}...\"";
                return $"\"{s}\"";
            }
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                var list = (System.Collections.IList)val;
                return $"[Count: {list?.Count ?? 0}]";
            }
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>))
            {
                var dict = (System.Collections.IDictionary)val;
                return $"[Count: {dict?.Count ?? 0}]";
            }
            if (type.IsArray)
            {
                var arr = (Array)val;
                return $"[Length: {arr?.Length ?? 0}]";
            }
            if (type == typeof(Variant))
            {
                var v = (Variant)val;
                return v.Type switch
                {
                    Variant.TypeCode.Float   => v.Float.ToString("F4"),
                    Variant.TypeCode.Int     => v.Int.ToString(),
                    Variant.TypeCode.Byte    => v.Byte.ToString(),
                    Variant.TypeCode.String  => $"\"{v.String}\"",
                    Variant.TypeCode.Boolean => v.Boolean.ToString(),
                    Variant.TypeCode.Vector3 => $"({v.Vector3.x:F3}, {v.Vector3.y:F3}, {v.Vector3.z:F3})",
                    Variant.TypeCode.Vector2 => $"({v.Vector2.x:F3}, {v.Vector2.y:F3})",
                    Variant.TypeCode.ByteArray => $"byte[{v.ByteArray?.Length ?? 0}]",
                    _ => $"? ({(byte)v.Type})"
                };
            }
            if (type.IsEnum) return $"{val}";
            return val.ToString() ?? "";
        }
    }
}
