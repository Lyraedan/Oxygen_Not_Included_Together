using System;
using System.Collections.Generic;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking.OxySync.Codecs.Diagnostics;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class ColonyDiagnosticSyncer : NetworkBehaviour
	{
		private const float CaptureInterval = 2f;
		private const float HeartbeatInterval = 5f;
		private const float ClientRequestRetryInterval = 2f;
		private const float ChartWindowSeconds = 3000f;
		private const int MaxChartPoints = 32;
		private const string LogPrefix = "[ColonyDiagnosticSyncer] ";

		private static readonly int SnapshotBlobHash = nameof(_snapshotBlob).GetHashCode();

		private sealed class ClientDiagnosticEntry
		{
			public DiagnosticSyncRecord Record;
			public int ClickIndex = -1;
		}

		public static ColonyDiagnosticSyncer Instance { get; private set; }

		[SyncVar(Hook = nameof(OnSnapshotChanged), SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
		private byte[] _snapshotBlob = Array.Empty<byte>();

		private bool _dirty = true;
		private float _captureTimer;
		private float _heartbeatTimer;
		private PlayerJoinReconciler _joinReconciler;

		private byte[] _lastPublishedBlob = Array.Empty<byte>();

		private readonly Dictionary<(int WorldId, string DiagnosticId), ClientDiagnosticEntry> _clientRecords =
			new Dictionary<(int, string), ClientDiagnosticEntry>();
		private readonly Dictionary<(int WorldId, string TrackerType), DiagnosticTrackerSeries> _clientTrackers =
			new Dictionary<(int, string), DiagnosticTrackerSeries>();

		private bool _applying;
		private bool _hasReceivedSnapshot;
		private bool _wasClientInSession;
		private float _requestRetryTimer;
		private byte[] _pendingClientBlob;

		public override void OnSpawn()
		{
			using var _ = Profiler.Scope();

			NetId = nameof(ColonyDiagnosticUtility).GetHashCode();
			InterestGroup = -1;
			base.OnSpawn();

			Instance = this;
			SyncInterval = 0.1f;
			_dirty = true;
			_captureTimer = 0f;
			_heartbeatTimer = 0f;
		}

		public override void OnCleanUp()
		{
			using var _ = Profiler.Scope();

			if (Instance == this)
				Instance = null;

			_lastPublishedBlob = Array.Empty<byte>();
			_clientRecords.Clear();
			_clientTrackers.Clear();
			_pendingClientBlob = null;
			_hasReceivedSnapshot = false;
			_wasClientInSession = false;
			_joinReconciler.Reset();

			base.OnCleanUp();
		}

		private void Update()
		{
			using var _ = Profiler.Scope();

			if (isServer)
			{
				UpdateHost();
				return;
			}

			if (isClient)
			{
				UpdateClient();
				return;
			}

			if (_wasClientInSession)
				ExitClientSession();
		}

		private void UpdateHost()
		{
			float dt = Time.unscaledDeltaTime;
			_captureTimer += dt;
			_heartbeatTimer += dt;

			if (_captureTimer >= CaptureInterval)
			{
				_captureTimer = 0f;
				_dirty = true;
			}

			if (_dirty && ColonyDiagnosticUtility.Instance != null)
			{
				_dirty = false;
				CaptureAndPublish();
			}

			if (_heartbeatTimer < HeartbeatInterval)
				return;

			_heartbeatTimer = 0f;
			if (!inSession)
				return;

			bool joined = _joinReconciler.Poll();
			if (joined && ColonyDiagnosticUtility.Instance != null)
				CaptureAndPublish();

			MarkSyncVarAsDirty(SnapshotBlobHash);
		}

		private void UpdateClient()
		{
			if (!_wasClientInSession)
				EnsureClientSessionStarted();

			if (!_hasReceivedSnapshot)
			{
				_requestRetryTimer += Time.unscaledDeltaTime;
				if (_requestRetryTimer >= ClientRequestRetryInterval)
				{
					_requestRetryTimer = 0f;
					if (inSession && Instance != null)
						CallCommand(nameof(CmdRequestSnapshot));
				}
			}

			if (_pendingClientBlob != null && IsClientReady())
			{
				byte[] blob = _pendingClientBlob;
				_pendingClientBlob = null;
				ApplyClientSnapshot(blob);
			}
		}

		private void EnsureClientSessionStarted()
		{
			if (_wasClientInSession)
				return;

			_wasClientInSession = true;
			_hasReceivedSnapshot = false;
			_requestRetryTimer = ClientRequestRetryInterval;
			_clientRecords.Clear();
			_clientTrackers.Clear();
		}

		private void ExitClientSession()
		{
			_clientRecords.Clear();
			_clientTrackers.Clear();
			_pendingClientBlob = null;
			_hasReceivedSnapshot = false;
			_wasClientInSession = false;
			_requestRetryTimer = 0f;
		}

		private bool IsClientReady()
		{
			return MultiplayerSession.IsClient
				&& inSession
				&& ColonyDiagnosticUtility.Instance != null;
		}

		private void OnSnapshotChanged(byte[] oldValue, byte[] newValue)
		{
			using var _ = Profiler.Scope();

			if (isServer)
				return;
			if (newValue == null || newValue.Length == 0)
				return;
			if (!MultiplayerSession.IsClient)
				return;

			EnsureClientSessionStarted();
			if (IsClientReady())
				ApplyClientSnapshot(newValue);
			else
				_pendingClientBlob = newValue;
		}

		internal bool TryGetRecord(int worldId, string diagnosticId, out DiagnosticSyncRecord record)
		{
			record = null;
			if (string.IsNullOrEmpty(diagnosticId))
				return false;
			if (!_clientRecords.TryGetValue((worldId, diagnosticId), out var entry) || entry == null)
				return false;
			record = entry.Record;
			return record != null;
		}

		public bool TryGetResult(ColonyDiagnostic diagnostic, out ColonyDiagnostic.DiagnosticResult result)
		{
			result = default;
			if (diagnostic == null)
				return false;
			if (!_clientRecords.TryGetValue((diagnostic.worldID, diagnostic.id), out var entry) || entry?.Record == null)
				return false;

			var record = entry.Record;
			result = BuildClientResult(record);
			return true;
		}

		private static ColonyDiagnostic.DiagnosticResult BuildClientResult(DiagnosticSyncRecord record)
		{
			var result = new ColonyDiagnostic.DiagnosticResult(
				(ColonyDiagnostic.DiagnosticResult.Opinion)record.Opinion,
				record.Message ?? string.Empty)
			{
				clickThroughTarget = ResolveClickTarget(record.ClickThroughNetId),
			};
			return result;
		}

		public bool TryGetNextClickThroughObject(ColonyDiagnostic diagnostic, out GameObject result)
		{
			result = null;
			if (diagnostic == null)
				return false;
			if (!_clientRecords.TryGetValue((diagnostic.worldID, diagnostic.id), out var entry) || entry?.Record == null)
				return false;

			var targets = entry.Record.ClickThroughNetIds;
			if (targets == null || targets.Count == 0)
				return true;

			for (int i = 0; i < targets.Count; i++)
			{
				entry.ClickIndex = (entry.ClickIndex + 1) % targets.Count;
				if (TryResolveGameObject(targets[entry.ClickIndex], out var gameObject))
				{
					result = gameObject;
					return true;
				}
			}

			return true;
		}

		public bool TryGetChartPoints(Tracker tracker, float periodLength, out List<ChartPoint> points)
		{
			points = null;
			if (!(tracker is WorldTracker worldTracker))
				return false;
			if (!_clientTrackers.TryGetValue((worldTracker.WorldID, tracker.GetType().Name), out var series) || series == null)
				return false;

			points = BuildChartPoints(series.Points, periodLength);
			return true;
		}

		private static List<ChartPoint> BuildChartPoints(List<DiagnosticChartPoint> source, float periodLength)
		{
			var result = new List<ChartPoint>(source?.Count ?? 0);
			if (source == null || source.Count == 0)
			{
				result.Add(new ChartPoint(0f, 0f));
				return result;
			}

			float now = GameClock.Instance != null ? GameClock.Instance.GetTime() : 0f;
			float cutoff = now - periodLength;
			for (int i = 0; i < source.Count; i++)
			{
				if (source[i].Time >= cutoff)
					result.Add(new ChartPoint(source[i].Time, source[i].Value));
			}

			if (result.Count == 0)
			{
				var last = source[source.Count - 1];
				result.Add(new ChartPoint(last.Time, last.Value));
			}

			return result;
		}

		private void ApplyClientSnapshot(byte[] blob)
		{
			if (!DiagnosticSyncCodec.Instance.TryDecode(blob, out var snapshot) || snapshot == null)
			{
				DebugConsole.LogWarning(LogPrefix + "Ignoring malformed diagnostic snapshot.");
				return;
			}

			var utility = ColonyDiagnosticUtility.Instance;
			if (utility == null)
			{
				_pendingClientBlob = blob;
				return;
			}

			bool previous = _applying;
			_applying = true;
			try
			{
				_clientRecords.Clear();
				_clientTrackers.Clear();

				if (snapshot.Trackers != null)
				{
					for (int i = 0; i < snapshot.Trackers.Count; i++)
					{
						var series = snapshot.Trackers[i];
						if (series == null || string.IsNullOrEmpty(series.TrackerType))
							continue;
						_clientTrackers[(series.WorldId, series.TrackerType)] = series;
					}
				}

				if (snapshot.Records != null)
				{
					for (int i = 0; i < snapshot.Records.Count; i++)
					{
						var record = snapshot.Records[i];
						if (record == null || string.IsNullOrEmpty(record.DiagnosticId))
							continue;

						var entry = new ClientDiagnosticEntry { Record = record };
						_clientRecords[(record.WorldId, record.DiagnosticId)] = entry;
						ApplyDiagnosticResult(utility, record);
					}
				}

				_hasReceivedSnapshot = true;
			}
			finally
			{
				_applying = previous;
			}

			RefreshClientScreens();
		}

		private void ApplyDiagnosticResult(ColonyDiagnosticUtility utility, DiagnosticSyncRecord record)
		{
			if (record == null)
				return;

			var diagnostic = FindDiagnostic(utility, record.WorldId, record.DiagnosticId);
			if (diagnostic == null)
				return;

			diagnostic.SetResult(BuildClientResult(record));
		}

		private static void RefreshClientScreens()
		{
			if (ColonyDiagnosticScreen.Instance != null && AllDiagnosticsScreen.Instance != null)
				ColonyDiagnosticScreen.Instance.RefreshAll();

			if (AllDiagnosticsScreen.Instance != null && AllDiagnosticsScreen.Instance.IsScreenActive())
				AllDiagnosticsScreen.Instance.RefreshRows();
		}

		private static Tuple<Vector3, GameObject> ResolveClickTarget(int netId)
		{
			if (netId == 0 || !NetworkIdentityRegistry.Exists(netId))
				return null;
			if (!NetworkIdentityRegistry.TryGet(netId, out var identity) || identity == null || identity.gameObject == null)
				return null;
			return new Tuple<Vector3, GameObject>(identity.transform.position, identity.gameObject);
		}

		private static bool TryResolveGameObject(int netId, out GameObject gameObject)
		{
			gameObject = null;
			if (netId == 0 || !NetworkIdentityRegistry.Exists(netId))
				return false;
			if (!NetworkIdentityRegistry.TryGet(netId, out var identity) || identity == null || identity.gameObject == null)
				return false;
			gameObject = identity.gameObject;
			return true;
		}

		private bool CaptureAndPublish()
		{
			var utility = ColonyDiagnosticUtility.Instance;
			if (utility == null)
				return false;

			var snapshot = new DiagnosticSyncSnapshot();
			var seenTrackers = new HashSet<(int WorldId, string TrackerType)>();

			var worlds = utility.worldDiagnostics;
			if (worlds != null)
			{
				foreach (var worldPair in worlds)
				{
					int worldId = worldPair.Key;
					var diagnostics = worldPair.Value;
					if (diagnostics == null)
						continue;

					for (int i = 0; i < diagnostics.Count; i++)
					{
						var diagnostic = diagnostics[i];
						if (diagnostic == null)
							continue;
						if (diagnostic is WorkTimeDiagnostic || diagnostic is ChoreGroupDiagnostic)
							continue;

						var record = CaptureRecord(diagnostic, worldId);
						snapshot.Records.Add(record);
						CaptureTracker(diagnostic.tracker, worldId, seenTrackers, snapshot.Trackers);
					}
				}
			}

			snapshot.Records.Sort((a, b) =>
			{
				int result = a.WorldId.CompareTo(b.WorldId);
				return result != 0 ? result : string.CompareOrdinal(a.DiagnosticId, b.DiagnosticId);
			});
			snapshot.Trackers.Sort((a, b) =>
			{
				int result = a.WorldId.CompareTo(b.WorldId);
				return result != 0 ? result : string.CompareOrdinal(a.TrackerType, b.TrackerType);
			});

			byte[] next = DiagnosticSyncCodec.Instance.Encode(snapshot);
			if (!Utils.ByteArraysEqual(_lastPublishedBlob, next))
			{
				_lastPublishedBlob = next;
				_snapshotBlob = next;
			}
			return true;
		}

		private static ColonyDiagnostic FindDiagnostic(ColonyDiagnosticUtility utility, int worldId, string diagnosticId)
		{
			if (utility == null || string.IsNullOrEmpty(diagnosticId))
				return null;
			if (utility.worldDiagnostics == null
				|| !utility.worldDiagnostics.TryGetValue(worldId, out var diagnostics)
				|| diagnostics == null)
				return null;

			for (int i = 0; i < diagnostics.Count; i++)
			{
				var diagnostic = diagnostics[i];
				if (diagnostic != null && diagnostic.id == diagnosticId)
					return diagnostic;
			}
			return null;
		}

		private static DiagnosticSyncRecord CaptureRecord(ColonyDiagnostic diagnostic, int worldId)
		{
			var latest = diagnostic.LatestResult;
			var record = new DiagnosticSyncRecord
			{
				WorldId = worldId,
				DiagnosticId = diagnostic.id ?? string.Empty,
				Opinion = (byte)latest.opinion,
				Message = latest.Message ?? string.Empty,
				CurrentValueText = FormatValue(diagnostic, current: true),
				AverageValueText = FormatValue(diagnostic, current: false),
				ClickThroughNetId = ResolveNetId(latest.clickThroughTarget?.second),
			};

			var targets = diagnostic.aggregatedUniqueClickThroughObjects;
			if (targets != null)
			{
				for (int i = 0; i < targets.Count && record.ClickThroughNetIds.Count < 64; i++)
				{
					int netId = ResolveNetId(targets[i]);
					if (netId != 0)
						record.ClickThroughNetIds.Add(netId);
				}
			}

			return record;
		}

		private static string FormatValue(ColonyDiagnostic diagnostic, bool current)
		{
			if (diagnostic == null)
				return string.Empty;

			Span<char> buffer = stackalloc char[512];
			var builder = new KleiStringBuilder(buffer);
			try
			{
				if (current)
					diagnostic.AppendCurrentValueString(ref builder);
				else
					diagnostic.AppendAverageValueString(ref builder);
				return builder.TakeContent();
			}
			catch (Exception)
			{
				builder.Dispose();
				return string.Empty;
			}
		}

		private static void CaptureTracker(
			Tracker tracker,
			int worldId,
			HashSet<(int WorldId, string TrackerType)> seenTrackers,
			List<DiagnosticTrackerSeries> trackerList)
		{
			if (tracker == null)
				return;

			string trackerType = tracker.GetType().Name;
			if (!seenTrackers.Add((worldId, trackerType)))
				return;

			var source = tracker.ChartableData(ChartWindowSeconds);
			var points = Downsample(source, MaxChartPoints);
			trackerList.Add(new DiagnosticTrackerSeries
			{
				WorldId = worldId,
				TrackerType = trackerType,
				Points = points,
			});
		}

		private static List<DiagnosticChartPoint> Downsample(List<ChartPoint> source, int maxPoints)
		{
			var result = new List<DiagnosticChartPoint>();
			if (source == null || source.Count == 0 || maxPoints <= 0)
				return result;

			if (source.Count <= maxPoints)
			{
				for (int i = 0; i < source.Count; i++)
					result.Add(new DiagnosticChartPoint { Time = source[i].time, Value = source[i].value });
				return result;
			}

			int last = source.Count - 1;
			for (int i = 0; i < maxPoints; i++)
			{
				int index = i == maxPoints - 1 ? last : i * last / (maxPoints - 1);
				result.Add(new DiagnosticChartPoint { Time = source[index].time, Value = source[index].value });
			}
			return result;
		}

		private static int ResolveNetId(GameObject gameObject)
		{
			if (gameObject == null)
				return 0;
			var identity = gameObject.GetExistingNetIdentity();
			return identity != null ? identity.NetId : 0;
		}

		[Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
		private void CmdRequestSnapshot()
		{
			using var _ = Profiler.Scope();

			if (!isServer || ColonyDiagnosticUtility.Instance == null)
				return;

			CaptureAndPublish();
			MarkSyncVarAsDirty(SnapshotBlobHash);
		}
	}
}
