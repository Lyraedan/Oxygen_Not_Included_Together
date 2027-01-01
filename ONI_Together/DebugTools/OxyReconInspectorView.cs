#if DEBUG

using System;
using System.Collections.Generic;
using ImGuiNET;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync;
using ONI_Together.Networking.OxySync.OxyRecon;
using UnityEngine;

namespace ONI_Together.DebugTools
{
	internal sealed class OxyReconInspectorView
	{
		private struct Location
		{
			public int WorldId;
			public string WorldName;
			public int RegionX;
			public int RegionY;
			public int ChunkX;
			public int ChunkY;
			public int LocalIndex;
			public int Cell;
		}

		private bool _followCursor = true;
		private bool _hasLocation;
		private Location _location;
		private int _manualWorldId;
		private int _manualRegionX;
		private int _manualRegionY;
		private int _manualLocalIndex;
		private float _nextLocationRefresh;
		private float _nextInspectionRefresh;

		private string _selectedDomain = string.Empty;
		private bool _cacheValid;
		private string _cachedSelectedDomain = string.Empty;
		private ReconChunkKey _cachedChunk;
		private readonly List<string> _cachedDomainNames = new List<string>();
		private readonly List<ReconChunkInspection> _cachedRows = new List<ReconChunkInspection>();
		private readonly List<ReconChunkInspection> _cachedSiblings = new List<ReconChunkInspection>();
		private readonly List<ReconciliationEvent> _cachedEvents = new List<ReconciliationEvent>();

		public bool HasLocation => _hasLocation;
		public ReconChunkKey SelectedChunk => new ReconChunkKey(
			_location.WorldId, _location.ChunkX, _location.ChunkY);
		public string SelectedWorldName => _location.WorldName;

		public void DrawHeader()
		{
			UpdateLocation();
			RefreshCache(force: false);
			if (!_hasLocation)
			{
				ImGui.TextDisabled("Location unavailable: no active world or grid.");
				return;
			}

			bool follow = _followCursor;
			if (ImGui.Checkbox("Follow cursor", ref follow))
			{
				_followCursor = follow;
				_nextLocationRefresh = 0f;
			}
			ImGui.SameLine();
			if (ImGui.Button("Lock"))
				_followCursor = false;
			ImGui.SameLine();
			ImGui.TextDisabled("|");
			ImGui.SameLine();
			ImGui.Text("Location");
			ImGui.SameLine();

			DrawLocationSelectors();

			ImGui.SameLine();
			if (ImGui.Button("Copy"))
				ImGui.SetClipboardText(DescribeLocation());

			ImGui.TextDisabled(DescribeLocation());
		}

		private void DrawLocationSelectors()
		{
			ImGui.SetNextItemWidth(85f);
			if (ImGui.BeginCombo("##InspectorWorld", $"World {_location.WorldId}"))
			{
				var worlds = ReconWorlds.GetKnownWorldIds();
				for (int i = 0; i < worlds.Count; i++)
				{
					int worldId = worlds[i];
					bool selected = worldId == _manualWorldId;
					string label = $"World {worldId} · {GetWorldName(worldId)}";
					if (ImGui.Selectable(label, selected))
					{
						_manualWorldId = worldId;
						_followCursor = false;
						ApplyManualLocation();
					}
					if (selected)
						ImGui.SetItemDefaultFocus();
				}
				ImGui.EndCombo();
			}

			ImGui.SameLine();
			ImGui.SetNextItemWidth(42f);
			if (ImGui.InputInt("RX", ref _manualRegionX, 1, 1))
			{
				_manualRegionX = Mathf.Max(0, _manualRegionX);
				_followCursor = false;
				ApplyManualLocation();
			}
			ImGui.SameLine();
			ImGui.SetNextItemWidth(42f);
			if (ImGui.InputInt("RY", ref _manualRegionY, 1, 1))
			{
				_manualRegionY = Mathf.Max(0, _manualRegionY);
				_followCursor = false;
				ApplyManualLocation();
			}
			ImGui.SameLine();
			ImGui.SetNextItemWidth(72f);
			if (ImGui.BeginCombo("##InspectorLocal", $"Local {_manualLocalIndex}"))
			{
				for (int i = 0; i < 4; i++)
				{
					bool selected = i == _manualLocalIndex;
					if (ImGui.Selectable($"Local {i}  ({i % 2},{i / 2})", selected))
					{
						_manualLocalIndex = i;
						_followCursor = false;
						ApplyManualLocation();
					}
					if (selected)
						ImGui.SetItemDefaultFocus();
				}
				ImGui.EndCombo();
			}
		}

