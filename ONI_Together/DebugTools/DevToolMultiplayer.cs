// Keep this to only windows, Mac is not built with the Devtool framework so it doesn't have access to the DevTool class and just crashes
#if DEBUG //OS_WINDOWS || DEBUG

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using ImGuiNET;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Components;
using UnityEngine;
using static STRINGS.UI;
using ONI_Together.Menus;
using ONI_Together.Misc;
using Shared.Profiling;
using System.Text;
using ONI_Together.Patches.ToolPatches;
using ONI_Together.Networking.Transport;
using ONI_Together.Networking.Transport.Lan;
using ONI_Together.Tests;
using static STRINGS.BUILDINGS.PREFABS;
using Steamworks;
using ONI_Together.Networking.Transport.Steamworks;
using ONI_Together.Networking.OxySync;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.OxySync.OxyRecon;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using System.Linq;
using Shared;

namespace ONI_Together.DebugTools
{
    public class DevToolMultiplayer : DevTool
    {
        private Vector2 scrollPos = Vector2.zero;
        DebugConsole console = null;
        PacketTracker packetTracker = null;

        // Player color
        private bool useRandomColor = false;
        private Vector3 playerColor = new Vector3(1f, 1f, 1f);

        // Alert popup
        private bool showRestartPrompt = false;

        // Open player profile
        private ulong? selectedPlayer = null;

        // Network transport
        private int selectedTransportType = 0; // 0 = Steam, 1 = LAN
        private int selectedLanType = 0; // 0 = LiteNetLib
        private string hostIP = "";
        private int hostPort = 7777;
        private string clientIP = "";
        private int clientPort = 7777;
        LanSettings settings_host = new LanSettings();
        LanSettings settings_client = new LanSettings();

        // Unit testing
        private string unitTestSelectedCategory = "All";
        private bool unitTestAutoRun = false;
        private float unitTestAutoRunInterval = 2.0f;
        private float unitTestAutoRunTimer = 0f;

        private readonly OxyReconPanel _oxyReconPanel = new OxyReconPanel();

        // Allocation / GC
        private readonly List<Shared.Profiling.Profiler.AllocationInfo> _allocSnapshot = new();
        private readonly List<AllocationMonitor.GcEvent> _gcEventSnapshot = new();
        private string _allocFilter = string.Empty;
        private int _allocSortColumn = 4;
        private bool _allocSortAscending = false;
        private bool _allocShowZero = false;

        // OxySync
        private string _oxySyncFilter = string.Empty;
        private NetworkBehaviour? _selectedBehaviour = null;
        private int _selectedNetId = int.MinValue;
        private int _oxySyncSelectedWorldIdx = 0;
        private int _oxySyncSelectedTypeIdx = 0;
        private List<string> _oxySyncTypeNames = new() { "All" };
        private string[] _oxySyncWorldOptions = new[] { "All", "Group -1 (Broadcast)" };
        private int[] _oxySyncWorldIds = new[] { -2, -1 };
        private bool _oxySyncShowSyncingOnly = false;
        private int _oxySyncNetIdPage = 0;
        private const int OxySyncNetIdPageSize = 100;

        // OxySync - API (Foreign) behaviours
        private Networking.OxySync.ForeignSyncBehaviour? _oxySyncForeignSelectedBehaviour = null;
        private int _oxySyncForeignSelectedNetId = int.MinValue;
        private int _oxySyncForeignNetIdPage = 0;
        private string _oxySyncForeignFilter = string.Empty;
        private string _oxySyncForeignSourceFilter = string.Empty;
        private int _oxySyncForeignSelectedWorldIdx = 0;
        private int _oxySyncForeignSelectedTypeIdx = 0;
        private List<string> _oxySyncForeignTypeNames = new() { "All" };
        private string[] _oxySyncForeignWorldOptions = new[] { "All", "Group -1 (Broadcast)" };
        private int[] _oxySyncForeignWorldIds = new[] { -2, -1 };
        private bool _oxySyncForeignShowSyncingOnly = false;

        // Independent popout windows
        private struct PopoutWindow
        {
            public int Id;
            public string Title;
            public System.Action Render;
            public bool Open;
        }
        private List<PopoutWindow> _popoutWindows = new();
        private int _nextPopoutId;

        private static readonly string ModDirectory = Path.Combine(
            Path.GetDirectoryName(typeof(DevToolMultiplayer).Assembly.Location),
            "oni_mp.dll"
        );

        public DevToolMultiplayer()
        {
            using var _ = Profiler.Scope();

            Name = "Multiplayer";
            RequiresGameRunning = false;
            console = DebugConsole.Init();
            packetTracker = PacketTracker.Init();

            ColorRGB loadedColor = Configuration.GetClientProperty<ColorRGB>("PlayerColor");
            playerColor = new Vector3(loadedColor.R / 255, loadedColor.G / 255, loadedColor.B / 255);
            useRandomColor = Configuration.GetClientProperty<bool>("UseRandomPlayerColor");

            OnInit += () => Init();
            OnUpdate += () => Update();
            OnUninit += () => UnInit();

            selectedTransportType = Mathf.Clamp(Configuration.Instance.Host.NetworkTransport, 0, 1);
            selectedLanType = 0; // Custom transports are selected from the Custom tab.
            hostIP = Configuration.Instance.Host.LanSettings.Ip;
            hostPort = Configuration.Instance.Host.LanSettings.Port;
            settings_host.Ip = hostIP;
            settings_host.Port = hostPort;

            clientIP = Configuration.Instance.Client.LanSettings.Ip;
            clientPort = Configuration.Instance.Client.LanSettings.Port;
            settings_client.Ip = clientIP;
            settings_client.Port = clientPort;
        }

        void Init()
        {

        }

        void Update()
        {

        }

        void UnInit()
        {

        }

        public override void RenderTo(DevPanel panel)
        {
            using var _ = Profiler.Scope();

            ImGui.BeginChild("ScrollRegion", new Vector2(0, 0), true);

            if (ImGui.BeginTabBar("MultiplayerTabs"))
            {
                if (ImGui.BeginTabItem("General"))
                {
                    DrawGeneralTab();
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("Session"))
                {
                    DrawSessionTab();
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("Network"))
                {
                    DrawNetworkTab();
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("Debug"))
                {
                    DrawDebugTab();
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("Unit Tests"))
                {
                    DrawTestsTab();
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("Console"))
                {
                    DrawConsoleTab();
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("Profiler"))
                {
                    if (ImGui.Button("Open Popout"))
                        OpenPopout("Profiler", () => Profiler.DrawImGuiInline());
                    ImGui.SameLine();
                    DisplayProfilers();
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("GC / Alloc"))
                {
                    long allocBefore = GC.GetAllocatedBytesForCurrentThread();
                    DrawAllocationTab();
                    long allocAfter = GC.GetAllocatedBytesForCurrentThread();
                    AllocationMonitor.ExcludeAllocations(allocAfter - allocBefore);
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("OxySync"))
                {
                    DrawOxySyncTab();
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("OxyRecon"))
                {
                    DrawOxyReconTab();
                    ImGui.EndTabItem();
                }

                ImGui.EndTabBar();
            }

            ImGui.EndChild();

            DrawPopoutWindows();
        }

        private void OpenPopout(string title, System.Action render)
        {
            _popoutWindows.RemoveAll(p => !p.Open);
            _popoutWindows.Add(new PopoutWindow
            {
                Id = _nextPopoutId++,
                Title = title,
                Render = render,
                Open = true
            });
        }

        private void DrawPopoutWindows()
        {
            _popoutWindows.RemoveAll(p => !p.Open);
            for (int i = 0; i < _popoutWindows.Count; i++)
            {
                var pw = _popoutWindows[i];
                if (!pw.Open) continue;
                string id = $"{pw.Title}##popout_{pw.Id}";
                if (ImGui.Begin(id, ref pw.Open))
                {
                    pw.Render();
                }
                ImGui.End();
                _popoutWindows[i] = pw;
            }
        }