		private void UpdateLocation()
		{
			if (_followCursor)
			{
				if (Time.unscaledTime < _nextLocationRefresh)
					return;
				_nextLocationRefresh = Time.unscaledTime + 0.1f;
				if (TryResolveCursorLocation(out var cursorLocation))
				{
					bool changed = !_hasLocation || !SameLocation(cursorLocation, _location);
					_location = cursorLocation;
					_hasLocation = true;
					SyncManualFromLocation();
					if (changed)
						_cacheValid = false;
				}
				return;
			}

			if (!_hasLocation)
			{
				if (TryResolveCursorLocation(out var fallback))
				{
					_location = fallback;
					_hasLocation = true;
					SyncManualFromLocation();
					_cacheValid = false;
				}
			}
		}

		private static bool SameLocation(Location a, Location b)
		{
			return a.WorldId == b.WorldId && a.ChunkX == b.ChunkX && a.ChunkY == b.ChunkY;
		}

		private void SyncManualFromLocation()
		{
			_manualWorldId = _location.WorldId;
			_manualRegionX = _location.RegionX;
			_manualRegionY = _location.RegionY;
			_manualLocalIndex = _location.LocalIndex;
		}

		private void ApplyManualLocation()
		{
			int chunkX = _manualRegionX * 2 + (_manualLocalIndex % 2);
			int chunkY = _manualRegionY * 2 + (_manualLocalIndex / 2);
			_location.WorldId = _manualWorldId;
			_location.WorldName = GetWorldName(_manualWorldId);
			_location.RegionX = _manualRegionX;
			_location.RegionY = _manualRegionY;
			_location.ChunkX = chunkX;
			_location.ChunkY = chunkY;
			_location.LocalIndex = _manualLocalIndex;
			int width = Mathf.Max(1, Grid.WidthInCells);
			_location.Cell = Grid.XYToCell(
				Mathf.Clamp(chunkX * WorldChunkHelper.ChunkSize + 8, 0, width - 1),
				Mathf.Clamp(chunkY * WorldChunkHelper.ChunkSize + 8, 0, Mathf.Max(0, Grid.HeightInCells - 1)));
			_hasLocation = true;
			_cacheValid = false;
			RefreshCache(force: true);
		}

		private static bool TryResolveCursorLocation(out Location location)
		{
			location = default;
			if (ClusterManager.Instance == null || Grid.WidthInCells <= 0 || Grid.HeightInCells <= 0)
				return false;

			Vector3 cursor = PlayerController.GetCursorPos(KInputManager.GetMousePos());
			var world = ClusterManager.Instance.GetWorldFromPosition(cursor);
			if (world == null)
				world = ClusterManager.Instance.activeWorld;
			if (world == null)
				return false;

			int cell = Grid.PosToCell(cursor);
			if (cell < 0 || cell >= Grid.CellCount)
				cell = Grid.XYToCell(world.WorldOffset.x + world.WorldSize.x / 2,
					world.WorldOffset.y + world.WorldSize.y / 2);
			Grid.CellToXY(cell, out int x, out int y);
			int startX = world.WorldOffset.x;
			int startY = world.WorldOffset.y;
			int endX = startX + world.WorldSize.x;
			int endY = startY + world.WorldSize.y;
			if (x < startX || x >= endX || y < startY || y >= endY)
			{
				x = startX + world.WorldSize.x / 2;
				y = startY + world.WorldSize.y / 2;
				cell = Grid.XYToCell(x, y);
			}

			var (chunkX, chunkY) = WorldChunkHelper.CellToChunk(cell);
			location = new Location
			{
				WorldId = world.id,
				WorldName = GetWorldName(world.id),
				ChunkX = chunkX,
				ChunkY = chunkY,
				RegionX = chunkX / 2,
				RegionY = chunkY / 2,
				LocalIndex = (chunkY & 1) * 2 + (chunkX & 1),
				Cell = cell,
			};
			return true;
		}

		private static string GetWorldName(int worldId)
		{
			if (ClusterManager.Instance != null)
			{
				var world = ClusterManager.Instance.GetWorld(worldId);
				if (world != null)
				{
					if (!string.IsNullOrEmpty(world.overrideName))
						return world.overrideName;
					if (!string.IsNullOrEmpty(world.worldName))
						return world.worldName;
				}
			}
			return "World " + worldId;
		}

		private string DescribeLocation()
		{
			if (!_hasLocation)
				return "No location";
			int chunkSize = WorldChunkHelper.ChunkSize;
			int x0 = _location.ChunkX * chunkSize;
			int y0 = _location.ChunkY * chunkSize;
			return $"World {_location.WorldId} \"{_location.WorldName}\" > Region ({_location.RegionX},{_location.RegionY}) > " +
				$"Chunk ({_location.ChunkX},{_location.ChunkY}) local {_location.LocalIndex} · " +
				$"cells x={x0}..{x0 + chunkSize - 1} y={y0}..{y0 + chunkSize - 1}";
		}

		private void RefreshCache(bool force)
		{
			if (!_hasLocation)
				return;
			if (!force && _cacheValid && Time.unscaledTime < _nextInspectionRefresh
				&& _cachedChunk == SelectedChunk && _cachedSelectedDomain == _selectedDomain)
				return;

			_nextInspectionRefresh = Time.unscaledTime + 0.25f;
			_cachedChunk = SelectedChunk;
			_cachedDomainNames.Clear();
			_cachedRows.Clear();
			_cachedSiblings.Clear();
			_cachedEvents.Clear();

			var sources = ReconciliationInspectionRegistry.GetAll();
			for (int i = 0; i < sources.Count; i++)
			{
				_cachedDomainNames.Add(sources[i].DomainName);
				_cachedRows.Add(sources[i].Inspect(_cachedChunk));
			}

			if (string.IsNullOrEmpty(_selectedDomain) || !_cachedDomainNames.Contains(_selectedDomain))
				_selectedDomain = _cachedDomainNames.Count > 0 ? _cachedDomainNames[0] : string.Empty;

			_cachedSelectedDomain = _selectedDomain;
			var selectedSource = FindSource(sources, _selectedDomain);
			if (selectedSource != null)
			{
				for (int local = 0; local < 4; local++)
				{
					var sibling = new ReconChunkKey(
						_cachedChunk.WorldId,
						_cachedChunk.Region.RegionX * 2 + (local % 2),
						_cachedChunk.Region.RegionY * 2 + (local / 2));
					_cachedSiblings.Add(selectedSource.Inspect(sibling));
				}

				var diagnostics = ReconciliationDiagnostics.GetOrCreate(_selectedDomain);
				var events = diagnostics.GetRecentEvents();
				for (int i = 0; i < events.Count; i++)
				{
					if (events[i].HasChunk && events[i].Chunk == _cachedChunk)
						_cachedEvents.Add(events[i]);
				}
			}
			_cacheValid = true;
		}

		private static IReconciliationInspectionSource FindSource(
			List<IReconciliationInspectionSource> sources, string domain)
		{
			for (int i = 0; i < sources.Count; i++)
			{
				if (sources[i].DomainName == domain)
					return sources[i];
			}
			return null;
		}

		public bool TryGetCachedState(string domain, out ReconInspectState state)
		{
			state = ReconInspectState.Unknown;
			if (!_cacheValid)
				return false;
			for (int i = 0; i < _cachedDomainNames.Count; i++)
			{
				if (_cachedDomainNames[i] == domain)
				{
					state = _cachedRows[i].State;
					return true;
				}
			}
			return false;
		}

		public void Draw()
		{
			if (!_hasLocation)
			{
				ImGui.TextDisabled("Select a world, region and chunk to inspect.");
				return;
			}
			RefreshCache(force: false);
			if (_cachedRows.Count == 0)
			{
				ImGui.TextDisabled("No OxyRecon domains registered.");
				return;
			}

			bool isHost = MultiplayerSession.IsHost;
			bool isClient = MultiplayerSession.IsClient && !isHost;
			bool offline = !isHost && !isClient;

			DrawSummary(isHost, isClient, offline);
			DrawDomainTable(isHost, isClient, offline);
			if (!_cacheValid)
				RefreshCache(force: true);

			if (string.IsNullOrEmpty(_selectedDomain)
				|| !_cachedDomainNames.Contains(_selectedDomain))
				return;

			ImGui.Separator();
			float availableHeight = Mathf.Max(220f, ImGui.GetContentRegionAvail().y);
			float halfWidth = Mathf.Max(300f, ImGui.GetContentRegionAvail().x * 0.5f - 4f);
			ImGui.BeginChild("OxyReconInspectorManifest", new Vector2(halfWidth, availableHeight), true);
			DrawManifestPane(isHost, isClient, offline);
			ImGui.EndChild();
			ImGui.SameLine();
			ImGui.BeginChild("OxyReconInspectorDetail", new Vector2(0f, availableHeight), true);
			DrawChunkDetail(isHost, isClient, offline);
			ImGui.EndChild();
		}

		private void DrawSummary(bool isHost, bool isClient, bool offline)
		{
			if (isHost)
			{
				ImGui.TextDisabled("Host view shows authoritative hashes and snapshot sends. Client local hashes require a client-side view.");
				return;
			}
			if (offline)
			{
				ImGui.TextDisabled("Offline: local presence only. No authoritative host manifest is available.");
				return;
			}

			int inSync = 0;
			int reconciling = 0;
			int needs = 0;
			int unknown = 0;
			int fogged = 0;
			int errors = 0;
			for (int i = 0; i < _cachedRows.Count; i++)
			{
				switch (_cachedRows[i].State)
				{
					case ReconInspectState.InSync:
						inSync++;
						break;
					case ReconInspectState.SnapshotRequested:
					case ReconInspectState.ReceivingSnapshot:
					case ReconInspectState.Applying:
					case ReconInspectState.Confirming:
						reconciling++;
						break;
					case ReconInspectState.ManifestMismatch:
					case ReconInspectState.NeedsReconciliation:
						needs++;
						break;
					case ReconInspectState.FogSuppressed:
						fogged++;
						break;
					case ReconInspectState.Error:
					case ReconInspectState.Stalled:
						errors++;
						break;
					default:
						unknown++;
						break;
				}
			}

			SummaryItem("In sync", inSync, new Vector4(0.4f, 0.95f, 0.5f, 1f), false);
			SummaryItem("Reconciling", reconciling, new Vector4(0.4f, 0.75f, 1f, 1f), true);
			SummaryItem("Needs reconciliation", needs, new Vector4(1f, 0.75f, 0.3f, 1f), true);
			SummaryItem("Awaiting manifest", unknown, new Vector4(0.65f, 0.65f, 0.65f, 1f), true);
			SummaryItem("Fogged", fogged, new Vector4(0.6f, 0.6f, 0.65f, 1f), true);
			SummaryItem("Errors", errors, new Vector4(1f, 0.4f, 0.4f, 1f), true);
		}