        private void DrawGeneralTab()
        {
            using var _ = Profiler.Scope();

            if (ImGui.Button("Open Mod Directory"))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = Path.GetDirectoryName(ModDirectory),
                    UseShellExecute = true
                });
            }

            ImGui.Separator();

            if (ImGui.CollapsingHeader("Player Color", ImGuiTreeNodeFlags.DefaultOpen))
            {
                if (ImGui.Checkbox("Use Random Color", ref useRandomColor))
                    Configuration.SetClientProperty("UseRandomPlayerColor", useRandomColor);

                if (ImGui.ColorPicker3("Color", ref playerColor))
                {
                    Configuration.SetClientProperty("PlayerColor", new ColorRGB
                    {
                        R = (byte)(playerColor.x * 255),
                        G = (byte)(playerColor.y * 255),
                        B = (byte)(playerColor.z * 255),
                    });
                }
            }
        }

        private void DrawSessionTab()
        {
            using var _ = Profiler.Scope();

            if(MultiplayerSession.InActiveSession)
                ImGui.TextColored(new Vector4(0.3f, 1f, 0.3f, 1f), "Multiplayer Active");
            else
                ImGui.TextColored(new Vector4(1f, 0.3f, 0.3f, 1f), "Multiplayer Not Active");
            ImGui.Separator();

            switch (NetworkConfig.transport)
            {
                case NetworkConfig.NetworkTransport.STEAMWORKS:
                    if (ImGui.Button("Create Lobby"))
                    {
                        SteamLobby.CreateLobby(onSuccess: () =>
                        {
                            //SpeedControlScreen.Instance?.Unpause(false);
                            Game.Instance.Trigger(MP_HASHES.OnMultiplayerGameSessionInitialized);
                        });
                    }

                    ImGui.SameLine();
                    if (ImGui.Button("Leave Lobby"))
                        SteamLobby.LeaveLobby();
                    break;
                case NetworkConfig.NetworkTransport.LITENETLIB:
                    if (ImGui.Button("Start Lan"))
                    {
                        MultiplayerSession.Clear();
                        try
                        {
                            DebugConsole.Log("Starting GameServer...");
                            Networking.GameServer.Start();
                            DebugConsole.Log("GameServer started successfully.");
                        }
                        catch (Exception ex)
                        {
                            DebugConsole.LogError($"GameServer.Start() failed: {ex}");
                        }
                        SelectToolPatch.UpdateColor();
                        Game.Instance.Trigger(MP_HASHES.OnMultiplayerGameSessionInitialized);
                    }

                    ImGui.SameLine();
                    if (ImGui.Button("Stop Lan"))
                    {
                        if (MultiplayerSession.IsHost)
                            Networking.GameServer.Shutdown();

                        if (MultiplayerSession.IsClient)
                            GameClient.Disconnect();

                        NetworkIdentityRegistry.Clear();
                        MultiplayerSession.Clear();

                        SelectToolPatch.UpdateColor();
                        Game.Instance.Trigger(MP_HASHES.OnDisconnected);
                    }
                    break;
                default:
                    break;
            }

            ImGui.SameLine();
            if (ImGui.Button("Client Disconnect"))
            {
                GameClient.CacheCurrentServer();
                GameClient.Disconnect();
            }

            ImGui.SameLine();
            if (ImGui.Button("Reconnect"))
                GameClient.ReconnectFromCache();

            ImGui.Separator();
            DisplaySessionDetails();

            if (MultiplayerSession.InActiveSession)
                DrawPlayerList();
            else
                ImGui.TextDisabled("Not in a multiplayer session.");
        }

        private void DrawNetworkTab()
        {
            using var _ = Profiler.Scope();

            DrawNetworkTransportDetails();
            if (!MultiplayerSession.InActiveSession)
            {
                ImGui.TextDisabled("Not connected.");
                return;
            }

            DisplayNetworkStatistics();

            if (ImGui.CollapsingHeader("Congestion Monitor"))
            {
                ImGui.Indent();
                DrawNetworkCongestionSection();
                ImGui.Unindent();
            }

            if (ImGui.CollapsingHeader("Packet Tracker"))
            {
                ImGui.Indent();
                if (ImGui.Button("Open Popout"))
                    OpenPopout("Packet Tracker", () => packetTracker?.ShowInTab());
                ImGui.SameLine();
                if (ImGui.Button("Open Bandwidth Popout"))
                    OpenPopout("Bandwidth", () => packetTracker?.DrawBandwidth());
                packetTracker?.ShowInTab();
                ImGui.Unindent();
            }

            if (MultiplayerSession.IsHost)
            {
                ImGui.Separator();
                if (ImGui.Button("Test Hard Sync"))
                    GameServerHardSync.PerformHardSync();
            }
        }

        private void DrawDebugTab()
        {
            using var _ = Profiler.Scope();

            DisplayProfilers();
            ImGui.Separator();
            DisplayNetIdHolders();
        }

        private void DrawTestsTab()
        {
            using var _ = Profiler.Scope();

            if (ImGui.Button("Start Current Config Server"))
            {
                NetworkConfig.TransportServer.Start();
            }

            ImGui.SameLine();
            if (ImGui.Button("Stop Current Config Server"))
            {
                NetworkConfig.TransportServer.Stop();
            }
            ImGui.Separator();
            ImGui.Text("Dedicated Server Tests");
            DediTest.Update();
            if (ImGui.Button("Connect to dedi"))
            {
                DediTest.Connect();
            }

            ImGui.SameLine();
            if(ImGui.Button("Disconnect from dedi"))
            {
                DediTest.Disconnect();
            }

            if(ImGui.Button("Send test packet"))
            {
                DediTest.SendTestPacket();
            }

            ImGui.Separator();
            DisplayUnitTests();
        }

        private void DisplayUnitTests()
        {
            ImGui.Text("Unit Tests");
            if (ImGui.Button("Run All"))
                UnitTestRegistry.RunAll();

            ImGui.SameLine();

            if (ImGui.Button("Run Failed"))
                UnitTestRegistry.RunFailed();

            ImGui.SameLine();

            ImGui.Checkbox("Auto Run", ref unitTestAutoRun);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(100);
            ImGui.InputFloat("Interval (s)", ref unitTestAutoRunInterval);

            if (ImGui.BeginCombo("Category", unitTestSelectedCategory))
            {
                if (ImGui.Selectable("All", unitTestSelectedCategory == "All"))
                    unitTestSelectedCategory = "All";

                foreach (var category in UnitTestRegistry.GetCategories())
                {
                    if (ImGui.Selectable(category, unitTestSelectedCategory == category))
                        unitTestSelectedCategory = category;
                }

                ImGui.EndCombo();
            }

            ImGui.SameLine();
            var tests = UnitTestRegistry.Tests;
            int passed = tests.Count(t => t.IsPassed);
            int failed = tests.Count(t => t.IsFailed);
            int notRun = tests.Count(t => !t.HasRun);
            double totalTime = tests.Where(t => t.HasRun).Sum(t => t.DurationMs);
            ImGui.TextColored(new Vector4(0f, 1f, 0f, 1f), $"{passed} passed");
            ImGui.SameLine();
            ImGui.TextColored(new Vector4(1f, 0f, 0f, 1f), $"{failed} failed");
            ImGui.SameLine();
            ImGui.TextColored(new Vector4(1f, 1f, 0f, 1f), $"{notRun} not run");
            ImGui.SameLine();
            ImGui.Text($"total {totalTime:F2} ms");

            ImGui.Separator();

            if (unitTestAutoRun)
            {
                unitTestAutoRunTimer += ImGui.GetIO().DeltaTime;

                if (unitTestAutoRunTimer >= unitTestAutoRunInterval)
                {
                    UnitTestRegistry.RunAll();
                    unitTestAutoRunTimer = 0f;
                }
            }

            if (ImGui.BeginTable("UnitTestsTable", 5,
                ImGuiTableFlags.Borders |
                ImGuiTableFlags.RowBg |
                ImGuiTableFlags.Resizable |
                ImGuiTableFlags.ScrollY))
            {
                // Setup columns: Category | Test | Run | Status | Message
                ImGui.TableSetupColumn("Category", ImGuiTableColumnFlags.WidthFixed, 120);
                ImGui.TableSetupColumn("Test", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("Run", ImGuiTableColumnFlags.WidthFixed, 40);
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, 140);
                ImGui.TableSetupColumn("Message", ImGuiTableColumnFlags.WidthStretch);

                ImGui.TableHeadersRow();

                foreach (var test in UnitTestRegistry.Tests)
                {
                    if (unitTestSelectedCategory != "All" && test.Category != unitTestSelectedCategory)
                        continue;

                    ImGui.PushID(test.Name);

                    ImGui.TableNextRow();

                    ImGui.TableSetColumnIndex(0);
                    ImGui.Text(test.Category);

                    ImGui.TableSetColumnIndex(1);
                    ImGui.Text(test.Name);

                    ImGui.TableSetColumnIndex(2);
                    if (ImGui.SmallButton("Run"))
                        test.Run();

                    ImGui.TableSetColumnIndex(3);
                    Vector4 color;
                    string label;

                    if (!test.HasRun)
                    {
                        color = new Vector4(1f, 1f, 0f, 1f);
                        label = "NOT RUN";
                    }
                    else
                    {
                        switch (test.State)
                        {
                            case TestState.Passed:
                                color = new Vector4(0f, 1f, 0f, 1f);
                                label = $"PASS ({test.DurationMs:F2} ms)";
                                break;
                            case TestState.Failed:
                                color = new Vector4(1f, 0f, 0f, 1f);
                                label = $"FAIL ({test.DurationMs:F2} ms)";
                                break;
                            case TestState.InProgress:
                                color = new Vector4(0f, 1f, 1f, 1f);
                                label = $"IN PROGRESS";
                                break;
                            default:
                                color = new Vector4(1f, 1f, 1f, 1f);
                                label = "UNKNOWN";
                                break;
                        }
                    }

                    ImGui.TextColored(color, label);

                    ImGui.TableSetColumnIndex(4);
                    if (!string.IsNullOrEmpty(test.Message))
                        ImGui.TextWrapped(test.Message);

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }

        private void DrawConsoleTab()
        {
            using var _ = Profiler.Scope();

            if (ImGui.Button("Open Popout"))
                OpenPopout("Console", () => console?.ShowInTab());
            ImGui.SameLine();
            console?.ShowInTab();
        }

        public void DisplaySessionDetails()
        {
            using var _ = Profiler.Scope();

            ImGui.Text("Session details:");
            ImGui.Text($"Connected clients: {(MultiplayerSession.InActiveSession ? (MultiplayerSession.PlayerCursors.Count + 1) : 0)}");
            ImGui.Text($"Is Host: {MultiplayerSession.IsHost}");
            ImGui.Text($"Is Client: {MultiplayerSession.IsClient}");
            ImGui.Text($"In Session: {MultiplayerSession.InActiveSession}");
            ImGui.Text($"Local ID: {MultiplayerSession.LocalUserID}");
            ImGui.Text($"Host ID: {MultiplayerSession.HostUserID}");
        }

        private void DrawPlayerList()
        {
            using var _ = Profiler.Scope();

            if(!MultiplayerSession.SessionHasPlayers)
            {
                ImGui.Text("No other players connected.");
                return;
            }

            ImGui.Separator();
            ImGui.Text("Players in Lobby:");

            switch (NetworkConfig.transport)
            {
                case NetworkConfig.NetworkTransport.STEAMWORKS:
                    SteamworksPlayerList();
                    break;
                case NetworkConfig.NetworkTransport.LITENETLIB:
                    LiteNetLibPlayerList();
                    break;
            }
        }

        void SteamworksPlayerList()
        {
            using var _ = Profiler.Scope();

            var players = SteamLobby.GetAllLobbyMembers();
            string self = $"[You] {Utils.GetLocalPlayerName()} | {MultiplayerSession.LocalUserID}";

            TransportServer server = null;

            foreach (CSteamID player in players)
            {
                bool isTheHost = player.m_SteamID == MultiplayerSession.HostUserID;
                string playerName = Utils.GetPlayerDisplayName(player.m_SteamID);

                string displayName;
                Vector4 color = new Vector4(1f, 1f, 1f, 1f); // default white
                if (MultiplayerSession.IsHost && isTheHost)
                {
                    displayName = $"[Host/You] {playerName}";
                    color = new Vector4(0.3f, 1f, 0.3f, 1f);
                }
                else if (MultiplayerSession.IsClient && isTheHost)
                {
                    displayName = $"[Host] {playerName}";
                    color = new Vector4(1f, 1f, 0f, 1f);
                }
                else if (player.m_SteamID == MultiplayerSession.LocalUserID)
                {
                    displayName = $"[You] {playerName}";
                }
                else
                {
                    displayName = playerName;
                }

                if (ImGui.Selectable(displayName))
                {
                    SteamFriends.ActivateGameOverlayToUser("steamid", player);
                }

                if (MultiplayerSession.IsHost && !isTheHost)
                {
                    ImGui.SameLine();
                    if (ImGui.Button($"Kick##{player.m_SteamID}")) // ensure unique ID
                    {
                        server = NetworkConfig.GetTransportServer();
                        server?.KickClient(player.m_SteamID);
                    }
                }
            }
        }

        void LiteNetLibPlayerList()
        {
            using var _ = Profiler.Scope();

            if(MultiplayerSession.IsHost)
            {
                var players = MultiplayerSession.ConnectedPlayers;
                var server = NetworkConfig.GetTransportServer() as LiteNetLibServer;

                foreach (var player in players)
                {
                    if (player.Value.PlayerId != MultiplayerSession.HostUserID)
                    {
                        if (ImGui.Button("Kick"))
                        {
                            server?.KickClient(player.Value.PlayerId);
                        }
                        ImGui.SameLine();
                        ImGui.Text($"{player.Value.PlayerName}");
                    } else
                    {
                        ImGui.TextColored(new Vector4(0.3f, 1f, 0.3f, 1f), $"[Host/You] {player.Value.PlayerName}");
                    }
                }
            }
            else if(MultiplayerSession.IsClient)
            {
                var players = MultiplayerSession.ConnectedPlayers.Keys;
                foreach(ulong player in players)
                {
                    if(player == MultiplayerSession.LocalUserID)
                    {
                        ImGui.TextColored(new Vector4(0.3f, 1f, 0.3f, 1f), $"[You] Player {player}");
                    }
                    else
                    {
                        if (player == MultiplayerSession.HostUserID)
                        {
                            ImGui.TextColored(new Vector4(1f, 1f, 0f, 1f), $"[Host] Player {player}");
                        }
                        else
                        {
                            ImGui.Text($"{player}");
                        }
                    }
                }
            }
        }

        public void DisplayNetworkStatistics()
        {
            using var _ = Profiler.Scope();

            if(!MultiplayerSession.InActiveSession)
                return;

            ImGui.Separator();
            ImGui.Text("Network Statistics");
            // TODO Update:
            //ImGui.Text($"Ping: {GameClient.GetPingToHost()}");
            //ImGui.Text($"Quality(L/R): {GameClient.GetLocalPacketQuality():0.00} / {GameClient.GetRemotePacketQuality():0.00}");
            //ImGui.Text($"Unacked Reliable: {GameClient.GetUnackedReliable()}");
            //ImGui.Text($"Pending Unreliable: {GameClient.GetPendingUnreliable()}");
            //ImGui.Text($"Queue Time: {GameClient.GetUsecQueueTime() / 1000}ms");
            ImGui.Spacing();
            int ping = 0;
            if (MultiplayerSession.IsClient)
            {
                ping = NetworkConfig.GetTransportClient().GetPing();
            }
            ImGui.Text($"Ping: {ping}");
            ImGui.Text($"Latency: {Utils.NetworkStateToString(NetworkIndicatorsScreen.latencyState)}");
            ImGui.Text($"Jitter: {Utils.NetworkStateToString(NetworkIndicatorsScreen.jitterState)}");
            ImGui.Text($"Packet Loss: {Utils.NetworkStateToString(NetworkIndicatorsScreen.packetlossState)}");
            ImGui.Text($"Server Performance: {Utils.NetworkStateToString(NetworkIndicatorsScreen.serverPerformanceState)}");

            // Sync Statistics (Host only)
            if (MultiplayerSession.IsHost)
            {
                ImGui.Separator();
                if (ImGui.CollapsingHeader("Sync Statistics"))
                {
                    float fps = 1f / Time.unscaledDeltaTime;
                    ImGui.Text($"FPS: {fps:F0} | Clients: {MultiplayerSession.ConnectedPlayers.Count}");
                    ImGui.Spacing();

                    foreach (var m in SyncStats.AllMetrics)
                    {
                        if (m.LastSyncTime > 0)
                        {
                            ImGui.Text($"{m.Name}: {m.TimeRemaining:F1}s | {m.LastItemCount} items, {m.LastPacketBytes}B, {m.LastDurationMs:F1}ms");
                        }
                        else
                        {
                            ImGui.TextColored(new Vector4(0.5f, 0.5f, 0.5f, 1f), $"{m.Name}: waiting...");
                        }
                    }
                }
            }
        }

        private void DrawNetworkCongestionSection()
        {
            using var _ = Profiler.Scope();

            var probe = NetworkCongestion.GetActiveProbeKind();
            ImGui.Text($"Transport: {NetworkConfig.TransportId} | Congestion probe: {DescribeCongestionProbe(probe)}");
            if (NetworkCongestion.DebugOverride.HasValue)
                ImGui.TextColored(new Vector4(1f, 0.8f, 0.3f, 1f), $"DEBUG OVERRIDE: {NetworkCongestion.DebugOverride.Value}");

            if (ImGui.Button("Clear Congestion Cache"))
                NetworkCongestion.ClearCache();
            ImGui.SameLine();
            if (ImGui.Button("Reset Navigator Counters"))
                NavigatorSyncDiagnostics.Reset();
            ImGui.SameLine();
            if (ImGui.Button("Override Off"))
                NetworkCongestion.DebugOverride = null;
            ImGui.SameLine();
            if (ImGui.Button("Force Soft"))
                NetworkCongestion.DebugOverride = NetworkCongestionLevel.Soft;
            ImGui.SameLine();
            if (ImGui.Button("Force Hard"))
                NetworkCongestion.DebugOverride = NetworkCongestionLevel.Hard;

            ImGui.Spacing();
            if (MultiplayerSession.IsHost)
            {
                ImGui.Text("Host outbound congestion per client");
                DrawCongestionClientTable();
            }
            else
            {
                ImGui.Text("Local outbound congestion");
                MultiplayerPlayer hostPlayer = null;
                foreach (var player in MultiplayerSession.ConnectedPlayers.Values)
                {
                    if (player != null && player.PlayerId == MultiplayerSession.HostUserID)
                    {
                        hostPlayer = player;
                        break;
                    }
                }
                if (hostPlayer?.Connection != null)
                    DrawLocalCongestionTable(NetworkCongestion.GetSnapshot(hostPlayer.Connection));
                else
                    ImGui.TextDisabled("Host connection unavailable.");
            }

            ImGui.Separator();
            ImGui.Text("Navigator sync counters");
            var reconciler = NavigatorReconciliationSyncer.Instance;
            var oxyManager = OxySyncManager.Instance;
            string bucketSummary = string.Empty;
            if (oxyManager != null)
            {
                foreach (var bucket in oxyManager.PriorityBuckets)
                {
                    if (bucket.Value.Count == 0)
                        continue;
                    if (bucketSummary.Length > 0)
                        bucketSummary += ", ";
                    bucketSummary += $"{bucket.Key} x{bucket.Value.Count}";
                }
            }
            ImGui.Text($"OxySync behaviours: {oxyManager?.RegisteredCount ?? 0} | priority lane: {oxyManager?.PriorityBehaviourCount ?? 0}" +
                (bucketSummary.Length > 0 ? $" ({bucketSummary})" : string.Empty));
            if (oxyManager != null)
            {
                ImGui.Text($"OxySync ticks/frame: {oxyManager.LastTicksProcessed} | tick accumulator: {oxyManager.TickAccumulatorSeconds * 1000f:F1} ms | interval: {ONI_Together.Networking.GameServer.TickInterval * 1000f:F1} ms");
                ImGui.Text($"OxySync lanes: normal {oxyManager.NormalLaneCount} visited {oxyManager.LastFrameNormalVisited} processed {oxyManager.LastFrameNormalProcessed} skipped {oxyManager.LastFrameNormalSkipped} | event-driven {oxyManager.EventDrivenCount} queued {oxyManager.DirtyQueueCount} processed {oxyManager.LastFrameDirtyProcessed} ({oxyManager.LastFrameNormalLaneMs:F2} ms, budget hit {(oxyManager.LastFrameNormalBudgetHit ? "yes" : "no")}) | priority processed {oxyManager.LastFramePriorityProcessed} ({oxyManager.LastFramePriorityLaneMs:F2} ms)");
            }
            ImGui.Text($"Registered navigators: {reconciler?.RegisteredCount ?? 0}");
            ImGui.Text($"Pending client snapshot requests: {reconciler?.PendingClientSnapshotRequestCount ?? 0} | pending region mismatches: {reconciler?.PendingRegionMismatchCount ?? 0}");
            ImGui.Text($"Motion publishes: {NavigatorSyncDiagnostics.MotionPublishes} (heartbeats: {NavigatorSyncDiagnostics.MotionHeartbeats})");
            ImGui.Text($"Keyframes: sent {NavigatorSyncDiagnostics.KeyframesSent} | deferred {NavigatorSyncDiagnostics.KeyframesDeferred} | flushed {NavigatorSyncDiagnostics.KeyframesFlushed}");
            ImGui.Text($"State requests: sent {NavigatorSyncDiagnostics.StateRequestsSent} | deferred {NavigatorSyncDiagnostics.StateRequestsDeferred}");
            ImGui.Text($"Recon manifests: published {NavigatorSyncDiagnostics.ManifestsPublished} | deferred {NavigatorSyncDiagnostics.ManifestsDeferred}");
            ImGui.Text($"Recon requests deferred: region {NavigatorSyncDiagnostics.RegionManifestRequestsDeferred} | chunk manifest {NavigatorSyncDiagnostics.ChunkManifestRequestsDeferred} | snapshot {NavigatorSyncDiagnostics.ChunkSnapshotRequestsDeferred}");
            ImGui.Text($"Client snapshot batches: {NavigatorSyncDiagnostics.ChunkSnapshotBatchesRequested} ({NavigatorSyncDiagnostics.ChunkSnapshotChunksRequested} chunks) | host snapshot parts sent: {NavigatorSyncDiagnostics.ChunkSnapshotChunksSent}");
            ImGui.Text($"Client world manifest requests sent: {NavigatorSyncDiagnostics.WorldManifestRequestsSent}");
            ImGui.Text($"Movement: target wait {NavigatorSyncDiagnostics.TargetWaitSeconds:F2}s | early arrivals {NavigatorSyncDiagnostics.EarlyArrivals} | non-bridged corrections {NavigatorSyncDiagnostics.NonBridgedCorrections} | catch-up activations {NavigatorSyncDiagnostics.CatchUpActivations} | max boost {NavigatorSyncDiagnostics.CatchUpMaxBoost:F2}");
            DrawNavigatorSyncDiagnosticsTable();
        }

        private void DrawNavigatorSyncDiagnosticsTable()
        {
            var reconciler = NavigatorReconciliationSyncer.Instance;
            if (reconciler == null || reconciler.RegisteredNavigators.Count == 0)
                return;

            ImGui.Spacing();
            ImGui.Text("Navigator sync state");
            if (!ImGui.BeginTable("NavigatorSyncDiagnostics", 11,
                    ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable | ImGuiTableFlags.ScrollY,
                    new Vector2(0f, 180f)))
                return;
            ImGui.TableSetupColumn("Dupe");
            ImGui.TableSetupColumn("NetId");
            ImGui.TableSetupColumn("Role");
            ImGui.TableSetupColumn("Prio");
            ImGui.TableSetupColumn("Auth");
            ImGui.TableSetupColumn("Rev");
            ImGui.TableSetupColumn("Proc ms");
            ImGui.TableSetupColumn("Boost");
            ImGui.TableSetupColumn("Local cell");
            ImGui.TableSetupColumn("Auth cell");
            ImGui.TableSetupColumn("Delta");
            ImGui.TableHeadersRow();

            string role = MultiplayerSession.IsHost ? "Host" : "Client";
            int navPriority = (Attribute.GetCustomAttribute(typeof(NavigatorSyncer), typeof(SyncPriorityAttribute)) as SyncPriorityAttribute)?.Priority ?? 0;
            var navigators = reconciler.RegisteredNavigators;
            for (int i = 0; i < navigators.Count; i++)
            {
                var syncer = navigators[i];
                if (syncer == null)
                    continue;

                int localCell = Grid.PosToCell(syncer.transform.position);
                bool hasAuth = syncer.TryGetAuthoritativeCell(out int authCell);
                float delta = hasAuth
                    ? Vector3.Distance(syncer.transform.position, Grid.CellToPosCBC(authCell, Grid.SceneLayer.Move))
                    : -1f;

                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.Text(syncer.gameObject.name);
                ImGui.TableNextColumn();
                ImGui.Text(syncer.NetId.ToString());
                ImGui.TableNextColumn();
                ImGui.Text(role);
                ImGui.TableNextColumn();
                ImGui.Text(navPriority.ToString());
                ImGui.TableNextColumn();
                if (hasAuth)
                    ImGui.Text("yes");
                else
                    ImGui.TextColored(new Vector4(1f, 0.85f, 0.3f, 1f), "no");
                ImGui.TableNextColumn();
                ImGui.Text($"{syncer.LastRevision} ({syncer.LocalPlaybackState})");
                ImGui.TableNextColumn();
                if (MultiplayerSession.IsHost && syncer._lastSyncTime > 0f)
                    ImGui.Text($"{Mathf.Max(0f, Time.unscaledTime - syncer._lastSyncTime) * 1000f:F0}");
                else
                    ImGui.Text("-");
                ImGui.TableNextColumn();
                if (MultiplayerSession.IsClient)
                    ImGui.Text($"{syncer.CatchUpBoost:F2}");
                else
                    ImGui.Text("-");
                ImGui.TableNextColumn();
                ImGui.Text(localCell.ToString());
                ImGui.TableNextColumn();
                ImGui.Text(hasAuth ? authCell.ToString() : "-");
                ImGui.TableNextColumn();
                bool mismatch = !hasAuth || localCell != authCell || delta > 1.0f;
                if (mismatch)
                    ImGui.TextColored(new Vector4(1f, 0.35f, 0.35f, 1f), hasAuth ? $"{delta:F2}" : "-");
                else
                    ImGui.Text($"{delta:F2}");
            }
            ImGui.EndTable();
        }

        private void SetupCongestionTableColumns()
        {
            ImGui.TableSetupColumn("Player");
            ImGui.TableSetupColumn("Level");
            ImGui.TableSetupColumn("Probe");
            ImGui.TableSetupColumn("Reliable Q");
            ImGui.TableSetupColumn("Pending Q");
            ImGui.TableSetupColumn("Rel. Bytes");
            ImGui.TableSetupColumn("Queue ms");
            ImGui.TableSetupColumn("Age ms");
            ImGui.TableHeadersRow();
        }

        private void DrawCongestionClientTable()
        {
            if (!ImGui.BeginTable("NetworkCongestionClients", 8,
                    ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable))
                return;
            SetupCongestionTableColumns();

            bool any = false;
            foreach (var player in MultiplayerSession.ConnectedPlayers.Values)
            {
                if (player == null || player.Connection == null || player.PlayerId == MultiplayerSession.HostUserID)
                    continue;
                any = true;
                var snapshot = NetworkCongestion.GetSnapshot(player.Connection);
                DrawCongestionSnapshotRow(player.PlayerName ?? player.PlayerId.ToString(), snapshot);
            }
            ImGui.EndTable();
            if (!any)
                ImGui.TextDisabled("No connected clients.");
        }

        private void DrawLocalCongestionTable(NetworkCongestionSnapshot snapshot)
        {
            if (!ImGui.BeginTable("NetworkCongestionLocal", 8,
                    ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable))
                return;
            SetupCongestionTableColumns();
            DrawCongestionSnapshotRow("Host", snapshot);
            ImGui.EndTable();
        }

        private void DrawCongestionSnapshotRow(string playerName, NetworkCongestionSnapshot snapshot)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.Text(playerName);
            ImGui.TableNextColumn();
            Vector4 color = snapshot.Level == NetworkCongestionLevel.Hard
                ? new Vector4(1f, 0.35f, 0.35f, 1f)
                : snapshot.Level == NetworkCongestionLevel.Soft
                    ? new Vector4(1f, 0.85f, 0.3f, 1f)
                    : new Vector4(0.4f, 1f, 0.4f, 1f);
            string level = snapshot.Level + (snapshot.Overridden ? " (forced)" : snapshot.Cached ? " (cached)" : string.Empty);
            ImGui.TextColored(color, level);
            ImGui.TableNextColumn();
            ImGui.Text(DescribeCongestionProbe(snapshot.Probe));
            ImGui.TableNextColumn();
            ImGui.Text(snapshot.ReliableQueueCount.ToString());
            ImGui.TableNextColumn();
            ImGui.Text(snapshot.PendingQueueCount.ToString());
            ImGui.TableNextColumn();
            ImGui.Text(snapshot.PendingReliableBytes.ToString());
            ImGui.TableNextColumn();
            ImGui.Text((snapshot.QueueTimeUsec / 1000f).ToString("F1"));
            ImGui.TableNextColumn();
            ImGui.Text($"{Mathf.Max(0f, Time.unscaledTime - snapshot.SampleTime) * 1000f:F0}");
        }

        private static string DescribeCongestionProbe(NetworkCongestionProbeKind probe)
        {
            switch (probe)
            {
                case NetworkCongestionProbeKind.SteamNative:
                    return "Steam native (retry + reliable bytes/time)";
                case NetworkCongestionProbeKind.LiteNetLibNative:
                    return "LiteNetLib native (reliable queues)";
                case NetworkCongestionProbeKind.ExternalQueueOnly:
                    return "External (queue depth only)";
                case NetworkCongestionProbeKind.QueueOnly:
                    return "Queue depth only";
                default:
                    return "None";
            }
        }

        private string netIdFilter = string.Empty;
		public void DisplayNetIdHolders()
		{
            using var _ = Profiler.Scope();

			if (ImGui.CollapsingHeader("Net Id Holders"))
			{
				var all_identities = NetworkIdentityRegistry.AllIdentities;

				ImGui.InputText("Filter", ref netIdFilter, 64);
				ImGui.Separator();

				if (ImGui.BeginTable("net_identity_table", 2,
						ImGuiTableFlags.Borders |
						ImGuiTableFlags.RowBg |
						ImGuiTableFlags.ScrollY, new UnityEngine.Vector2(0, 400)))
				{
					ImGui.TableSetupColumn("Name");
					ImGui.TableSetupColumn("Network ID");

					ImGui.TableHeadersRow();

					foreach (var identity in all_identities)
					{
						string identityName = identity.gameObject.name;
						string identityNetId = identity.NetId.ToString();

						if (!string.IsNullOrEmpty(netIdFilter))
						{
							bool matchesType =
								identityName.IndexOf(netIdFilter, StringComparison.OrdinalIgnoreCase) >= 0;

							bool matchesId =
								identityNetId.IndexOf(netIdFilter, StringComparison.OrdinalIgnoreCase) >= 0;

							if (!matchesType && !matchesId)
								continue;
						}

						ImGui.TableNextRow();

						ImGui.TableSetColumnIndex(0);
						ImGui.Text(identityName);

						ImGui.TableSetColumnIndex(1);
						ImGui.Text(identityNetId);
					}

					ImGui.EndTable();
				}
			}
		}

        private void DrawAllocationTab()
        {
            if (ImGui.Button(AllocationMonitor.Paused ? "Resume##alloc" : "Pause##alloc"))
                AllocationMonitor.Paused = !AllocationMonitor.Paused;
            ImGui.SameLine();
            if (ImGui.Button("Reset##alloc"))
            {
                AllocationMonitor.ResetStats();
                Profiler.ResetAllocationStats();
            }
            ImGui.SameLine();
            if (ImGui.Button("Log Snapshot##alloc"))
                LogAllocationSnapshot();

            ImGui.SameLine();
            ImGui.TextDisabled("Sampling: 0.5s  |  History: 150s");

            ImGui.Separator();
            ImGui.Text($"Allocation rate: {AllocationMonitor.AllocationRateMBs:F1} MB/s    Frame alloc: {FormatAllocationBytes(AllocationMonitor.LastFrameAllocationBytes)}/frame    FPS: {AllocationMonitor.Fps:F1}");
            ImGui.Text($"Managed heap: {AllocationMonitor.ManagedHeapMB / 1024f:F2} GB    Mono used: {AllocationMonitor.MonoUsedMB:F0} MB / heap {AllocationMonitor.MonoHeapMB:F0} MB    Reserved: {AllocationMonitor.ReservedMB:F0} MB    Temp: {AllocationMonitor.TempAllocatorMB:F0} MB");
            float sinceGc = AllocationMonitor.TimeSinceLastGc;
            string gcLine = sinceGc < 0f
                ? $"GC: Gen0 {AllocationMonitor.Gen0Collections}  Gen1 {AllocationMonitor.Gen1Collections}  Gen2 {AllocationMonitor.Gen2Collections}    No GC yet"
                : $"GC: Gen0 {AllocationMonitor.Gen0Collections}  Gen1 {AllocationMonitor.Gen1Collections}  Gen2 {AllocationMonitor.Gen2Collections}    Last GC: {sinceGc:F1}s ago (Gen{AllocationMonitor.LastGcGeneration})  frame {AllocationMonitor.LastGcFrameMs:F0} ms";
            ImGui.Text(gcLine);

            if (ImGui.CollapsingHeader("Graphs##alloc", ImGuiTreeNodeFlags.DefaultOpen))
            {
                AllocationMonitor.GetHistory(out float[] allocRate, out float[] heap, out float[] gcEvents);
                if (allocRate.Length == 0)
                {
                    ImGui.TextDisabled("No samples yet...");
                }
                else
                {
                    float graphWidth = ImGui.GetContentRegionAvail().x;
                    const float graphHeight = 60f;

                    float allocMax = 1f;
                    float heapMax = 1f;
                    float gcMax = 1f;
                    for (int i = 0; i < allocRate.Length; i++)
                    {
                        if (allocRate[i] > allocMax) allocMax = allocRate[i];
                        if (heap[i] > heapMax) heapMax = heap[i];
                        if (gcEvents[i] > gcMax) gcMax = gcEvents[i];
                    }

                    ImGui.Text($"Allocation rate (MB/s)  peak: {allocMax:F1}");
                    ImGui.PlotLines("##alloc_rate", ref allocRate[0], allocRate.Length, 0, null, 0f, allocMax * 1.2f, new Vector2(graphWidth, graphHeight));

                    ImGui.Text("Managed heap (MB)");
                    if (heap.Length > 0)
                        ImGui.PlotLines("##alloc_heap", ref heap[0], heap.Length, 0, null, 0f, heapMax * 1.2f, new Vector2(graphWidth, graphHeight));

                    ImGui.Text($"GC events / sample  peak: {gcMax:F0}");
                    if (gcEvents.Length > 0)
                        ImGui.PlotHistogram("##alloc_gc", ref gcEvents[0], gcEvents.Length, 0, null, 0f, gcMax * 1.2f, new Vector2(graphWidth, graphHeight));
                }
            }

            if (ImGui.CollapsingHeader("GC events##alloc", ImGuiTreeNodeFlags.DefaultOpen))
            {
                AllocationMonitor.CopyGcEvents(_gcEventSnapshot);
                if (_gcEventSnapshot.Count == 0)
                {
                    ImGui.TextDisabled("No GC events since reset.");
                }
                else
                {
                    if (ImGui.BeginTable("GcEventsTable", 6,
                            ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable | ImGuiTableFlags.ScrollY,
                            new Vector2(0, 130f)))
                    {
                        ImGui.TableSetupColumn("Time");
                        ImGui.TableSetupColumn("Gen");
                        ImGui.TableSetupColumn("Heap before");
                        ImGui.TableSetupColumn("Heap after");
                        ImGui.TableSetupColumn("Frame ms");
                        ImGui.TableSetupColumn("Allocated");
                        ImGui.TableHeadersRow();

                        for (int i = 0; i < _gcEventSnapshot.Count; i++)
                        {
                            var evt = _gcEventSnapshot[i];
                            ImGui.TableNextRow();
                            ImGui.TableNextColumn();
                            ImGui.Text($"{Time.unscaledTime - evt.Time:F1}s ago");
                            ImGui.TableNextColumn();
                            ImGui.Text($"G{evt.Generation}");
                            ImGui.TableNextColumn();
                            ImGui.Text($"{evt.HeapBeforeGB:F2} GB");
                            ImGui.TableNextColumn();
                            ImGui.Text($"{evt.HeapAfterGB:F2} GB");
                            ImGui.TableNextColumn();
                            ImGui.Text($"{evt.FrameMs:F0}");
                            ImGui.TableNextColumn();
                            ImGui.Text(FormatAllocationBytes(evt.AllocatedBytes));
                        }
                        ImGui.EndTable();
                    }
                }
            }

            ImGui.Spacing();
            ImGui.Text("Top allocation sources (since reset)");
            ImGui.InputText("Filter##alloc_filter", ref _allocFilter, 128);
            ImGui.SameLine();
            ImGui.Checkbox("Show zero-alloc scopes##alloc_zero", ref _allocShowZero);
            ImGui.SameLine();
            if (ImGui.SmallButton("Sort: Total##alloc_sort"))
            {
                _allocSortColumn = 4;
                _allocSortAscending = false;
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("Sort: Calls##alloc_sort"))
            {
                _allocSortColumn = 1;
                _allocSortAscending = false;
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("Sort: Avg##alloc_sort"))
            {
                _allocSortColumn = 2;
                _allocSortAscending = false;
            }
            ImGui.SameLine();
            ImGui.Checkbox("Ascending##alloc_asc", ref _allocSortAscending);

            Profiler.SnapshotAllocations(_allocSnapshot);
            long trackedTotal = 0;
            for (int i = 0; i < _allocSnapshot.Count; i++)
                trackedTotal += _allocSnapshot[i].TotalAllocatedBytes;

            _allocSnapshot.Sort((a, b) =>
            {
                int cmp;
                switch (_allocSortColumn)
                {
                    case 0:
                        cmp = string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase);
                        break;
                    case 1:
                        cmp = a.Calls.CompareTo(b.Calls);
                        break;
                    case 2:
                        cmp = a.AvgAllocatedBytes.CompareTo(b.AvgAllocatedBytes);
                        break;
                    case 3:
                        cmp = a.PeakAllocatedBytes.CompareTo(b.PeakAllocatedBytes);
                        break;
                    default:
                        cmp = a.TotalAllocatedBytes.CompareTo(b.TotalAllocatedBytes);
                        break;
                }
                return _allocSortAscending ? cmp : -cmp;
            });

            bool hasFilter = !string.IsNullOrEmpty(_allocFilter);
            // No Resizable: with a stretch column + fixed numeric columns, ImGui's
            // adjacent-column resize can collapse several columns when the first
            // border is dragged. Keep deterministic widths instead.
            const ImGuiTableFlags tableFlags =
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                ImGuiTableFlags.ScrollY | ImGuiTableFlags.NoSavedSettings;

            if (ImGui.BeginTable("AllocationSources", 6, tableFlags, new Vector2(0, 320f)))
            {
                ImGui.TableSetupColumn("Scope", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("Calls", ImGuiTableColumnFlags.WidthFixed, 70f);
                ImGui.TableSetupColumn("Avg/call", ImGuiTableColumnFlags.WidthFixed, 85f);
                ImGui.TableSetupColumn("Peak/call", ImGuiTableColumnFlags.WidthFixed, 85f);
                ImGui.TableSetupColumn("Total", ImGuiTableColumnFlags.WidthFixed, 85f);
                ImGui.TableSetupColumn("% tracked", ImGuiTableColumnFlags.WidthFixed, 75f);
                ImGui.TableHeadersRow();

                for (int i = 0; i < _allocSnapshot.Count; i++)
                {
                    var entry = _allocSnapshot[i];
                    if (!_allocShowZero && entry.TotalAllocatedBytes == 0)
                        continue;
                    if (hasFilter)
                    {
                        bool matchesKey = entry.Key != null && entry.Key.IndexOf(_allocFilter, StringComparison.OrdinalIgnoreCase) >= 0;
                        bool matchesFile = entry.FilePath != null && entry.FilePath.IndexOf(_allocFilter, StringComparison.OrdinalIgnoreCase) >= 0;
                        bool matchesMember = entry.MemberName != null && entry.MemberName.IndexOf(_allocFilter, StringComparison.OrdinalIgnoreCase) >= 0;
                        if (!matchesKey && !matchesFile && !matchesMember)
                            continue;
                    }

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    string shortFile = string.IsNullOrEmpty(entry.FilePath) ? null : Path.GetFileName(entry.FilePath);
                    string location = shortFile != null && entry.LineNumber > 0 ? $"{shortFile}:{entry.LineNumber}" : shortFile;
                    string displayKey = entry.Key ?? string.Empty;
                    if (entry.LineNumber > 0)
                        displayKey = displayKey.Replace($":{entry.LineNumber}", string.Empty);
                    string displayName = location != null ? $"{displayKey}  [{location}]" : displayKey;
                    ImGui.TextUnformatted(displayName);
                    if (ImGui.IsItemHovered())
                    {
                        ImGui.BeginTooltip();
                        ImGui.TextUnformatted(entry.FilePath ?? string.Empty);
                        ImGui.TextUnformatted($"{entry.MemberName}() : line {entry.LineNumber}");
                        ImGui.TextUnformatted($"Calls: {entry.Calls:N0}  Calls allocating: {entry.CallsWithAllocation:N0}");
                        ImGui.TextUnformatted($"Total: {FormatAllocationBytes(entry.TotalAllocatedBytes)}  Avg: {FormatAllocationBytes((long)entry.AvgAllocatedBytes)}  Peak: {FormatAllocationBytes(entry.PeakAllocatedBytes)}");
                        ImGui.EndTooltip();
                    }
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted($"{entry.Calls:N0}");
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(FormatAllocationBytes((long)entry.AvgAllocatedBytes));
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(FormatAllocationBytes(entry.PeakAllocatedBytes));
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(FormatAllocationBytes(entry.TotalAllocatedBytes));
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(trackedTotal > 0 ? $"{entry.TotalAllocatedBytes * 100.0 / trackedTotal:F1}%" : "-");
                }
                ImGui.EndTable();
            }

            long totalSinceReset = AllocationMonitor.TotalAllocatedSinceResetBytes;
            long untracked = Math.Max(0, totalSinceReset - trackedTotal);
            float elapsed = Math.Max(0.01f, AllocationMonitor.ElapsedSinceReset);
            ImGui.Text($"Tracked scopes: {FormatAllocationBytes(trackedTotal)}  |  Total sampled: {FormatAllocationBytes(totalSinceReset)}  |  Untracked / other (approx): {FormatAllocationBytes(untracked)} (~{untracked / (1024.0 * 1024.0) / elapsed:F1} MB/s)");
        }

        private static string FormatAllocationBytes(long bytes)
        {
            string[] sizes = { "B", "KB", "MB", "GB", "TB" };
            double len = bytes;
            int order = 0;
            while (len >= 1024 && order < sizes.Length - 1)
            {
                order++;
                len /= 1024;
            }
            return $"{len:0.##} {sizes[order]}";
        }

        private void LogAllocationSnapshot()
        {
            Profiler.SnapshotAllocations(_allocSnapshot);
            _allocSnapshot.Sort((a, b) => b.TotalAllocatedBytes.CompareTo(a.TotalAllocatedBytes));

            var sb = new StringBuilder();
            sb.Append("[AllocSnapshot] ");
            sb.Append($"rate={AllocationMonitor.AllocationRateMBs:F1}MB/s frame={AllocationMonitor.LastFrameAllocationBytes}B heap={AllocationMonitor.ManagedHeapMB / 1024f:F2}GB ");
            sb.Append($"monoUsed={AllocationMonitor.MonoUsedMB:F0}MB monoHeap={AllocationMonitor.MonoHeapMB:F0}MB reserved={AllocationMonitor.ReservedMB:F0}MB temp={AllocationMonitor.TempAllocatorMB:F0}MB ");
            sb.Append($"gc={AllocationMonitor.Gen0Collections}/{AllocationMonitor.Gen1Collections}/{AllocationMonitor.Gen2Collections} lastGc=G{AllocationMonitor.LastGcGeneration} {AllocationMonitor.TimeSinceLastGc:F1}s ago frame={AllocationMonitor.LastGcFrameMs:F0}ms ");
            sb.Append($"total={FormatAllocationBytes(AllocationMonitor.TotalAllocatedSinceResetBytes)} elapsed={AllocationMonitor.ElapsedSinceReset:F1}s");
            int shown = 0;
            for (int i = 0; i < _allocSnapshot.Count && shown < 20; i++)
            {
                var entry = _allocSnapshot[i];
                if (entry.TotalAllocatedBytes == 0)
                    continue;
                sb.AppendLine();
                sb.Append($"[Alloc] {entry.Key} calls={entry.Calls} allocCalls={entry.CallsWithAllocation} avg={FormatAllocationBytes((long)entry.AvgAllocatedBytes)} peak={FormatAllocationBytes(entry.PeakAllocatedBytes)} total={FormatAllocationBytes(entry.TotalAllocatedBytes)}");
                shown++;
            }
            DebugConsole.Log(sb.ToString());
        }

        public void DisplayProfilers()
        {
            using var _ = Profiler.Scope();

            Profiler.DrawImGuiInline();
        }

        public void DrawNetworkTransportDetails()
        {
            using var _ = Profiler.Scope();

            ImGui.Text("Network Transport Settings");

            string[] display_options = new string[] { "Steam", "LAN (LiteNetLib)" };
            int currentTransportIndex = Mathf.Clamp((int)NetworkConfig.transport, 0, display_options.Length - 1);
            ImGui.Text($"Currently used transport: {display_options[currentTransportIndex]}");

            string[] options = new string[] { "Steam", "LAN" };
            // Dropdown for Steam/LAN
            ImGui.Combo("Transport Type", ref selectedTransportType, options, options.Length);

            // Only show LAN-specific fields if LAN is selected
            if (selectedTransportType == 1)
            {
                ImGui.Indent();
                ImGui.Separator();

                string[] lan_options = new string[] { "LiteNetLib (UDP)" };
                ImGui.Combo("Lan Type", ref selectedLanType, lan_options, lan_options.Length);
                ImGui.Separator();

                // Host section
                ImGui.Text("Host Settings (Used for hosting a server)");
                ImGui.InputText("Host IP", ref hostIP, 64);
                ImGui.InputInt("Host Port", ref hostPort);
                settings_host.Ip = hostIP;
                settings_host.Port = hostPort;

                ImGui.Separator();

                // Client section
                ImGui.Text("Client Settings (The server you are connecting too)");
                ImGui.InputText("Client IP", ref clientIP, 64);
                ImGui.InputInt("Client Port", ref clientPort);
                settings_client.Ip = hostIP;
                settings_client.Port = hostPort;
                ImGui.Unindent();
            }

            if (ImGui.Button("Save & Apply"))
            {
                Configuration.Instance.Host.LanSettings.Ip = hostIP;
                Configuration.Instance.Host.LanSettings.Port = hostPort;
                Configuration.Instance.Client.LanSettings.Ip = clientIP;
                Configuration.Instance.Client.LanSettings.Port = clientPort;

                NetworkConfig.NetworkTransport selected_transport = selectedTransportType == 0
                    ? NetworkConfig.NetworkTransport.STEAMWORKS
                    : NetworkConfig.NetworkTransport.LITENETLIB;

                Configuration.Instance.Host.NetworkTransport = (int)selected_transport;
                Configuration.Instance.Host.LanSettings.Transport = LanTransportType.LiteNetLib;
                if (selectedTransportType == 1)
                    NetworkConfig.UpdateLanTransport();
                else
                    NetworkConfig.UpdateTransport(selected_transport);
                Configuration.Instance.Save();
            }
        }
        private void DrawOxyReconTab()
        {
            _oxyReconPanel.Draw();
        }

        private void DrawOxySyncTab()
        {
            if (OxySyncManager.Instance == null)
            {
                ImGui.TextColored(new Vector4(1f, 0.3f, 0.3f, 1f), "OxySyncManager not initialized");
                return;
            }

            if (ImGui.CollapsingHeader("Interest Groups", ImGuiTreeNodeFlags.DefaultOpen))
            {
                DrawOxySyncInterestGroups();
            }

            ImGui.Separator();

            DrawOxySyncNativeSection();

            ImGui.Separator();

            DrawOxySyncForeignSection();
        }

        private void DrawOxySyncInterestGroups()
        {
            if (ClusterManager.Instance != null)
            {
                int activeWorld = ClusterManager.Instance.activeWorldId;
                ImGui.TextColored(new Vector4(0.3f, 1f, 1f, 1f), $"Active World ID: {activeWorld}");
            }

            ImGui.Separator();
            ImGui.Text("Player Group Memberships:");
            if (MultiplayerSession.InActiveSession)
            {
                foreach (var player in MultiplayerSession.ConnectedPlayers)
                {
                    ulong pid = player.Key;
                    string name = player.Value.PlayerName ?? pid.ToString();
                    ImGui.Text($"  {name} ({pid}):");
                    ImGui.SameLine();
                    ImGui.PushID($"ig_player_{pid}");
                    for (int i = 0; i < 5; i++)
                    {
                        ImGui.SameLine();
                        if (ImGui.SmallButton($"+{i}"))
                        {
                            InterestGroupManager.AddPlayerToGroup(pid, i);
                        }
                    }
                    ImGui.SameLine();
                    ImGui.Spacing();
                    for (int i = 0; i < 5; i++)
                    {
                        ImGui.SameLine();
                        if (ImGui.SmallButton($"-{i}"))
                        {
                            InterestGroupManager.RemovePlayerFromGroup(pid, i);
                        }
                    }

                    var groups = InterestGroupManager.GetGroupsPlayerIsIn(pid);
                    if (groups.Count > 0)
                        ImGui.Text($"  Groups: {string.Join(", ", groups)}");
                    else if (pid == MultiplayerSession.HostUserID)
                        ImGui.TextDisabled("  Host — no groups needed");
                    else
                        ImGui.TextDisabled("  No groups");
                    ImGui.PopID();
                }
            }
            else
            {
                ImGui.TextDisabled("  Not in a multiplayer session.");
            }
            ImGui.TextDisabled("  (-1 = broadcast to all)");
        }

        private void DrawOxySyncNativeSection()
        {
            var behaviours = OxySyncManager.Instance.NativeBehaviours;

            string header = $"Native Behaviours: {behaviours.Count}";
            if (!ImGui.CollapsingHeader(header, ImGuiTreeNodeFlags.DefaultOpen))
                return;

            BuildOxySyncWorldOptions();
            BuildOxySyncTypeOptions(behaviours);

            ImGui.SetNextItemWidth(140);
            if (ImGui.BeginCombo("World", _oxySyncWorldOptions[_oxySyncSelectedWorldIdx]))
            {
                for (int i = 0; i < _oxySyncWorldOptions.Length; i++)
                {
                    if (ImGui.Selectable(_oxySyncWorldOptions[i], _oxySyncSelectedWorldIdx == i))
                        _oxySyncSelectedWorldIdx = i;
                }
                ImGui.EndCombo();
            }

            ImGui.SameLine();
            ImGui.SetNextItemWidth(160);
            if (ImGui.BeginCombo("Type", _oxySyncTypeNames[_oxySyncSelectedTypeIdx]))
            {
                for (int i = 0; i < _oxySyncTypeNames.Count; i++)
                {
                    if (ImGui.Selectable(_oxySyncTypeNames[i], _oxySyncSelectedTypeIdx == i))
                        _oxySyncSelectedTypeIdx = i;
                }
                ImGui.EndCombo();
            }

            ImGui.SameLine();
            ImGui.SetNextItemWidth(200);
            ImGui.InputText("Search", ref _oxySyncFilter, 128);

            ImGui.SameLine();
            ImGui.Checkbox("Syncing only", ref _oxySyncShowSyncingOnly);

            ImGui.Separator();

            if (behaviours.Count == 0)
            {
                ImGui.TextDisabled("No native OxySync NetworkBehaviours registered.");
                return;
            }

            bool hasTextFilter = !string.IsNullOrEmpty(_oxySyncFilter);
            int selectedWorldId = _oxySyncWorldIds[_oxySyncSelectedWorldIdx];
            string selectedTypeName = _oxySyncTypeNames[_oxySyncSelectedTypeIdx];
            bool hasTypeFilter = _oxySyncSelectedTypeIdx > 0;
            var available = ImGui.GetContentRegionAvail();

            // Build filtered list
            var filteredBehaviours = new List<NetworkBehaviour>();
            for (int i = 0; i < behaviours.Count; i++)
            {
                var b = behaviours[i];
                if (b.IsNullOrDestroyed()) continue;

                if (selectedWorldId == -1)
                {
                    if (b.InterestGroup != -1) continue;
                }
                else if (selectedWorldId >= 0)
                {
                    int myWorldId = b.GetMyWorldId();
                    if (myWorldId < 0 || myWorldId != selectedWorldId) continue;
                }

                string typeName = b.GetType().Name;
                if (hasTypeFilter && typeName != selectedTypeName) continue;

                if (hasTextFilter)
                {
                    string netIdStr = b.NetId.ToString();
                    string behaviourIdStr = b.BehaviourId.ToString();
                    string groupStr = b.InterestGroup.ToString();
                    string goName = b.gameObject?.name ?? "?";
                    bool matchesType = typeName.IndexOf(_oxySyncFilter, StringComparison.OrdinalIgnoreCase) >= 0;
                    bool matchesId = netIdStr.IndexOf(_oxySyncFilter, StringComparison.OrdinalIgnoreCase) >= 0;
                    bool matchesBehaviourId = behaviourIdStr.IndexOf(_oxySyncFilter, StringComparison.OrdinalIgnoreCase) >= 0;
                    bool matchesGroup = groupStr.IndexOf(_oxySyncFilter, StringComparison.OrdinalIgnoreCase) >= 0;
                    bool matchesName = goName.IndexOf(_oxySyncFilter, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!matchesType && !matchesId && !matchesBehaviourId && !matchesGroup && !matchesName) continue;
                }

                if (_oxySyncShowSyncingOnly && MultiplayerSession.IsHost &&
                    (Time.unscaledTime - b._lastActiveSyncTime) > 2f) continue;

                filteredBehaviours.Add(b);
            }

            // Build NetId groups
            var netIdGroups = new Dictionary<int, List<NetworkBehaviour>>();
            for (int i = 0; i < filteredBehaviours.Count; i++)
            {
                var b = filteredBehaviours[i];
                int netId = b.NetId;
                if (!netIdGroups.TryGetValue(netId, out var list))
                {
                    list = new List<NetworkBehaviour>();
                    netIdGroups[netId] = list;
                }
                list.Add(b);
            }

            var sortedNetIds = netIdGroups.Keys.OrderBy(id => id).ToList();

            if (ImGui.BeginTable("OxySyncTable", 3, ImGuiTableFlags.Resizable | ImGuiTableFlags.NoSavedSettings,
                new Vector2(available.x, available.y - 30f)))
            {
                ImGui.TableSetupColumn("NetId Groups", ImGuiTableColumnFlags.WidthFixed, 350);
                ImGui.TableSetupColumn("Behaviours", ImGuiTableColumnFlags.WidthFixed, 300);
                ImGui.TableSetupColumn("Detail", ImGuiTableColumnFlags.WidthStretch);

                ImGui.TableNextRow();
                ImGui.TableSetColumnIndex(0);

                ImGui.BeginChild("OxySyncNetIdList", new Vector2(0, 0), true);

                int totalGroups = sortedNetIds.Count;
                int totalPages = Mathf.Max(1, (totalGroups + OxySyncNetIdPageSize - 1) / OxySyncNetIdPageSize);
                _oxySyncNetIdPage = Mathf.Clamp(_oxySyncNetIdPage, 0, totalPages - 1);

                int startIdx = _oxySyncNetIdPage * OxySyncNetIdPageSize;
                int endIdx = Mathf.Min(startIdx + OxySyncNetIdPageSize, totalGroups);

                for (int g = startIdx; g < endIdx; g++)
                {
                    int netId = sortedNetIds[g];
                    var group = netIdGroups[netId];
                    var first = group[0];
                    string goName = first.gameObject?.name ?? "?";
                    int count = group.Count;
                    int interestGroup = first.InterestGroup;

                    string displayName = string.Format(global::STRINGS.UI.StripLinkFormatting(goName));
                    string label = $"{displayName} ({count} behaviours) (NetID: {netId}, Group: {interestGroup})";
                    bool isSelected = netId == _selectedNetId;

                    if (MultiplayerSession.IsHost)
                    {
                        bool anySyncing = group.Any(b => (Time.unscaledTime - b._lastActiveSyncTime) <= 2f);
                        if (anySyncing)
                            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.3f, 1f, 0.3f, 1f));
                    }

                    if (ImGui.Selectable(label, isSelected))
                    {
                        _selectedNetId = netId;
                        _selectedBehaviour = null;
                    }

                    if (MultiplayerSession.IsHost)
                    {
                        bool anySyncing = group.Any(b => (Time.unscaledTime - b._lastActiveSyncTime) <= 2f);
                        if (anySyncing)
                            ImGui.PopStyleColor();
                    }
                }

                ImGui.Separator();
                ImGui.Text($"Page {_oxySyncNetIdPage + 1} / {totalPages} ({totalGroups} NetIds)");
                if (ImGui.Button("◀ Prev") && _oxySyncNetIdPage > 0)
                    _oxySyncNetIdPage--;
                ImGui.SameLine();
                if (ImGui.Button("Next ▶") && _oxySyncNetIdPage < totalPages - 1)
                    _oxySyncNetIdPage++;

                ImGui.EndChild();

                ImGui.TableSetColumnIndex(1);

                ImGui.BeginChild("OxySyncBehaviourList", new Vector2(0, 0), true);

                if (_selectedNetId == int.MinValue)
                {
                    ImGui.TextDisabled("Select a NetId group from the left panel");
                }
                else if (netIdGroups.TryGetValue(_selectedNetId, out var selectedGroup))
                {
                    foreach (var b in selectedGroup)
                    {
                        string typeName = b.GetType().Name;
                        string goName = b.gameObject?.name ?? "?";
                        string label = $"{typeName}  (BehaviourId: {b.BehaviourId})";
                        bool isSelected = b == _selectedBehaviour;

                        if (MultiplayerSession.IsHost && (Time.unscaledTime - b._lastActiveSyncTime) <= 2f)
                            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.3f, 1f, 0.3f, 1f));

                        if (ImGui.Selectable(label, isSelected))
                        {
                            _selectedBehaviour = b;
                        }

                        if (MultiplayerSession.IsHost && (Time.unscaledTime - b._lastActiveSyncTime) <= 2f)
                            ImGui.PopStyleColor();
                    }
                }

                ImGui.EndChild();

                ImGui.TableSetColumnIndex(2);

                ImGui.BeginChild("OxySyncDetail", new Vector2(0, 0), true);

                if (_selectedBehaviour != null && !_selectedBehaviour.IsNullOrDestroyed())
                {
                    DrawOxySyncBehaviourDetail(_selectedBehaviour);
                }
                else
                {
                    if (_selectedBehaviour != null)
                        _selectedBehaviour = null;
                    if (_selectedNetId != int.MinValue)
                        ImGui.TextDisabled("Select a behaviour from the centre panel to inspect.");
                    else
                        ImGui.TextDisabled("Select a NetId group from the left panel.");
                }

                ImGui.EndChild();

                ImGui.EndTable();
            }

            ImGui.Separator();

            if (ImGui.Button("Spawn Test Entity"))
            {
                var go = new GameObject("OxySync_TestEntity");
                go.AddComponent<Networking.Components.NetworkIdentity>();
                go.AddComponent<OxySyncTestComponent>();
                UnityEngine.Object.DontDestroyOnLoad(go);
                NetworkIdentityRegistry.TryGet(go.GetComponent<ONI_Together.Networking.Components.NetworkIdentity>().NetId, out _);
                DebugConsole.Log("[OxySync] Spawned test entity at runtime");
            }

            ImGui.SameLine();
            if (ImGui.Button("Attach to Selected"))
            {
                var selected = SelectTool.Instance?.selected;
                if (selected != null)
                {
                    var go = selected.gameObject;
                    if (go.GetComponent<OxySyncTestComponent>() == null)
                    {
                        go.AddComponent<Networking.Components.NetworkIdentity>();
                        go.AddComponent<OxySyncTestComponent>();
                        DebugConsole.Log($"[OxySync] Attached test component to {go.name}");
                    }
                }
            }
        }

        private void DrawOxySyncBehaviourDetail(NetworkBehaviour behaviour)
        {
            string goName = behaviour.gameObject?.name ?? "?";
            ImGui.TextColored(new Vector4(1f, 1f, 0.3f, 1f),
                $"{behaviour.GetType().Name}  (NetId: {behaviour.NetId}, BehaviourId: {behaviour.BehaviourId}, Sync: {behaviour.SyncInterval:F2}s)  [{goName}]");
            ImGui.TextColored(new Vector4(0.6f, 0.8f, 1f, 1f), $"Source mod: {behaviour.GetType().Assembly.GetName().Name}");

            if (MultiplayerSession.IsHost)
            {
                bool isSyncing = (Time.unscaledTime - behaviour._lastActiveSyncTime) <= 2f;
                if (isSyncing)
                    ImGui.TextColored(new Vector4(0.3f, 1f, 0.3f, 1f), "● Syncing");
                else
                    ImGui.TextColored(new Vector4(0.5f, 0.5f, 0.5f, 1f), "○ Idle");
            }
            else
            {
                ImGui.TextDisabled("Sync status only available on host");
            }

            if (MultiplayerSession.IsHost)
            {
                float lastActive = Time.unscaledTime - behaviour._lastActiveSyncTime;
                float lastCheck = Time.unscaledTime - behaviour._lastSyncTime;
                ImGui.Text($"Last synced: {lastActive:F1}s ago  |  Last check: {lastCheck:F1}s ago");
            }
            else
            {
                ImGui.TextDisabled("Last synced: N/A (client)");
            }

            int ig = behaviour.InterestGroup;
            ImGui.TextColored(new Vector4(0.3f, 1f, 1f, 1f),
                ig == -1 ? "Interest Group: -1 (broadcast)" : $"Interest Group: {ig}");
            if (ig != -1 && MultiplayerSession.InActiveSession)
            {
                ImGui.SameLine();
                if (MultiplayerSession.IsHost)
                    ImGui.TextColored(new Vector4(0.3f, 1f, 0.3f, 1f), " (host — all groups)");
                else
                {
                    var localGroups = InterestGroupManager.GetGroupsPlayerIsIn(MultiplayerSession.LocalUserID);
                    if (localGroups.Contains(ig))
                        ImGui.TextColored(new Vector4(0.3f, 1f, 0.3f, 1f), " (subscribed)");
                    else
                        ImGui.TextColored(new Vector4(1f, 0.5f, 0.3f, 1f), " (not subscribed)");
                }
            }

            ImGui.Separator();

            var syncVars = behaviour.SyncVarFields;

            ulong dirtyMask = behaviour.SyncVarDirtyBits;
            int dirtyCount = 0;
            for (int b = 0; b < 64; b++)
                if ((dirtyMask & (1UL << b)) != 0) dirtyCount++;

            ImGui.Spacing();
            ImGui.TextColored(new Vector4(1f, 0.8f, 0.3f, 1f),
                $"Dirty Mask: 0x{dirtyMask:X16}  ({dirtyCount} / {syncVars.Count} dirty)");
            ImGui.TextDisabled("Bit i = SyncVar index i. Cleared each sync tick.");

            ImGui.Spacing();
            for (int bit = 0; bit < 64; bit++)
            {
                bool isDirty = (dirtyMask & (1UL << bit)) != 0;
                bool registered = bit < syncVars.Count;
                var color = isDirty
                    ? new Vector4(1f, 0.3f, 0.2f, 1f)
                    : registered
                        ? new Vector4(0.3f, 1f, 0.3f, 1f)
                        : new Vector4(0.45f, 0.45f, 0.45f, 0.5f);

                ImGui.PushID($"dirtybit_{bit}");
                ImGui.TextColored(color, $"{bit:D2}");
                if (ImGui.IsItemHovered())
                {
                    string fieldName = registered ? syncVars[bit].Info.Name : "unregistered";
                    ImGui.SetTooltip($"Bit {bit}: {(isDirty ? "DIRTY" : "clean")}\n{fieldName}");
                }
                ImGui.PopID();

                if ((bit % 8) != 7)
                    ImGui.SameLine();
            }

            ImGui.Spacing();
            if (ImGui.SmallButton("Mark All Dirty"))
                behaviour.MarkAllDirty();
            ImGui.SameLine();
            ImGui.TextDisabled("(consumed on next sync tick)");
            ImGui.Separator();

            if (syncVars.Count > 0)
            {
                ImGui.TextColored(new Vector4(0.3f, 1f, 0.3f, 1f), "SyncVars:");
                ImGui.Separator();

                for (int i = 0; i < syncVars.Count; i++)
                {
                    var field = syncVars[i];
                    var currentValue = behaviour.GetSyncVarValue(field.Hash);
                    string typeName = field.Info.FieldType.Name;
                    string valueStr = currentValue?.ToString() ?? "null";
                    string groupLabel = field.InterestGroup == -1 ? "" : $" [Group: {field.InterestGroup}]";

                    ImGui.PushID($"detail_syncvar_{i}");
                    ImGui.Text($"{field.Info.Name}{groupLabel} ({typeName}): {valueStr}");
                    ImGui.SameLine();

                    bool isDirty = (behaviour.SyncVarDirtyBits & (1UL << i)) != 0;
                    ImGui.TextColored(
                        isDirty ? new Vector4(1f, 0.3f, 0.2f, 1f) : new Vector4(0.4f, 0.6f, 0.4f, 1f),
                        isDirty ? $"● dirty (bit {i})" : $"○ clean (bit {i})");
                    ImGui.SameLine();

                    if (field.Info.FieldType == typeof(bool))
                    {
                        if (ImGui.SmallButton("Toggle"))
                        {
                            behaviour.SetSyncVarValue(field.Hash, !(bool)(currentValue ?? false));
                        }
                    }
                    else
                    {
                        string popupId = $"detail_set_{i}";
                        if (ImGui.SmallButton("Set"))
                        {
                            ImGui.OpenPopup(popupId);
                        }

                        bool openModal = true;
                        if (ImGui.BeginPopupModal(popupId, ref openModal, ImGuiWindowFlags.AlwaysAutoResize))
                        {
                            string input = currentValue?.ToString() ?? "";
                            ImGui.Text($"Set {field.Info.Name}:");
                            ImGui.SetNextItemWidth(200);
                            if (ImGui.InputText("##value", ref input, 256, ImGuiInputTextFlags.EnterReturnsTrue))
                            {
                                object? newVal = ParseValue(input, field.Info.FieldType);
                                if (newVal != null)
                                    behaviour.SetSyncVarValue(field.Hash, newVal);
                                ImGui.CloseCurrentPopup();
                            }
                            if (ImGui.Button("Cancel"))
                                ImGui.CloseCurrentPopup();
                            ImGui.EndPopup();
                        }
                    }
                    ImGui.PopID();
                }
            }

            var commands = behaviour.Commands;
            if (commands.Count > 0)
            {
                ImGui.Spacing();
                ImGui.TextColored(new Vector4(1f, 0.8f, 0.3f, 1f), "Commands:");
                ImGui.Separator();

                foreach (var kvp in commands)
                {
                    var cmd = kvp.Value;
                    string label = $"[Command] {cmd.Info.Name}({string.Join(", ", cmd.ArgTypes.Select(t => t.Name))})";
                    ImGui.PushID($"detail_cmd_{kvp.Key}");
                    ImGui.Text(label);
                    ImGui.SameLine();
                    if (ImGui.SmallButton("Call"))
                    {
                        var packet = new Networking.OxySync.Packets.CommandPacket
                        {
                            NetId = behaviour.NetId,
                            MethodHash = cmd.Hash,
                            Args = Shared.OxySync.RpcSerializer.Serialize(System.Array.Empty<object>(), cmd.ArgTypes),
                        };

                        if (MultiplayerSession.IsHost)
                        {
                            if (NetworkIdentityRegistry.TryGetComponent<NetworkBehaviour>(behaviour.NetId, out var nb))
                                nb.InvokeCommand(cmd.Hash, packet.Args);
                        }
                        else
                        {
                            PacketSender.SendToHost(packet);
                        }
                    }
                    ImGui.PopID();
                }
            }

            var clientRpcs = behaviour.ClientRpcs;
            if (clientRpcs.Count > 0)
            {
                ImGui.Spacing();
                ImGui.TextColored(new Vector4(0.3f, 0.8f, 1f, 1f), "ClientRpcs:");
                ImGui.Separator();

                foreach (var kvp in clientRpcs)
                {
                    var rpc = kvp.Value;
                    string groupLabel = rpc.InterestGroup == -1 ? "" : $" [Group: {rpc.InterestGroup}]";
                    string label = $"[ClientRpc] {rpc.Info.Name}{groupLabel}({string.Join(", ", rpc.ArgTypes.Select(t => t.Name))})";
                    ImGui.PushID($"detail_rpc_{kvp.Key}");
                    ImGui.Text(label);
                    ImGui.SameLine();
                    if (ImGui.SmallButton("Call"))
                    {
                        if (MultiplayerSession.IsHost)
                        {
                            var packet = new Networking.OxySync.Packets.ClientRpcPacket
                            {
                                NetId = behaviour.NetId,
                                MethodHash = rpc.Hash,
                                Args = Shared.OxySync.RpcSerializer.Serialize(System.Array.Empty<object>(), rpc.ArgTypes),
                                TargetPlayerId = ulong.MaxValue,
                            };
                            PacketSender.SendToAllClients(packet);
                        }
                    }
                    ImGui.PopID();
                }
            }

            var targetRpcs = behaviour.TargetRpcs;
            if (targetRpcs.Count > 0)
            {
                ImGui.Spacing();
                ImGui.TextColored(new Vector4(0.8f, 0.3f, 1f, 1f), "TargetRpcs:");
                ImGui.Separator();

                foreach (var kvp in targetRpcs)
                {
                    var rpc = kvp.Value;
                    string label = $"[TargetRpc] {rpc.Info.Name}({string.Join(", ", rpc.ArgTypes.Select(t => t.Name))})";
                    ImGui.PushID($"detail_trpc_{kvp.Key}");
                    ImGui.Text(label);
                    ImGui.SameLine();
                    if (ImGui.SmallButton("Call"))
                    {
                        if (MultiplayerSession.IsHost)
                        {
                            foreach (var player in MultiplayerSession.ConnectedPlayers)
                            {
                                if (player.Value.PlayerId == MultiplayerSession.HostUserID) continue;

                                var packet = new Networking.OxySync.Packets.ClientRpcPacket
                                {
                                    NetId = behaviour.NetId,
                                    MethodHash = rpc.Hash,
                                    Args = Shared.OxySync.RpcSerializer.Serialize(System.Array.Empty<object>(), rpc.ArgTypes),
                                    TargetPlayerId = player.Value.PlayerId,
                                };
                                PacketSender.SendToPlayer(player.Value.PlayerId, packet);
                            }
                        }
                    }
                    ImGui.PopID();
                }
            }

            ImGui.Spacing();
            ImGui.Separator();
            if (ImGui.Button("Remove Component"))
            {
                UnityEngine.Object.Destroy(behaviour);
                _selectedBehaviour = null;
            }
        }

        /// <summary>
        /// Read-only inspector for behaviours bridged in from the ONI_Together_API assembly.
        /// These live in a different runtime type identity and cannot use the native dev-tool surface.
        /// Mirrors the native OxySync layout: NetId groups / behaviours / detail.
        /// </summary>
        private void DrawOxySyncForeignSection()
        {
            var foreign = OxySyncManager.Instance?.ForeignBehaviours;
            int count = foreign?.Count ?? 0;

            int bridgedCopies = Networking.OxySync.OxySync_API_Helper.BridgedAssemblyCount;

            string header = $"API (Foreign) Behaviours: {count}"
                + (bridgedCopies > 0 ? $"  [{bridgedCopies} API mod(s) bridged]" : "  [no API mod loaded]");

            if (!ImGui.CollapsingHeader(header, ImGuiTreeNodeFlags.DefaultOpen))
                return;

            if (count == 0)
            {
                ImGui.TextDisabled(bridgedCopies > 0
                    ? "  No API behaviours registered yet."
                    : "  No mod using the ONI Together API is loaded. Nothing to display.");
                return;
            }

            BuildOxySyncForeignWorldOptions();
            BuildOxySyncForeignTypeOptions(foreign);

            ImGui.SetNextItemWidth(140);
            if (ImGui.BeginCombo("World##foreign", _oxySyncForeignWorldOptions[_oxySyncForeignSelectedWorldIdx]))
            {
                for (int i = 0; i < _oxySyncForeignWorldOptions.Length; i++)
                {
                    if (ImGui.Selectable(_oxySyncForeignWorldOptions[i], _oxySyncForeignSelectedWorldIdx == i))
                        _oxySyncForeignSelectedWorldIdx = i;
                }
                ImGui.EndCombo();
            }

            ImGui.SameLine();
            ImGui.SetNextItemWidth(160);
            if (ImGui.BeginCombo("Type##foreign", _oxySyncForeignTypeNames[_oxySyncForeignSelectedTypeIdx]))
            {
                for (int i = 0; i < _oxySyncForeignTypeNames.Count; i++)
                {
                    if (ImGui.Selectable(_oxySyncForeignTypeNames[i], _oxySyncForeignSelectedTypeIdx == i))
                        _oxySyncForeignSelectedTypeIdx = i;
                }
                ImGui.EndCombo();
            }

            ImGui.SameLine();
            ImGui.SetNextItemWidth(200);
            ImGui.InputText("Search##foreign", ref _oxySyncForeignFilter, 128);

            ImGui.SameLine();
            ImGui.SetNextItemWidth(180);
            ImGui.InputText("Source mod##foreign", ref _oxySyncForeignSourceFilter, 128);

            ImGui.SameLine();
            ImGui.Checkbox("Syncing only##foreign", ref _oxySyncForeignShowSyncingOnly);

            ImGui.Separator();

            bool hasTextFilter = !string.IsNullOrEmpty(_oxySyncForeignFilter);
            bool hasSourceFilter = !string.IsNullOrEmpty(_oxySyncForeignSourceFilter);
            int selectedWorldId = _oxySyncForeignWorldIds[_oxySyncForeignSelectedWorldIdx];
            string selectedTypeName = _oxySyncForeignTypeNames[_oxySyncForeignSelectedTypeIdx];
            bool hasTypeFilter = _oxySyncForeignSelectedTypeIdx > 0;

            // Group live foreign behaviours by NetId, honouring the filters.
            var netIdGroups = new Dictionary<int, List<Networking.OxySync.ForeignSyncBehaviour>>();
            for (int i = 0; i < count; i++)
            {
                var b = foreign[i];
                if (b == null || b.IsDestroyed) continue;

                if (selectedWorldId == -1)
                {
                    if (b.InterestGroup != -1) continue;
                }
                else if (selectedWorldId >= 0)
                {
                    int myWorldId = b.GetMyWorldId();
                    if (myWorldId < 0 || myWorldId != selectedWorldId) continue;
                }

                string typeName = b.UnderlyingType.Name;
                if (hasTypeFilter && typeName != selectedTypeName) continue;

                if (hasSourceFilter)
                {
                    string sourceName = Networking.OxySync.OxySync_API_Helper.GetSourceName(b.SourceAssembly) ?? string.Empty;
                    if (sourceName.IndexOf(_oxySyncForeignSourceFilter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                }

                if (hasTextFilter)
                {
                    string netIdStr = b.NetId.ToString();
                    string behaviourIdStr = b.BehaviourId.ToString();
                    string groupStr = b.InterestGroup.ToString();
                    string goName = b.GameObject?.name ?? "?";
                    bool matchesType = typeName.IndexOf(_oxySyncForeignFilter, StringComparison.OrdinalIgnoreCase) >= 0;
                    bool matchesId = netIdStr.IndexOf(_oxySyncForeignFilter, StringComparison.OrdinalIgnoreCase) >= 0;
                    bool matchesBehaviourId = behaviourIdStr.IndexOf(_oxySyncForeignFilter, StringComparison.OrdinalIgnoreCase) >= 0;
                    bool matchesGroup = groupStr.IndexOf(_oxySyncForeignFilter, StringComparison.OrdinalIgnoreCase) >= 0;
                    bool matchesName = goName.IndexOf(_oxySyncForeignFilter, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!matchesType && !matchesId && !matchesBehaviourId && !matchesGroup && !matchesName) continue;
                }

                if (_oxySyncForeignShowSyncingOnly && MultiplayerSession.IsHost &&
                    (Time.unscaledTime - b.LastActiveSyncTime) > 2f) continue;

                int netId = b.NetId;
                if (!netIdGroups.TryGetValue(netId, out var list))
                {
                    list = new List<Networking.OxySync.ForeignSyncBehaviour>();
                    netIdGroups[netId] = list;
                }
                list.Add(b);
            }

            if (netIdGroups.Count == 0)
            {
                ImGui.TextDisabled("No API behaviours match the current filters.");
                return;
            }

            var sortedNetIds = netIdGroups.Keys.OrderBy(id => id).ToList();
            var available = ImGui.GetContentRegionAvail();

            if (ImGui.BeginTable("OxySyncForeignTable", 3, ImGuiTableFlags.Resizable | ImGuiTableFlags.NoSavedSettings,
                new Vector2(available.x, available.y - 30f)))
            {
                ImGui.TableSetupColumn("NetId Groups", ImGuiTableColumnFlags.WidthFixed, 350);
                ImGui.TableSetupColumn("Behaviours", ImGuiTableColumnFlags.WidthFixed, 300);
                ImGui.TableSetupColumn("Detail", ImGuiTableColumnFlags.WidthStretch);

                ImGui.TableNextRow();
                ImGui.TableSetColumnIndex(0);

                ImGui.BeginChild("OxySyncForeignNetIdList", new Vector2(0, 0), true);

                int totalGroups = sortedNetIds.Count;
                int totalPages = Mathf.Max(1, (totalGroups + OxySyncNetIdPageSize - 1) / OxySyncNetIdPageSize);
                _oxySyncForeignNetIdPage = Mathf.Clamp(_oxySyncForeignNetIdPage, 0, totalPages - 1);

                int startIdx = _oxySyncForeignNetIdPage * OxySyncNetIdPageSize;
                int endIdx = Mathf.Min(startIdx + OxySyncNetIdPageSize, totalGroups);

                for (int g = startIdx; g < endIdx; g++)
                {
                    int netId = sortedNetIds[g];
                    var group = netIdGroups[netId];
                    var first = group[0];
                    string goName = first.GameObject?.name ?? "?";
                    int groupCount = group.Count;
                    int interestGroup = first.InterestGroup;

                    string displayName = string.Format(global::STRINGS.UI.StripLinkFormatting(goName));
                    string label = $"{displayName} ({groupCount} behaviours) (NetID: {netId}, Group: {interestGroup})";
                    bool isSelected = netId == _oxySyncForeignSelectedNetId;

                    if (MultiplayerSession.IsHost)
                    {
                        bool anySyncing = group.Any(b => (Time.unscaledTime - b.LastActiveSyncTime) <= 2f);
                        if (anySyncing)
                            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.3f, 1f, 0.3f, 1f));
                    }

                    if (ImGui.Selectable(label, isSelected))
                    {
                        _oxySyncForeignSelectedNetId = netId;
                        _oxySyncForeignSelectedBehaviour = null;
                    }

                    if (MultiplayerSession.IsHost)
                    {
                        bool anySyncing = group.Any(b => (Time.unscaledTime - b.LastActiveSyncTime) <= 2f);
                        if (anySyncing)
                            ImGui.PopStyleColor();
                    }
                }

                ImGui.Separator();
                ImGui.Text($"Page {_oxySyncForeignNetIdPage + 1} / {totalPages} ({totalGroups} NetIds)");
                if (ImGui.Button("◀ Prev") && _oxySyncForeignNetIdPage > 0)
                    _oxySyncForeignNetIdPage--;
                ImGui.SameLine();
                if (ImGui.Button("Next ▶") && _oxySyncForeignNetIdPage < totalPages - 1)
                    _oxySyncForeignNetIdPage++;

                ImGui.EndChild();

                ImGui.TableSetColumnIndex(1);

                ImGui.BeginChild("OxySyncForeignBehaviourList", new Vector2(0, 0), true);

                if (_oxySyncForeignSelectedNetId == int.MinValue)
                {
                    ImGui.TextDisabled("Select a NetId group from the left panel");
                }
                else if (netIdGroups.TryGetValue(_oxySyncForeignSelectedNetId, out var selectedGroup))
                {
                    foreach (var b in selectedGroup)
                    {
                        string typeName = b.UnderlyingType.Name;
                        string label = $"{typeName}  (BehaviourId: {b.BehaviourId})";
                        bool isSelected = b == _oxySyncForeignSelectedBehaviour;

                        if (MultiplayerSession.IsHost && (Time.unscaledTime - b.LastActiveSyncTime) <= 2f)
                            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.3f, 1f, 0.3f, 1f));

                        if (ImGui.Selectable(label, isSelected))
                            _oxySyncForeignSelectedBehaviour = b;

                        if (MultiplayerSession.IsHost && (Time.unscaledTime - b.LastActiveSyncTime) <= 2f)
                            ImGui.PopStyleColor();
                    }
                }

                ImGui.EndChild();

                ImGui.TableSetColumnIndex(2);

                ImGui.BeginChild("OxySyncForeignDetail", new Vector2(0, 0), true);

                if (_oxySyncForeignSelectedBehaviour != null && !_oxySyncForeignSelectedBehaviour.IsDestroyed)
                {
                    DrawOxySyncForeignDetail(_oxySyncForeignSelectedBehaviour);
                }
                else
                {
                    if (_oxySyncForeignSelectedBehaviour != null)
                        _oxySyncForeignSelectedBehaviour = null;
                    if (_oxySyncForeignSelectedNetId != int.MinValue)
                        ImGui.TextDisabled("Select a behaviour from the centre panel to inspect.");
                    else
                        ImGui.TextDisabled("Select a NetId group from the left panel.");
                }

                ImGui.EndChild();

                ImGui.EndTable();
            }
        }

        private void DrawOxySyncForeignDetail(Networking.OxySync.ForeignSyncBehaviour behaviour)
        {
            behaviour.RefreshSyncVars();

            string goName = behaviour.GameObject?.name ?? "?";
            string sourceName = Networking.OxySync.OxySync_API_Helper.GetSourceName(behaviour.SourceAssembly);
            ImGui.TextColored(new Vector4(1f, 1f, 0.3f, 1f),
                $"{behaviour.UnderlyingType.Name}  (NetId: {behaviour.NetId}, BehaviourId: {behaviour.BehaviourId}, Sync: {behaviour.SyncInterval:F2}s)  [{goName}]");
            ImGui.TextColored(new Vector4(0.6f, 0.8f, 1f, 1f), $"Source mod: {sourceName}");

            if (MultiplayerSession.IsHost)
            {
                bool isSyncing = (Time.unscaledTime - behaviour.LastActiveSyncTime) <= 2f;
                if (isSyncing)
                    ImGui.TextColored(new Vector4(0.3f, 1f, 0.3f, 1f), "● Syncing");
                else
                    ImGui.TextColored(new Vector4(0.5f, 0.5f, 0.5f, 1f), "○ Idle");
            }
            else
            {
                ImGui.TextDisabled("Sync status only available on host");
            }

            if (MultiplayerSession.IsHost)
            {
                float lastActive = Time.unscaledTime - behaviour.LastActiveSyncTime;
                float lastCheck = Time.unscaledTime - behaviour.LastSyncTime;
                ImGui.Text($"Last synced: {lastActive:F1}s ago  |  Last check: {lastCheck:F1}s ago");
            }
            else
            {
                ImGui.TextDisabled("Last synced: N/A (client)");
            }

            int ig = behaviour.InterestGroup;
            ImGui.TextColored(new Vector4(0.3f, 1f, 1f, 1f),
                ig == -1 ? "Interest Group: -1 (broadcast)" : $"Interest Group: {ig}");

            ImGui.Separator();

            int fieldCount = behaviour.SyncVarCount;

            ulong dirtyMask = behaviour.SyncVarDirtyBits;
            int dirtyCount = 0;
            for (int b = 0; b < 64; b++)
                if ((dirtyMask & (1UL << b)) != 0) dirtyCount++;

            ImGui.Spacing();
            ImGui.TextColored(new Vector4(1f, 0.8f, 0.3f, 1f),
                $"Dirty Mask: 0x{dirtyMask:X16}  ({dirtyCount} / {fieldCount} dirty)");
            ImGui.TextDisabled("Bit i = SyncVar index i. Cleared each sync tick.");

            ImGui.Spacing();
            for (int bit = 0; bit < 64; bit++)
            {
                bool isDirty = (dirtyMask & (1UL << bit)) != 0;
                bool registered = bit < fieldCount;
                var color = isDirty
                    ? new Vector4(1f, 0.3f, 0.2f, 1f)
                    : registered
                        ? new Vector4(0.3f, 1f, 0.3f, 1f)
                        : new Vector4(0.45f, 0.45f, 0.45f, 0.5f);

                ImGui.PushID($"foreign_dirtybit_{bit}");
                ImGui.TextColored(color, $"{bit:D2}");
                if (ImGui.IsItemHovered())
                {
                    string fieldName = registered ? behaviour.GetSyncVar(bit).Name : "unregistered";
                    ImGui.SetTooltip($"Bit {bit}: {(isDirty ? "DIRTY" : "clean")}\n{fieldName}");
                }
                ImGui.PopID();

                if ((bit % 8) != 7)
                    ImGui.SameLine();
            }

            ImGui.Spacing();
            if (ImGui.SmallButton("Mark All Dirty") && MultiplayerSession.IsHost)
                behaviour.MarkAllDirty();
            ImGui.SameLine();
            ImGui.TextDisabled("(consumed on next sync tick)");
            ImGui.Separator();

            if (fieldCount > 0)
            {
                ImGui.TextColored(new Vector4(0.3f, 1f, 0.3f, 1f), "SyncVars:");
                ImGui.Separator();

                for (int i = 0; i < fieldCount; i++)
                {
                    var field = behaviour.GetSyncVar(i);
                    var value = field.GetValue();
                    string groupLabel = field.InterestGroup == -1 ? "" : $" [Group: {field.InterestGroup}]";

                    ImGui.PushID($"foreign_syncvar_{i}");
                    ImGui.Text($"{field.Name}{groupLabel} ({field.FieldType.Name}): {value?.ToString() ?? "null"}");
                    ImGui.SameLine();

                    bool isDirty = (behaviour.SyncVarDirtyBits & (1UL << i)) != 0;
                    ImGui.TextColored(
                        isDirty ? new Vector4(1f, 0.3f, 0.2f, 1f) : new Vector4(0.4f, 0.6f, 0.4f, 1f),
                        isDirty ? $"● dirty (bit {i})" : $"○ clean (bit {i})");
                    ImGui.SameLine();

                    if (field.FieldType == typeof(bool))
                    {
                        if (ImGui.SmallButton("Toggle"))
                        {
                            field.SetValue(!(bool)(value ?? false));
                            behaviour.MarkSyncVarDirty(field.Hash);
                            behaviour.RefreshSyncVars();
                        }
                    }
                    else
                    {
                        string popupId = $"foreign_detail_set_{i}";
                        if (ImGui.SmallButton("Set"))
                        {
                            ImGui.OpenPopup(popupId);
                        }

                        bool openModal = true;
                        if (ImGui.BeginPopupModal(popupId, ref openModal, ImGuiWindowFlags.AlwaysAutoResize))
                        {
                            string input = value?.ToString() ?? "";
                            ImGui.Text($"Set {field.Name}:");
                            ImGui.SetNextItemWidth(200);
                            if (ImGui.InputText("##value", ref input, 256, ImGuiInputTextFlags.EnterReturnsTrue))
                            {
                                object? newVal = ParseValue(input, field.FieldType);
                                if (newVal != null)
                                {
                                    field.SetValue(newVal);
                                    behaviour.MarkSyncVarDirty(field.Hash);
                                    behaviour.RefreshSyncVars();
                                }
                                ImGui.CloseCurrentPopup();
                            }
                            if (ImGui.Button("Cancel"))
                                ImGui.CloseCurrentPopup();
                            ImGui.EndPopup();
                        }
                    }
                    ImGui.PopID();
                }
            }

            DrawOxySyncForeignRpcSection(behaviour, "Commands", new Vector4(1f, 0.8f, 0.3f, 1f), OxySyncRpcKind.Command);
            DrawOxySyncForeignRpcSection(behaviour, "ClientRpcs", new Vector4(0.3f, 0.8f, 1f, 1f), OxySyncRpcKind.ClientRpc);
            DrawOxySyncForeignRpcSection(behaviour, "TargetRpcs", new Vector4(0.8f, 0.3f, 1f, 1f), OxySyncRpcKind.TargetRpc);
        }

        private enum OxySyncRpcKind
        {
            Command,
            ClientRpc,
            TargetRpc,
        }

        private void DrawOxySyncForeignRpcSection(Networking.OxySync.ForeignSyncBehaviour behaviour, string title, Vector4 color, OxySyncRpcKind kind)
        {
            var methods = kind switch
            {
                OxySyncRpcKind.Command => behaviour.Commands,
                OxySyncRpcKind.ClientRpc => behaviour.ClientRpcs,
                _ => behaviour.TargetRpcs,
            };

            if (methods == null || methods.Count == 0)
                return;

            ImGui.Spacing();
            ImGui.TextColored(color, $"{title}:");
            ImGui.Separator();

            foreach (var method in methods)
            {
                string groupLabel = method.InterestGroup == -1 ? "" : $" [Group: {method.InterestGroup}]";
                string label = $"[{title.TrimEnd('s')}] {method.Name}{groupLabel}({string.Join(", ", method.ArgTypes.Select(t => t.Name))})";

                ImGui.PushID($"foreign_detail_{title}_{method.Hash}");
                ImGui.Text(label);
                ImGui.SameLine();

                bool canCall = kind == OxySyncRpcKind.Command || MultiplayerSession.IsHost;

                if (canCall)
                {
                    if (ImGui.SmallButton("Call"))
                    {
                        byte[] args = Shared.OxySync.RpcSerializer.Serialize(System.Array.Empty<object>(), method.ArgTypes);

                        switch (kind)
                        {
                            case OxySyncRpcKind.Command:
                                if (MultiplayerSession.IsHost)
                                {
                                    behaviour.InvokeCommand(method.Hash, args);
                                }
                                else
                                {
                                    PacketSender.SendToHost(new Networking.OxySync.Packets.CommandPacket
                                    {
                                        NetId = behaviour.NetId,
                                        BehaviourId = behaviour.BehaviourId,
                                        MethodHash = method.Hash,
                                        Args = args,
                                    });
                                }
                                break;

                            case OxySyncRpcKind.ClientRpc:
                                if (MultiplayerSession.IsHost)
                                {
                                    PacketSender.SendToAllClients(new Networking.OxySync.Packets.ClientRpcPacket
                                    {
                                        NetId = behaviour.NetId,
                                        BehaviourId = behaviour.BehaviourId,
                                        MethodHash = method.Hash,
                                        Args = args,
                                        TargetPlayerId = ulong.MaxValue,
                                    });
                                }
                                break;

                            case OxySyncRpcKind.TargetRpc:
                                if (MultiplayerSession.IsHost)
                                {
                                    foreach (var player in MultiplayerSession.ConnectedPlayers)
                                    {
                                        if (player.Value.PlayerId == MultiplayerSession.HostUserID) continue;

                                        PacketSender.SendToPlayer(player.Value.PlayerId, new Networking.OxySync.Packets.ClientRpcPacket
                                        {
                                            NetId = behaviour.NetId,
                                            BehaviourId = behaviour.BehaviourId,
                                            MethodHash = method.Hash,
                                            Args = args,
                                            TargetPlayerId = player.Value.PlayerId,
                                        });
                                    }
                                }
                                break;
                        }
                    }
                }
                else
                {
                    ImGui.TextDisabled("(host only)");
                }
                ImGui.PopID();
            }
        }

        private static object? ParseValue(string input, Type targetType)
        {
            try
            {
                if (targetType == typeof(int)) return int.Parse(input);
                if (targetType == typeof(float)) return float.Parse(input);
                if (targetType == typeof(byte)) return byte.Parse(input);
                if (targetType == typeof(long)) return long.Parse(input);
                if (targetType == typeof(double)) return double.Parse(input);
                if (targetType == typeof(string)) return input;
                if (targetType == typeof(bool)) return bool.Parse(input);
            }
            catch { }
            return null;
        }

        private void BuildOxySyncWorldOptions()
        {
            var worldList = new List<string> { "All", "Group -1 (Broadcast)" };
            var idList = new List<int> { -2, -1 };

            if (ClusterManager.Instance != null)
            {
                foreach (var world in ClusterManager.Instance.WorldContainers)
                {
                    if (world != null)
                    {
                        string name = world.GetProperName();
                        if (name.Length > 30)
                            name = name[..30] + "…";
                        worldList.Add($"World {world.id}: {name}");
                        idList.Add(world.id);
                    }
                }
            }

            _oxySyncWorldOptions = worldList.ToArray();
            _oxySyncWorldIds = idList.ToArray();

            if (_oxySyncSelectedWorldIdx >= _oxySyncWorldOptions.Length)
                _oxySyncSelectedWorldIdx = 0;
        }

        private void BuildOxySyncTypeOptions(IReadOnlyList<NetworkBehaviour> behaviours)
        {
            var types = new HashSet<string>();
            for (int i = 0; i < behaviours.Count; i++)
            {
                if (!behaviours[i].IsNullOrDestroyed())
                    types.Add(behaviours[i].GetType().Name);
            }

            _oxySyncTypeNames = new List<string> { "All" };
            _oxySyncTypeNames.AddRange(types.OrderBy(t => t));

            if (_oxySyncSelectedTypeIdx >= _oxySyncTypeNames.Count)
                _oxySyncSelectedTypeIdx = 0;
        }

        private void BuildOxySyncForeignWorldOptions()
        {
            var worldList = new List<string> { "All", "Group -1 (Broadcast)" };
            var idList = new List<int> { -2, -1 };

            if (ClusterManager.Instance != null)
            {
                foreach (var world in ClusterManager.Instance.WorldContainers)
                {
                    if (world != null)
                    {
                        string name = world.GetProperName();
                        if (name.Length > 30)
                            name = name[..30] + "…";
                        worldList.Add($"World {world.id}: {name}");
                        idList.Add(world.id);
                    }
                }
            }

            _oxySyncForeignWorldOptions = worldList.ToArray();
            _oxySyncForeignWorldIds = idList.ToArray();

            if (_oxySyncForeignSelectedWorldIdx >= _oxySyncForeignWorldOptions.Length)
                _oxySyncForeignSelectedWorldIdx = 0;
        }

        private void BuildOxySyncForeignTypeOptions(IReadOnlyList<Networking.OxySync.ForeignSyncBehaviour> behaviours)
        {
            var types = new HashSet<string>();
            for (int i = 0; i < behaviours.Count; i++)
            {
                if (behaviours[i] != null && !behaviours[i].IsDestroyed)
                    types.Add(behaviours[i].UnderlyingType.Name);
            }

            _oxySyncForeignTypeNames = new List<string> { "All" };
            _oxySyncForeignTypeNames.AddRange(types.OrderBy(t => t));

            if (_oxySyncForeignSelectedTypeIdx >= _oxySyncForeignTypeNames.Count)
                _oxySyncForeignSelectedTypeIdx = 0;
        }
    }
}
#endif