		private static void SummaryItem(string label, int count, Vector4 color, bool sameLine)
		{
			if (sameLine)
				ImGui.SameLine();
			ImGui.TextColored(color, $"{label}: {count}");
		}

		private void DrawDomainTable(bool isHost, bool isClient, bool offline)
		{
			int columns = isHost ? 5 : 7;
			var flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable
				| ImGuiTableFlags.ScrollY | ImGuiTableFlags.NoSavedSettings;
			float height = Mathf.Min(210f, Mathf.Max(130f, _cachedRows.Count * 30f + 38f));
			if (!ImGui.BeginTable("OxyReconInspectDomains", columns, flags, new Vector2(0f, height)))
				return;

			ImGui.TableSetupColumn("Domain", ImGuiTableColumnFlags.WidthStretch);
			ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, 150f);
			if (isHost)
			{
				ImGui.TableSetupColumn("Host hash", ImGuiTableColumnFlags.WidthFixed, 90f);
				ImGui.TableSetupColumn("Recs", ImGuiTableColumnFlags.WidthFixed, 50f);
				ImGui.TableSetupColumn("Recent activity", ImGuiTableColumnFlags.WidthStretch);
			}
			else
			{
				ImGui.TableSetupColumn("Local", ImGuiTableColumnFlags.WidthFixed, 80f);
				ImGui.TableSetupColumn("Expected", ImGuiTableColumnFlags.WidthFixed, 80f);
				ImGui.TableSetupColumn("Recs", ImGuiTableColumnFlags.WidthFixed, 50f);
				ImGui.TableSetupColumn("Age", ImGuiTableColumnFlags.WidthFixed, 60f);
				ImGui.TableSetupColumn("Activity", ImGuiTableColumnFlags.WidthStretch);
			}
			ImGui.TableHeadersRow();

			for (int i = 0; i < _cachedRows.Count; i++)
			{
				string domain = _cachedDomainNames[i];
				var row = _cachedRows[i];
				bool selected = domain == _selectedDomain;
				ImGui.TableNextRow();

				ImGui.TableSetColumnIndex(0);
				if (ImGui.Selectable(domain, selected))
				{
					if (_selectedDomain != domain)
					{
						_selectedDomain = domain;
						_cacheValid = false;
					}
				}

				ImGui.TableSetColumnIndex(1);
				if (isHost)
				{
					TextColored(new Vector4(0.4f, 0.95f, 0.5f, 1f), "Authoritative");
					ImGui.TableSetColumnIndex(2);
					DrawHashCell(row.ChunkLevel.HostHash, row.ChunkLevel.HostKnown);
					ImGui.TableSetColumnIndex(3);
					ImGui.Text(row.ChunkLevel.HostKnown ? row.ChunkLevel.HostRecords.ToString() : "-");
					ImGui.TableSetColumnIndex(4);
					ImGui.TextUnformatted(HostActivity(row));
				}
				else
				{
					ReconInspectState state = offline ? ReconInspectState.Unknown : row.State;
					ImGui.TextColored(StateColor(state), offline ? "Local only" : StateLabel(row));
					ImGui.TableSetColumnIndex(2);
					DrawHashCell(row.ChunkLevel.LocalHash, row.ChunkLevel.LocalKnown);
					ImGui.TableSetColumnIndex(3);
					DrawExpectedEvidenceCell(row, offline);
					ImGui.TableSetColumnIndex(4);
					ImGui.Text(row.ChunkLevel.LocalKnown ? row.ChunkLevel.LocalRecords.ToString() : "-");
					ImGui.TableSetColumnIndex(5);
					ImGui.TextUnformatted(offline ? "-" : FormatAge(GetEvidenceTime(row)));
					ImGui.TableSetColumnIndex(6);
					ImGui.TextUnformatted(offline ? "No host manifest in this session" : ClientActivity(row));
				}
			}
			ImGui.EndTable();
		}

		private void DrawManifestPane(bool isHost, bool isClient, bool offline)
		{
			ImGui.TextColored(new Vector4(0.4f, 0.9f, 1f, 1f), $"Manifest · {_selectedDomain}");
			if (_cachedSiblings.Count < 4)
				return;

			var root = _cachedSiblings[_location.LocalIndex];
			int newestRevision = GetNewestExpectedRevision(root);
			bool worldStale = IsStale(root.World, newestRevision);
			bool regionStale = IsStale(root.Region, newestRevision);
			bool anyStale = worldStale || regionStale;
			bool showComparison = isClient;
			var flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.NoSavedSettings;
			if (!ImGui.BeginTable("OxyReconManifestTable", 4, flags))
				return;
			ImGui.TableSetupColumn("Location", ImGuiTableColumnFlags.WidthStretch);
			ImGui.TableSetupColumn(isHost ? "Host hash" : "Expected", ImGuiTableColumnFlags.WidthFixed, 68f);
			ImGui.TableSetupColumn("Local", ImGuiTableColumnFlags.WidthFixed, 68f);
			ImGui.TableSetupColumn("State", ImGuiTableColumnFlags.WidthFixed, 64f);
			ImGui.TableHeadersRow();

			DrawManifestRow($"World {root.Chunk.WorldId} \"{_location.WorldName}\"", root.World,
				false, false, isHost, isClient, offline, worldStale, out _);
			DrawManifestRow($"Region ({_location.RegionX},{_location.RegionY})", root.Region,
				false, false, isHost, isClient, offline, regionStale, out _);
			for (int local = 0; local < _cachedSiblings.Count; local++)
			{
				var sibling = _cachedSiblings[local];
				bool selected = local == _location.LocalIndex;
				string label = $"Chunk ({sibling.Chunk.ChunkX},{sibling.Chunk.ChunkY})";
				if (selected)
					label += "  <";
				int siblingNewest = GetNewestExpectedRevision(sibling);
				bool chunkStale = IsStale(sibling.ChunkLevel, siblingNewest);
				if (chunkStale)
					anyStale = true;
				if (DrawManifestRow(label, sibling.ChunkLevel, true, selected, isHost, isClient, offline, chunkStale, out bool clicked)
					&& clicked)
				{
					_manualLocalIndex = local;
					_followCursor = false;
					ApplyManualLocation();
				}
			}
			ImGui.EndTable();

			ImGui.TextDisabled("Hashes are shortened; hover for the full value.");
			if (anyStale)
				ImGui.TextDisabled("stale = older manifest superseded by a newer manifest at another level.");
			if (!showComparison && !isHost && !offline)
				ImGui.TextDisabled("No comparison available.");
		}

		private bool DrawManifestRow(
			string label,
			ReconHashLevelInspection level,
			bool chunk,
			bool selected,
			bool isHost,
			bool isClient,
			bool offline,
			bool stale,
			out bool clicked)
		{
			clicked = false;
			ImGui.TableNextRow();
			ImGui.TableSetColumnIndex(0);
			if (chunk)
			{
				if (selected)
					ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.4f, 0.9f, 1f, 1f));
				clicked = ImGui.Selectable(label, selected);
				if (selected)
					ImGui.PopStyleColor();
			}
			else
			{
				ImGui.TextUnformatted(label);
			}

			ImGui.TableSetColumnIndex(1);
			if (isHost)
				DrawHashCell(level.HostHash, level.HostKnown);
			else if (offline)
				ImGui.TextDisabled("-");
			else
				DrawHashCell(level.ExpectedHash, level.ExpectedKnown);

			ImGui.TableSetColumnIndex(2);
			DrawHashCell(level.LocalHash, level.LocalKnown);

			ImGui.TableSetColumnIndex(3);
			if (isHost)
			{
				ImGui.TextDisabled(level.HostKnown ? "authoritative" : "-");
			}
			else if (stale)
			{
				ImGui.TextDisabled("stale");
			}
			else if (isClient && level.ExpectedKnown && level.LocalKnown)
			{
				bool match = level.ExpectedHash == level.LocalHash;
				ImGui.TextColored(match ? new Vector4(0.4f, 0.95f, 0.5f, 1f) : new Vector4(1f, 0.75f, 0.3f, 1f),
					match ? "match" : "differs");
			}
			else
			{
				ImGui.TextDisabled("-");
			}
			return clicked;
		}

		private void DrawChunkDetail(bool isHost, bool isClient, bool offline)
		{
			var row = _cachedRows[FindRowIndex(_selectedDomain)];
			ImGui.TextColored(new Vector4(0.4f, 0.9f, 1f, 1f),
				$"{_selectedDomain} · Chunk {row.Chunk.WorldId}:{row.Chunk.ChunkX},{row.Chunk.ChunkY}");
			if (isHost)
				TextColored(new Vector4(0.4f, 0.95f, 0.5f, 1f), "Status: Authoritative");
			else if (offline)
				ImGui.TextDisabled("Status: Local only");
			else
				TextColored(StateColor(row.State), "Status: " + StateLabel(row));

			ImGui.Separator();
			if (ImGui.BeginTable("OxyReconChunkDetail", 2,
				ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.NoSavedSettings))
			{
				ImGui.TableSetupColumn("Field", ImGuiTableColumnFlags.WidthFixed, 150f);
				ImGui.TableSetupColumn("Value", ImGuiTableColumnFlags.WidthStretch);
				ImGui.TableHeadersRow();
				int newestRevision = isHost ? int.MinValue : GetNewestExpectedRevision(row);
				DetailRow("World manifest", ManifestSummary(row.World, isHost, IsStale(row.World, newestRevision)));
				DetailRow("Region manifest", ManifestSummary(row.Region, isHost, IsStale(row.Region, newestRevision)));
				DetailRow("Chunk manifest", ManifestSummary(row.ChunkLevel, isHost, IsStale(row.ChunkLevel, newestRevision)));
				if (!isHost && !offline && row.EvidenceLevel != ReconInspectLevel.None)
					DetailRow("Verification", VerificationSummary(row));
				if (isHost)
				{
					DetailRow("Host snapshot", row.HostSnapshotKnown
						? $"rev {row.HostSnapshotRevision} · {row.HostSnapshotParts} parts · {row.HostSnapshotRecords} recs to {RecipientName(row.HostSnapshotRecipient)} · {FormatAge(row.HostSnapshotAt)} ago"
						: "No snapshot sent for this chunk");
				}
				else
				{
					DetailRow("Snapshot parts", row.SnapshotPartsReceived > 0
						? $"{row.SnapshotPartsReceived} received, waiting for final part"
						: "-");
					DetailRow("Requested", FormatAge(row.RequestedAt));
					DetailRow("Settled", FormatAge(row.SettledAt));
					DetailRow("Last error", string.IsNullOrEmpty(row.LastError)
						? "-"
						: $"{row.LastError} ({FormatAge(row.LastErrorAt)} ago)");
					DetailRow("Records", row.ChunkLevel.LocalKnown
						? row.ChunkLevel.LocalRecords + " local"
						: "-");
				}
				ImGui.EndTable();
			}

			ImGui.Separator();
			ImGui.TextDisabled("Chunk events (latest first)");
			if (_cachedEvents.Count == 0)
			{
				ImGui.TextDisabled("No recorded events for this chunk yet.");
				return;
			}
			for (int i = 0; i < _cachedEvents.Count && i < 12; i++)
			{
				var evt = _cachedEvents[i];
				string detail = string.IsNullOrEmpty(evt.Detail) ? evt.Category : evt.Category + ": " + evt.Detail;
				if (evt.IsError)
					ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f), $"{FormatAge(evt.Time)} ago  {detail}");
				else
					ImGui.TextUnformatted($"{FormatAge(evt.Time)} ago  {detail}");
			}
		}

		private int FindRowIndex(string domain)
		{
			for (int i = 0; i < _cachedDomainNames.Count; i++)
			{
				if (_cachedDomainNames[i] == domain)
					return i;
			}
			return 0;
		}

		private static string ManifestSummary(ReconHashLevelInspection level, bool isHost, bool stale)
		{
			if (isHost)
				return level.HostKnown ? $"authoritative · {FormatHash(level.HostHash)}" : "-";
			if (!level.ExpectedKnown)
				return "No manifest received";
			string summary = $"rev {level.ExpectedRevision} · {FormatHash(level.ExpectedHash)} · {FormatAge(level.ExpectedAt)} ago";
			return stale ? summary + " · stale" : summary;
		}

		private static void DetailRow(string field, string value)
		{
			ImGui.TableNextRow();
			ImGui.TableSetColumnIndex(0);
			ImGui.TextUnformatted(field);
			ImGui.TableSetColumnIndex(1);
			ImGui.TextUnformatted(value);
		}

		private static string ClientActivity(ReconChunkInspection row)
		{
			switch (row.State)
			{
				case ReconInspectState.InSync:
					switch (row.EvidenceLevel)
					{
						case ReconInspectLevel.World:
							return "World manifest matches; chunk manifest not needed";
						case ReconInspectLevel.Region:
							return "Region manifest matches; chunk manifest not needed";
						case ReconInspectLevel.Chunk:
							return "Chunk manifest matches";
						default:
							return "Manifest matches";
					}
				case ReconInspectState.ManifestMismatch:
					if (row.EvidenceLevel == ReconInspectLevel.World)
						return "World manifest differs";
					if (row.EvidenceLevel == ReconInspectLevel.Region)
						return "Region manifest differs";
					return "World/region hash differs";
				case ReconInspectState.NeedsReconciliation:
					return "Chunk manifest differs";
				case ReconInspectState.SnapshotRequested:
					return "Waiting for host snapshot";
				case ReconInspectState.ReceivingSnapshot:
					return $"Snapshot parts received: {row.SnapshotPartsReceived}";
				case ReconInspectState.Applying:
					return "Applying snapshot";
				case ReconInspectState.Confirming:
					return "Applied; awaiting manifest confirmation";
				case ReconInspectState.FogSuppressed:
					return "Waiting for fog reveal";
				case ReconInspectState.Stalled:
					return "Snapshot request timed out";
				case ReconInspectState.Error:
					return row.LastError ?? "Error";
				default:
					return row.World.ExpectedKnown ? "Awaiting local presence" : "Awaiting world manifest";
			}
		}

		private static string HostActivity(ReconChunkInspection row)
		{
			if (!row.HostSnapshotKnown)
				return "No recent snapshot traffic";
			return $"Sent {row.HostSnapshotParts} parts to {RecipientName(row.HostSnapshotRecipient)} · {FormatAge(row.HostSnapshotAt)} ago";
		}

		private static string RecipientName(ulong playerId)
		{
			if (MultiplayerSession.ConnectedPlayers != null
				&& MultiplayerSession.ConnectedPlayers.TryGetValue(playerId, out var player)
				&& !string.IsNullOrEmpty(player.PlayerName))
				return player.PlayerName;
			return playerId.ToString();
		}

		private static float GetEvidenceTime(ReconChunkInspection row)
		{
			switch (row.State)
			{
				case ReconInspectState.SnapshotRequested:
				case ReconInspectState.Stalled:
					return row.RequestedAt;
				case ReconInspectState.ReceivingSnapshot:
					return row.SnapshotLastPartAt > 0f ? row.SnapshotLastPartAt : row.ChunkLevel.ExpectedAt;
				case ReconInspectState.Confirming:
					return row.SettledAt > 0f ? row.SettledAt : row.ChunkLevel.ExpectedAt;
				case ReconInspectState.Error:
					return row.LastErrorAt;
				default:
					if (row.EvidenceLevel != ReconInspectLevel.None)
					{
						var evidence = GetLevel(row, row.EvidenceLevel);
						if (evidence.ExpectedAt > 0f)
							return evidence.ExpectedAt;
					}
					if (row.ChunkLevel.ExpectedAt > 0f)
						return row.ChunkLevel.ExpectedAt;
					if (row.Region.ExpectedAt > 0f)
						return row.Region.ExpectedAt;
					return row.World.ExpectedAt;
			}
		}

		public static string StateLabel(ReconChunkInspection row)
		{
			if (row.State == ReconInspectState.InSync && row.EvidenceLevel != ReconInspectLevel.None)
				return "In sync · " + LevelShortName(row.EvidenceLevel);
			return StateLabel(row.State);
		}

		private static string LevelShortName(ReconInspectLevel level)
		{
			switch (level)
			{
				case ReconInspectLevel.World:
					return "world";
				case ReconInspectLevel.Region:
					return "region";
				case ReconInspectLevel.Chunk:
					return "chunk";
				default:
					return "manifest";
			}
		}

		private static string LevelName(ReconInspectLevel level)
		{
			switch (level)
			{
				case ReconInspectLevel.World:
					return "World";
				case ReconInspectLevel.Region:
					return "Region";
				case ReconInspectLevel.Chunk:
					return "Chunk";
				default:
					return "No";
			}
		}

		private static string LevelPrefix(ReconInspectLevel level)
		{
			switch (level)
			{
				case ReconInspectLevel.World:
					return "W";
				case ReconInspectLevel.Region:
					return "R";
				case ReconInspectLevel.Chunk:
					return "C";
				default:
					return "?";
			}
		}

		private static ReconHashLevelInspection GetLevel(ReconChunkInspection row, ReconInspectLevel level)
		{
			switch (level)
			{
				case ReconInspectLevel.World:
					return row.World;
				case ReconInspectLevel.Region:
					return row.Region;
				case ReconInspectLevel.Chunk:
					return row.ChunkLevel;
				default:
					return default;
			}
		}

		private static int GetNewestExpectedRevision(ReconChunkInspection row)
		{
			int newest = int.MinValue;
			if (row.World.ExpectedKnown && row.World.ExpectedRevision > newest)
				newest = row.World.ExpectedRevision;
			if (row.Region.ExpectedKnown && row.Region.ExpectedRevision > newest)
				newest = row.Region.ExpectedRevision;
			if (row.ChunkLevel.ExpectedKnown && row.ChunkLevel.ExpectedRevision > newest)
				newest = row.ChunkLevel.ExpectedRevision;
			return newest;
		}

		private static bool IsStale(ReconHashLevelInspection level, int newestRevision)
		{
			return level.ExpectedKnown
				&& newestRevision != int.MinValue
				&& newestRevision > level.ExpectedRevision;
		}

		private static string VerificationSummary(ReconChunkInspection row)
		{
			var level = GetLevel(row, row.EvidenceLevel);
			string name = LevelName(row.EvidenceLevel);
			if (row.State == ReconInspectState.InSync)
			{
				string text = $"{name} manifest rev {level.ExpectedRevision} matches local";
				if (row.EvidenceLevel != ReconInspectLevel.Chunk)
					text += "; no finer manifest needed";
				return text;
			}
			if (row.State == ReconInspectState.NeedsReconciliation
				|| row.State == ReconInspectState.ManifestMismatch)
				return $"Newest evidence: {name} manifest rev {level.ExpectedRevision} differs from local";
			return $"Newest evidence: {name} manifest rev {level.ExpectedRevision}";
		}

		private static bool IsActiveTransferState(ReconInspectState state)
		{
			return state == ReconInspectState.SnapshotRequested
				|| state == ReconInspectState.ReceivingSnapshot
				|| state == ReconInspectState.Applying
				|| state == ReconInspectState.Confirming
				|| state == ReconInspectState.Stalled
				|| state == ReconInspectState.Error;
		}

		private static void DrawExpectedEvidenceCell(ReconChunkInspection row, bool offline)
		{
			if (offline)
			{
				ImGui.TextDisabled("-");
				return;
			}

			ReconInspectLevel level = row.EvidenceLevel;
			if (IsActiveTransferState(row.State) && row.ChunkLevel.ExpectedKnown)
				level = ReconInspectLevel.Chunk;
			if (level == ReconInspectLevel.None)
			{
				if (row.ChunkLevel.ExpectedKnown)
					level = ReconInspectLevel.Chunk;
				else if (row.Region.ExpectedKnown)
					level = ReconInspectLevel.Region;
				else if (row.World.ExpectedKnown)
					level = ReconInspectLevel.World;
			}
			if (level == ReconInspectLevel.None)
			{
				ImGui.TextDisabled("-");
				return;
			}

			var info = GetLevel(row, level);
			if (!info.ExpectedKnown)
			{
				ImGui.TextDisabled("-");
				return;
			}
			string text = LevelPrefix(level) + ":" + FormatHash(info.ExpectedHash);
			ImGui.TextUnformatted(text);
			if (ImGui.IsItemHovered())
				ImGui.SetTooltip($"{LevelName(level)} manifest rev {info.ExpectedRevision}\n{info.ExpectedHash:x16}");
		}

		public static string StateLabel(ReconInspectState state)
		{
			switch (state)
			{
				case ReconInspectState.InSync:
					return "In sync";
				case ReconInspectState.ManifestMismatch:
					return "Manifest mismatch";
				case ReconInspectState.NeedsReconciliation:
					return "Needs reconcile";
				case ReconInspectState.SnapshotRequested:
					return "Snapshot requested";
				case ReconInspectState.ReceivingSnapshot:
					return "Receiving snapshot";
				case ReconInspectState.Applying:
					return "Applying";
				case ReconInspectState.Confirming:
					return "Confirming";
				case ReconInspectState.FogSuppressed:
					return "Fog suppressed";
				case ReconInspectState.Stalled:
					return "Stalled";
				case ReconInspectState.Error:
					return "Error";
				default:
					return "Unknown";
			}
		}

		public static Vector4 StateColor(ReconInspectState state)
		{
			switch (state)
			{
				case ReconInspectState.InSync:
					return new Vector4(0.4f, 0.95f, 0.5f, 1f);
				case ReconInspectState.SnapshotRequested:
				case ReconInspectState.ReceivingSnapshot:
				case ReconInspectState.Applying:
				case ReconInspectState.Confirming:
					return new Vector4(0.4f, 0.75f, 1f, 1f);
				case ReconInspectState.NeedsReconciliation:
				case ReconInspectState.ManifestMismatch:
					return new Vector4(1f, 0.75f, 0.3f, 1f);
				case ReconInspectState.Error:
				case ReconInspectState.Stalled:
					return new Vector4(1f, 0.4f, 0.4f, 1f);
				default:
					return new Vector4(0.65f, 0.65f, 0.65f, 1f);
			}
		}

		private static void DrawHashCell(ulong hash, bool known)
		{
			if (!known)
			{
				ImGui.TextDisabled("-");
				return;
			}
			ImGui.TextUnformatted(FormatHash(hash));
			if (ImGui.IsItemHovered())
				ImGui.SetTooltip(hash.ToString("x16"));
		}

		private static string FormatHash(ulong hash)
		{
			return hash.ToString("x16").Substring(0, 6) + "…";
		}

		private static string FormatAge(float time)
		{
			if (time <= 0f)
				return "-";
			float delta = Mathf.Max(0f, Time.unscaledTime - time);
			if (delta < 10f)
				return $"{delta:0.0}s";
			if (delta < 60f)
				return $"{delta:0}s";
			return $"{delta / 60f:0}m";
		}

		private static void TextColored(Vector4 color, string text)
		{
			ImGui.TextColored(color, text);
		}
	}
}

#endif
