using System;
using System.Collections.Generic;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Networking.OxySync;
using ONI_Together.Networking.OxySync.Codecs.Animation;
using ONI_Together.Networking.OxySync.Components;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.Components
{
	/// <summary>
	/// Host-authoritative animation timeline synchronised through OxySync.
	/// Snapshots are self-contained and revisioned; clients project the host timeline
	/// onto their local animation clock and pull a fresh snapshot when reconciliation is needed.
	/// </summary>
	[SkipSaveFileSerialization]
	public class AnimStateSyncer : NetworkBehaviour
	{
		private const float PollInterval = 0.5f;
		private const float SubscriberCheckInterval = 0.5f;
		private const float HostRefreshInterval = 2f;
		private const float InitialRetryDelay = 0.75f;
		private const float RequestRetryBase = 0.5f;
		private const float RequestRetryMax = 5f;
		private const float BoundaryGrace = 0.15f;
		private const float DriftThreshold = 0.15f;

		private static readonly int SnapshotHash = nameof(_snapshotBlob).GetHashCode();

		internal static bool IsApplyingSnapshot { get; private set; }

		[SyncVar(Hook = nameof(OnSnapshotChanged))]
		private byte[] _snapshotBlob = Array.Empty<byte>();

		[MyCmpGet]
		private NetworkIdentity _identity;
		[MyCmpGet]
		private KBatchedAnimController _animController;
		[MyCmpGet]
		private KPrefabID _prefabId;
		[MyCmpGet]
		private SymbolOverrideController _symbolOverrideController;

		private bool _ready;
		private bool _publishedInitial;
		private int _revision;
		private int _lastStructuralHash;
		private bool _hasStructuralHash;
		private byte[] _publishedBlob = Array.Empty<byte>();
		private bool _pendingForcePublish;
		private float _pollTimer;
		private float _refreshTimer;
		private float _subscriberCheckTimer;
		private bool _hasSubscribers;
		private bool _subscribedToInterestGroup;
		private readonly Dictionary<string, AnimationEffectState> _hostEffects = new Dictionary<string, AnimationEffectState>();

		private int _appliedRevision = -1;
		private bool _hasAppliedSnapshot;
		private int _appliedVisualHash;
		private bool _hasAppliedVisual;
		private bool _hasClockOffset;
		private double _clockOffset;
		private double _lastClockHostTime = double.NaN;
		private float _nextRequestTime = float.MaxValue;
		private float _requestBackoff = RequestRetryBase;
		private double _nextBoundaryPullTime = double.MaxValue;
		private bool _wasSubscribed;

		public bool HasReceivedSnapshot => _hasAppliedSnapshot || isServer;

		internal bool IsReady => _ready;

		public override void OnSpawn()
		{
			using var _ = Profiler.Scope();

			if (!EnsureComponents())
			{
				enabled = false;
				return;
			}

			base.OnSpawn();
			SyncInterval = 0.05f;
			_ready = true;

			if (isServer)
			{
				InterestGroupManager.OnPlayerSubscribed += OnHostPlayerSubscribed;
				_subscribedToInterestGroup = true;
				if (inSession)
					PublishHostSnapshot(newRevision: true, Time.time);
			}
			else if (isClient)
			{
				_nextRequestTime = Time.unscaledTime + InitialRetryDelay;
			}
		}

		private void OnHostPlayerSubscribed(ulong playerId, int groupId)
		{
			if (!isServer || !_ready || playerId == MultiplayerSession.HostUserID)
				return;
			if (InterestGroup != -1 && groupId != InterestGroup)
				return;
			_hasSubscribers = true;
			_pendingForcePublish = true;
		}

		internal bool EnsureRegistered()
		{
			return EnsureComponents();
		}

		private bool EnsureComponents()
		{
			if (_identity == null)
				TryGetComponent(out _identity);
			if (_animController == null)
				TryGetComponent(out _animController);
			if (_prefabId == null)
				TryGetComponent(out _prefabId);
			if (_symbolOverrideController == null)
				TryGetComponent(out _symbolOverrideController);

			return _animController != null && AnimSyncEligibility.IsAnimatedEntity(gameObject);
		}

		public override void OnCleanUp()
		{
			using var _ = Profiler.Scope();

			UnsubscribeHost();
			base.OnCleanUp();
		}

		public override void OnForcedCleanUp()
		{
			using var _ = Profiler.Scope();

			UnsubscribeHost();
			base.OnForcedCleanUp();
		}

		private void UnsubscribeHost()
		{
			_ready = false;
			if (_subscribedToInterestGroup)
			{
				InterestGroupManager.OnPlayerSubscribed -= OnHostPlayerSubscribed;
				_subscribedToInterestGroup = false;
			}
		}

		public int GetGridCell()
		{
			return Grid.PosToCell(gameObject);
		}

		internal static void NotifyHostChanged(KAnimControllerBase controller)
		{
			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsHost || controller == null)
				return;
			if (IsApplyingSnapshot)
				return;
			if (controller.TryGetComponent<AnimStateSyncer>(out var syncer) && syncer != null)
				syncer.QueueHostPublish();
		}

		internal static void NotifyHostChanged(Component component)
		{
			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsHost || component == null)
				return;
			if (IsApplyingSnapshot)
				return;
			if (component.TryGetComponent<AnimStateSyncer>(out var syncer) && syncer != null)
				syncer.QueueHostPublish();
		}

		internal void NotifyHostEffectToggle(string enableEvent, string disableEvent, int contextHash, bool enabled)
		{
			if (!isServer)
				return;
			if (string.IsNullOrEmpty(enableEvent) || string.IsNullOrEmpty(disableEvent))
				return;
			string key = enableEvent + "\u001F" + disableEvent;
			_hostEffects[key] = new AnimationEffectState
			{
				EnableEvent = enableEvent,
				DisableEvent = disableEvent,
				ContextHash = contextHash,
				Enabled = enabled,
			};
			QueueHostPublish();
		}

		private void QueueHostPublish()
		{
			if (!_ready || !isServer || !inSession)
				return;
			if (!_hasSubscribers)
				return;
			_pendingForcePublish = true;
		}

		private void Update()
		{
			using var _ = Profiler.Scope();

			if (!_ready)
				return;
			if (!inSession)
			{
				ResetClientSessionState();
				return;
			}

			if (isServer)
				UpdateHost();
			else if (isClient)
				UpdateClient();
		}

		private void UpdateHost()
		{
			if (!MultiplayerSession.SessionHasPlayers)
			{
				_hasSubscribers = false;
				_subscriberCheckTimer = 0f;
				_pendingForcePublish = false;
				return;
			}

			float unscaledDt = Time.unscaledDeltaTime;
			_subscriberCheckTimer += unscaledDt;
			if (_subscriberCheckTimer >= SubscriberCheckInterval)
			{
				_subscriberCheckTimer = 0f;
				bool hadSubscribers = _hasSubscribers;
				_hasSubscribers = HasSubscribers();
				if (_hasSubscribers && !hadSubscribers)
					_pendingForcePublish = true;
			}

			if (!_hasSubscribers)
				return;

			if (!_publishedInitial || _pendingForcePublish)
			{
				bool newRevision = !_publishedInitial || _pendingForcePublish;
				_pendingForcePublish = false;
				PublishHostSnapshot(newRevision, Time.time);
			}
			else
			{
				_pollTimer += unscaledDt;
				if (_pollTimer >= PollInterval)
				{
					_pollTimer = 0f;
					PollHostState();
				}
			}

			_refreshTimer += unscaledDt;
			if (_refreshTimer >= HostRefreshInterval)
			{
				_refreshTimer = 0f;
				if (_publishedInitial)
					MarkSyncVarAsDirty(SnapshotHash);
			}
		}

		private bool HasSubscribers()
		{
			if (InterestGroup == -1)
				return MultiplayerSession.ConnectedPlayers.Count > 0;
			foreach (var playerId in InterestGroupManager.GetGroupMemberIds(InterestGroup))
			{
				if (playerId != MultiplayerSession.HostUserID)
					return true;
			}
			return false;
		}

		private void PollHostState()
		{
			try
			{
				var snapshot = CaptureSnapshot(Time.time);
				int hash = ComputeStructuralHash(snapshot);
				if (_hasStructuralHash && hash == _lastStructuralHash)
					return;
				PublishHostSnapshot(newRevision: true, Time.time);
			}
			catch (Exception ex)
			{
				DebugConsole.LogWarning($"[AnimStateSyncer] Host poll failed on {gameObject.name}: {ex.Message}");
			}
		}

		private void PublishHostSnapshot(bool newRevision, double hostTime)
		{
			if (!isServer || !inSession || _animController == null)
				return;

			var snapshot = CaptureSnapshot(hostTime);
			if (newRevision || _revision == 0)
				_revision++;
			snapshot.Revision = _revision;

			byte[] blob = AnimationSnapshotCodec.Instance.Encode(snapshot);
			if (blob.Length == 0)
				return;

			_publishedBlob = blob;
			_snapshotBlob = blob;
			_lastStructuralHash = ComputeStructuralHash(snapshot);
			_hasStructuralHash = true;
			_publishedInitial = true;
		}

		// Mirrors the fields written by KAnimControllerBase.StartQueuedAnim/Play/Queue
		// (KAnimControllerBase.cs) so the client can rebuild the same playback timeline.
		private AnimationSnapshotData CaptureSnapshot(double hostTime)
		{
			var snapshot = new AnimationSnapshotData
			{
				Revision = _revision,
				HostTime = hostTime,
			};

			if (_animController.CurrentAnim != null)
			{
				float multiplier = _animController.PlaySpeedMultiplier;
				if (float.IsNaN(multiplier) || float.IsInfinity(multiplier))
					multiplier = 1f;
				float playSpeed = _animController.GetPlaySpeed();
				if (float.IsNaN(playSpeed) || float.IsInfinity(playSpeed))
					playSpeed = 1f;

				snapshot.HasAnim = true;
				snapshot.AnimHash = _animController.currentAnim.HashValue;
				snapshot.Mode = (byte)_animController.GetMode();
				snapshot.PlaySpeedMultiplier = multiplier;
				snapshot.BaseSpeed = multiplier > 0f ? playSpeed / multiplier : playSpeed;
				snapshot.Elapsed = _animController.GetElapsedTime();
				snapshot.Stopped = _animController.IsStopped();
			}

			var queue = _animController.animQueue;
			if (queue != null)
			{
				foreach (var entry in queue)
				{
					if (snapshot.Queue.Count >= 128)
						break;
					snapshot.Queue.Add(new AnimationQueueEntry
					{
						AnimHash = entry.anim.HashValue,
						Mode = (byte)entry.mode,
						Speed = entry.speed,
						TimeOffset = entry.timeOffset,
					});
				}
			}

			var hidden = _animController.hiddenSymbolsSet;
			if (hidden != null)
			{
				foreach (var symbol in hidden)
					snapshot.HiddenSymbols.Add(symbol.HashValue);
				snapshot.HiddenSymbols.Sort();
			}

			var overrides = _animController.OverrideAnimFiles;
			for (int i = 0; i < overrides.Count && snapshot.OverrideFiles.Count < 64; i++)
			{
				var entry = overrides[i];
				if (entry.file == null)
					continue;
				snapshot.OverrideFiles.Add(new AnimationFileOverride
				{
					Name = entry.file.name,
					Priority = entry.priority,
				});
			}

			if (_symbolOverrideController != null)
			{
				var symbolOverrides = _symbolOverrideController.GetSymbolOverrides;
				for (int i = 0; i < symbolOverrides.Length && snapshot.SymbolOverrides.Count < 128; i++)
				{
					var entry = symbolOverrides[i];
					string sourceKanim = entry.sourceSymbol != null && entry.sourceSymbol.build != null
						? entry.sourceSymbol.build.name
						: string.Empty;
					snapshot.SymbolOverrides.Add(new AnimationSymbolOverride
					{
						TargetSymbolHash = entry.targetSymbol.HashValue,
						SourceKanim = sourceKanim,
						SourceSymbolHash = entry.sourceSymbolId.HashValue,
						Priority = entry.priority,
					});
				}
			}

			if (_hostEffects.Count > 0)
			{
				var effects = new List<AnimationEffectState>(_hostEffects.Values);
				effects.Sort((a, b) =>
				{
					int byEnable = string.CompareOrdinal(a.EnableEvent, b.EnableEvent);
					return byEnable != 0 ? byEnable : string.CompareOrdinal(a.DisableEvent, b.DisableEvent);
				});
				for (int i = 0; i < effects.Count && snapshot.Effects.Count < 32; i++)
					snapshot.Effects.Add(effects[i].Clone());
			}

			return snapshot;
		}

		private static int ComputeStructuralHash(AnimationSnapshotData snapshot)
		{
			unchecked
			{
				int hash = 17;
				hash = hash * 31 + (snapshot.HasAnim ? 1 : 0);
				hash = hash * 31 + snapshot.AnimHash;
				hash = hash * 31 + snapshot.Mode;
				hash = hash * 31 + snapshot.BaseSpeed.GetHashCode();
				hash = hash * 31 + snapshot.PlaySpeedMultiplier.GetHashCode();
				hash = hash * 31 + (snapshot.Stopped ? 1 : 0);
				hash = hash * 31 + snapshot.Queue.Count;
				for (int i = 0; i < snapshot.Queue.Count; i++)
				{
					var entry = snapshot.Queue[i];
					hash = hash * 31 + entry.AnimHash;
					hash = hash * 31 + entry.Mode;
					hash = hash * 31 + entry.Speed.GetHashCode();
					hash = hash * 31 + entry.TimeOffset.GetHashCode();
				}
				hash = hash * 31 + snapshot.HiddenSymbols.Count;
				for (int i = 0; i < snapshot.HiddenSymbols.Count; i++)
					hash = hash * 31 + snapshot.HiddenSymbols[i];
				hash = hash * 31 + snapshot.OverrideFiles.Count;
				for (int i = 0; i < snapshot.OverrideFiles.Count; i++)
				{
					hash = hash * 31 + (snapshot.OverrideFiles[i].Name?.GetHashCode() ?? 0);
					hash = hash * 31 + snapshot.OverrideFiles[i].Priority.GetHashCode();
				}
				hash = hash * 31 + snapshot.SymbolOverrides.Count;
				for (int i = 0; i < snapshot.SymbolOverrides.Count; i++)
				{
					var entry = snapshot.SymbolOverrides[i];
					hash = hash * 31 + entry.TargetSymbolHash;
					hash = hash * 31 + (entry.SourceKanim?.GetHashCode() ?? 0);
					hash = hash * 31 + entry.SourceSymbolHash;
					hash = hash * 31 + entry.Priority;
				}
				hash = hash * 31 + snapshot.Effects.Count;
				for (int i = 0; i < snapshot.Effects.Count; i++)
				{
					var entry = snapshot.Effects[i];
					hash = hash * 31 + (entry.EnableEvent?.GetHashCode() ?? 0);
					hash = hash * 31 + (entry.DisableEvent?.GetHashCode() ?? 0);
					hash = hash * 31 + entry.ContextHash;
					hash = hash * 31 + (entry.Enabled ? 1 : 0);
				}
				return hash;
			}
		}

		private static int ComputeVisualHash(AnimationSnapshotData snapshot)
		{
			unchecked
			{
				int hash = 23;
				hash = hash * 31 + snapshot.HiddenSymbols.Count;
				for (int i = 0; i < snapshot.HiddenSymbols.Count; i++)
					hash = hash * 31 + snapshot.HiddenSymbols[i];
				hash = hash * 31 + snapshot.OverrideFiles.Count;
				for (int i = 0; i < snapshot.OverrideFiles.Count; i++)
				{
					hash = hash * 31 + (snapshot.OverrideFiles[i].Name?.GetHashCode() ?? 0);
					hash = hash * 31 + snapshot.OverrideFiles[i].Priority.GetHashCode();
				}
				hash = hash * 31 + snapshot.SymbolOverrides.Count;
				for (int i = 0; i < snapshot.SymbolOverrides.Count; i++)
				{
					var entry = snapshot.SymbolOverrides[i];
					hash = hash * 31 + entry.TargetSymbolHash;
					hash = hash * 31 + (entry.SourceKanim?.GetHashCode() ?? 0);
					hash = hash * 31 + entry.SourceSymbolHash;
					hash = hash * 31 + entry.Priority;
				}
				hash = hash * 31 + snapshot.Effects.Count;
				for (int i = 0; i < snapshot.Effects.Count; i++)
				{
					var entry = snapshot.Effects[i];
					hash = hash * 31 + (entry.EnableEvent?.GetHashCode() ?? 0);
					hash = hash * 31 + (entry.DisableEvent?.GetHashCode() ?? 0);
					hash = hash * 31 + entry.ContextHash;
					hash = hash * 31 + (entry.Enabled ? 1 : 0);
				}
				return hash;
			}
		}

		private void OnSnapshotChanged(byte[] oldValue, byte[] newValue)
		{
			if (!isClient || !inSession || newValue == null || newValue.Length == 0)
				return;
			ApplySnapshot(newValue);
		}

		[Command(SendMode = (int)PacketSendMode.Unreliable)]
		private void CmdRequestSnapshot(ulong requesterId, int knownRevision)
		{
			using var _ = Profiler.Scope();

			if (!isServer || !inSession || requesterId == 0)
				return;
			if (!_publishedInitial || _pendingForcePublish || _publishedBlob.Length == 0)
			{
				_pendingForcePublish = false;
				PublishHostSnapshot(newRevision: true, Time.time);
			}
			if (_publishedBlob.Length == 0)
				return;
			CallTargetRpc(requesterId, nameof(TargetRpcSnapshot), _publishedBlob);
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Unreliable)]
		private void TargetRpcSnapshot(byte[] blob)
		{
			using var _ = Profiler.Scope();

			if (!isClient || !inSession || blob == null || blob.Length == 0)
				return;
			ApplySnapshot(blob);
		}

		private void UpdateClient()
		{
			bool subscribed = IsSubscribedLocally();
			if (subscribed && !_wasSubscribed)
			{
				_wasSubscribed = true;
				_nextRequestTime = Mathf.Min(_nextRequestTime, Time.unscaledTime + 0.1f);
			}
			else if (!subscribed)
			{
				_wasSubscribed = false;
			}

			if (!subscribed)
				return;

			float now = Time.unscaledTime;
			if (Time.time >= _nextBoundaryPullTime)
			{
				_nextBoundaryPullTime = double.MaxValue;
				RequestSnapshot(now);
				return;
			}

			if (now >= _nextRequestTime)
				RequestSnapshot(now);
		}

		private bool IsSubscribedLocally()
		{
			if (InterestGroup == -1)
				return true;
			return InterestGroupManager.IsPlayerInGroup(MultiplayerSession.LocalUserID, InterestGroup);
		}

		private void RequestSnapshot(float now)
		{
			CallCommand(nameof(CmdRequestSnapshot), MultiplayerSession.LocalUserID, _appliedRevision);
			_nextRequestTime = now + _requestBackoff;
			_requestBackoff = Mathf.Min(_requestBackoff * 1.5f, RequestRetryMax);
		}

		private void ApplySnapshot(byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (!isClient || !inSession || _animController == null || gameObject == null)
				return;
			if (!AnimationSnapshotCodec.Instance.TryDecode(blob, out var snapshot) || snapshot == null)
				return;
			if (_appliedRevision >= 0 && snapshot.Revision < _appliedRevision)
				return;

			if (!_hasClockOffset || snapshot.HostTime > _lastClockHostTime)
			{
				UpdateClockOffset(snapshot.HostTime);
				_lastClockHostTime = snapshot.HostTime;
			}
			double hostNow = ProjectedHostNow();

			int visualHash = ComputeVisualHash(snapshot);
			if (!_hasAppliedVisual || visualHash != _appliedVisualHash)
				ApplyVisualState(snapshot);
			_appliedVisualHash = visualHash;
			_hasAppliedVisual = true;

			bool newerRevision = snapshot.Revision > _appliedRevision;
			var projected = Project(snapshot, hostNow);
			if (!TimelineMatches(projected))
				ApplyTimeline(projected, newerRevision);

			_appliedRevision = snapshot.Revision;
			_hasAppliedSnapshot = true;
			_requestBackoff = RequestRetryBase;
			_nextRequestTime = float.MaxValue;
			_nextBoundaryPullTime = projected.SecondsToBoundary == float.MaxValue
				? double.MaxValue
				: Time.time + projected.SecondsToBoundary;
		}

		private void UpdateClockOffset(double hostTime)
		{
			double localNow = Time.time;
			double measured = localNow - hostTime;
			if (!_hasClockOffset)
			{
				_hasClockOffset = true;
				_clockOffset = measured;
				return;
			}
			if (measured < _clockOffset)
				_clockOffset = measured;
			else
				_clockOffset += (measured - _clockOffset) * 0.01;
		}

		private double ProjectedHostNow()
		{
			return _hasClockOffset ? Time.time - _clockOffset : Time.time;
		}

		private void ResetClientSessionState()
		{
			_appliedRevision = -1;
			_hasAppliedSnapshot = false;
			_hasAppliedVisual = false;
			_hasClockOffset = false;
			_lastClockHostTime = double.NaN;
			_nextRequestTime = float.MaxValue;
			_nextBoundaryPullTime = double.MaxValue;
			_requestBackoff = RequestRetryBase;
			_wasSubscribed = false;
		}

		private sealed class ProjectedState
		{
			public bool HasAnim;
			public int AnimHash;
			public byte Mode;
			public float BaseSpeed;
			public float PlaySpeedMultiplier = 1f;
			public float Elapsed;
			public bool Stopped;
			public float SecondsToBoundary = float.MaxValue;
			public readonly List<AnimationQueueEntry> Queue = new List<AnimationQueueEntry>();
		}

		private ProjectedState Project(AnimationSnapshotData snapshot, double hostNow)
		{
			var state = new ProjectedState
			{
				HasAnim = snapshot.HasAnim,
				AnimHash = snapshot.AnimHash,
				Mode = snapshot.Mode,
				BaseSpeed = snapshot.BaseSpeed,
				PlaySpeedMultiplier = snapshot.PlaySpeedMultiplier,
				Elapsed = snapshot.Elapsed,
				Stopped = snapshot.Stopped,
			};

			if (!state.HasAnim)
			{
				state.Stopped = true;
				return state;
			}

			var remaining = new List<AnimationQueueEntry>(snapshot.Queue.Count);
			for (int i = 0; i < snapshot.Queue.Count; i++)
				remaining.Add(snapshot.Queue[i].Clone());

			double delta = Math.Max(0.0, hostNow - snapshot.HostTime);
			float multiplier = state.PlaySpeedMultiplier;
			if (multiplier < 0f || float.IsNaN(multiplier) || float.IsInfinity(multiplier))
				multiplier = 1f;

			if (!state.Stopped && state.Mode != (byte)KAnim.PlayMode.Paused)
			{
				float elapsed = state.Elapsed + (float)(delta * state.BaseSpeed * multiplier);
				while (true)
				{
					float duration = GetAnimDuration(state.AnimHash);
					if (state.Mode == (byte)KAnim.PlayMode.Loop)
					{
						state.Elapsed = elapsed;
						break;
					}

					if (duration <= 0f)
					{
						state.Elapsed = elapsed;
						break;
					}

					float effectiveSpeed = state.BaseSpeed * multiplier;
					if (effectiveSpeed <= 0f)
					{
						state.Elapsed = elapsed;
						break;
					}

					if (elapsed <= duration)
					{
						state.Elapsed = elapsed;
						state.SecondsToBoundary = (duration - elapsed) / effectiveSpeed + BoundaryGrace;
						break;
					}

					float overshootSeconds = (elapsed - duration) / effectiveSpeed;
					elapsed = 0f;
					if (remaining.Count == 0)
					{
						state.Elapsed = duration;
						state.Stopped = true;
						break;
					}

					var next = PopQueueEntry(remaining);
					state.AnimHash = next.AnimHash;
					state.Mode = next.Mode;
					state.BaseSpeed = next.Speed;
					elapsed = next.TimeOffset;
					if (next.Mode == (byte)KAnim.PlayMode.Paused)
					{
						state.Elapsed = elapsed;
						break;
					}

					float nextEffective = state.BaseSpeed * multiplier;
					elapsed += overshootSeconds * nextEffective;
				}
			}

			for (int i = 0; i < remaining.Count; i++)
				state.Queue.Add(remaining[i]);
			return state;
		}

		// StartQueuedAnim skips looping entries when another entry is queued
		// (KAnimControllerBase.cs); replay the same rule when projecting a late snapshot.
		private static AnimationQueueEntry PopQueueEntry(List<AnimationQueueEntry> queue)
		{
			var next = queue[0];
			queue.RemoveAt(0);
			while (next.Mode == (byte)KAnim.PlayMode.Loop && queue.Count > 0)
			{
				next = queue[0];
				queue.RemoveAt(0);
			}
			return next;
		}

		private float GetAnimDuration(int animHash)
		{
			var anim = _animController.GetAnim(new HashedString(animHash));
			if (anim == null || anim.frameRate <= 0f)
				return 0f;
			return anim.numFrames / anim.frameRate;
		}

		private bool TimelineMatches(ProjectedState projected)
		{
			if (_animController == null)
				return false;

			if (!projected.HasAnim)
				return _animController.IsStopped();

			if (_animController.CurrentAnim == null)
				return false;
			if (_animController.currentAnim.HashValue != projected.AnimHash)
				return false;
			if ((byte)_animController.GetMode() != projected.Mode)
				return false;
			if (_animController.IsStopped() != projected.Stopped)
				return false;
			if (Mathf.Abs(_animController.PlaySpeedMultiplier - projected.PlaySpeedMultiplier) > 0.01f)
				return false;
			float expectedSpeed = projected.BaseSpeed * projected.PlaySpeedMultiplier;
			if (Mathf.Abs(_animController.GetPlaySpeed() - expectedSpeed) > 0.01f)
				return false;
			if (Mathf.Abs(_animController.GetElapsedTime() - projected.Elapsed) > DriftThreshold)
				return false;

			var queue = _animController.animQueue;
			if (queue == null || queue.Count != projected.Queue.Count)
				return false;
			int index = 0;
			foreach (var entry in queue)
			{
				var expected = projected.Queue[index++];
				if (entry.anim.HashValue != expected.AnimHash
					|| (byte)entry.mode != expected.Mode
					|| Mathf.Abs(entry.speed - expected.Speed) > 0.0001f
					|| Mathf.Abs(entry.timeOffset - expected.TimeOffset) > 0.001f)
					return false;
			}
			return true;
		}

		private void ApplyTimeline(ProjectedState projected, bool newerRevision)
		{
			bool wasApplying = IsApplyingSnapshot;
			IsApplyingSnapshot = true;
			try
			{
				_animController.PlaySpeedMultiplier = projected.PlaySpeedMultiplier;

				if (!projected.HasAnim)
				{
					if (!_animController.IsStopped())
						_animController.Stop();
					_animController.ClearQueue();
					return;
				}

				bool sameAnim = _animController.CurrentAnim != null
					&& _animController.currentAnim.HashValue == projected.AnimHash
					&& (byte)_animController.GetMode() == projected.Mode
					&& _animController.IsStopped() == projected.Stopped;
				bool restarted = newerRevision && !projected.Stopped
					&& projected.Elapsed + 0.25f < _animController.GetElapsedTime();

				if (sameAnim && !projected.Stopped && !restarted)
				{
					float effectiveSpeed = projected.BaseSpeed * projected.PlaySpeedMultiplier;
					if (Mathf.Abs(_animController.GetPlaySpeed() - effectiveSpeed) > 0.001f)
						_animController.playSpeed = effectiveSpeed;
					if (Mathf.Abs(_animController.GetElapsedTime() - projected.Elapsed) > 0.001f)
						_animController.SetElapsedTime(projected.Elapsed);
					_animController.ClearQueue();
					for (int i = 0; i < projected.Queue.Count; i++)
						QueueProjected(projected.Queue[i]);
				}
				else
				{
					_animController.Play(
						new HashedString(projected.AnimHash),
						(KAnim.PlayMode)projected.Mode,
						projected.BaseSpeed,
						projected.Elapsed);
					if (projected.Stopped)
					{
						_animController.SetElapsedTime(projected.Elapsed);
						_animController.Stop();
					}
					for (int i = 0; i < projected.Queue.Count; i++)
						QueueProjected(projected.Queue[i]);
				}

				_animController.forceRebuild = true;
				_animController.SuspendUpdates(false);
				_animController.ConfigureUpdateListener();
			}
			finally
			{
				IsApplyingSnapshot = wasApplying;
			}
		}

		private void QueueProjected(AnimationQueueEntry entry)
		{
			_animController.Queue(
				new HashedString(entry.AnimHash),
				(KAnim.PlayMode)entry.Mode,
				entry.Speed,
				entry.TimeOffset);
		}

		private void ApplyVisualState(AnimationSnapshotData snapshot)
		{
			bool wasApplying = IsApplyingSnapshot;
			IsApplyingSnapshot = true;
			try
			{
				ApplyHiddenSymbols(snapshot);
				ApplyOverrideFiles(snapshot);
				ApplySymbolOverrides(snapshot);
				ApplyEffects(snapshot);
			}
			finally
			{
				IsApplyingSnapshot = wasApplying;
			}
		}

		private void ApplyHiddenSymbols(AnimationSnapshotData snapshot)
		{
			if (_animController == null)
				return;
			var target = new HashSet<int>(snapshot.HiddenSymbols);
			var current = _animController.hiddenSymbolsSet != null
				? new List<KAnimHashedString>(_animController.hiddenSymbolsSet)
				: new List<KAnimHashedString>();
			for (int i = 0; i < current.Count; i++)
			{
				if (!target.Contains(current[i].HashValue))
					_animController.SetSymbolVisiblity(current[i], true);
			}
			for (int i = 0; i < snapshot.HiddenSymbols.Count; i++)
			{
				var symbol = new KAnimHashedString(snapshot.HiddenSymbols[i]);
				if (!_animController.GetSymbolVisiblity(symbol))
					continue;
				_animController.SetSymbolVisiblity(symbol, false);
			}
		}

		private void ApplyOverrideFiles(AnimationSnapshotData snapshot)
		{
			if (!OverrideFilesMatch(snapshot))
			{
				var current = new List<(string name, float priority)>();
				var overrides = _animController.OverrideAnimFiles;
				for (int i = 0; i < overrides.Count; i++)
				{
					if (overrides[i].file != null)
						current.Add((overrides[i].file.name, overrides[i].priority));
				}
				for (int i = 0; i < current.Count; i++)
				{
					if (!Assets.TryGetAnim(current[i].name, out var file))
						continue;
					_animController.RemoveAnimOverrides(file);
				}

				for (int i = 0; i < snapshot.OverrideFiles.Count; i++)
				{
					var desired = snapshot.OverrideFiles[i];
					if (string.IsNullOrEmpty(desired.Name))
						continue;
					if (!Assets.TryGetAnim(desired.Name, out var file))
					{
						DebugConsole.LogWarning($"[AnimStateSyncer] Could not find override kanim '{desired.Name}'");
						continue;
					}
					_animController.AddAnimOverrides(file, desired.Priority);
				}
			}
		}

		private bool OverrideFilesMatch(AnimationSnapshotData snapshot)
		{
			var current = _animController.OverrideAnimFiles;
			int currentCount = 0;
			for (int i = 0; i < current.Count; i++)
			{
				if (current[i].file != null)
					currentCount++;
			}
			if (currentCount != snapshot.OverrideFiles.Count)
				return false;

			int index = 0;
			for (int i = 0; i < current.Count; i++)
			{
				if (current[i].file == null)
					continue;
				var desired = snapshot.OverrideFiles[index++];
				if (!string.Equals(current[i].file.name, desired.Name)
					|| Mathf.Abs(current[i].priority - desired.Priority) > 0.0001f)
					return false;
			}
			return true;
		}

		private void ApplySymbolOverrides(AnimationSnapshotData snapshot)
		{
			if (_symbolOverrideController == null)
				return;

			var current = _symbolOverrideController.GetSymbolOverrides;
			if (SymbolOverridesMatch(current, snapshot))
				return;

			_symbolOverrideController.RemoveAllSymbolOverrides(int.MinValue);
			for (int i = 0; i < snapshot.SymbolOverrides.Count; i++)
			{
				var desired = snapshot.SymbolOverrides[i];
				if (string.IsNullOrEmpty(desired.SourceKanim))
					continue;
				string kanim = desired.SourceKanim;
				if (!kanim.Contains("_kanim"))
					kanim += "_kanim";
				if (!Assets.TryGetAnim(kanim, out var sourceFile))
				{
					DebugConsole.LogWarning($"[AnimStateSyncer] Could not find symbol kanim '{kanim}'");
					continue;
				}
				var build = sourceFile.GetData()?.build;
				var sourceSymbol = build?.GetSymbol(new KAnimHashedString(desired.SourceSymbolHash));
				if (sourceSymbol == null)
					continue;
				_symbolOverrideController.AddSymbolOverride(
					new HashedString(desired.TargetSymbolHash),
					sourceSymbol,
					desired.Priority);
			}
		}

		// KBatchedAnimEventToggler.Enable/Disable and StopAll (KBatchedAnimEventToggler.cs).
		private void ApplyEffects(AnimationSnapshotData snapshot)
		{
			if (snapshot.Effects.Count == 0)
				return;
			var togglers = gameObject.GetComponentsInChildren<KBatchedAnimEventToggler>(true);
			for (int i = 0; i < snapshot.Effects.Count; i++)
			{
				var desired = snapshot.Effects[i];
				KBatchedAnimEventToggler toggler = null;
				for (int j = 0; j < togglers.Length; j++)
				{
					var candidate = togglers[j];
					if (candidate == null)
						continue;
					if (string.Equals(candidate.enableEvent, desired.EnableEvent)
						&& string.Equals(candidate.disableEvent, desired.DisableEvent))
					{
						toggler = candidate;
						break;
					}
				}
				if (toggler == null)
					continue;
				var handler = toggler.GetComponentInParent<AnimEventHandler>();
				if (handler != null)
					handler.SetContext(new HashedString(desired.ContextHash));
				if (desired.Enabled)
					toggler.Enable(null);
				else
					toggler.Disable(null);
			}
		}

		private static bool SymbolOverridesMatch(
			SymbolOverrideController.SymbolEntry[] current,
			AnimationSnapshotData snapshot)
		{
			if (current.Length != snapshot.SymbolOverrides.Count)
				return false;
			for (int i = 0; i < current.Length; i++)
			{
				var desired = snapshot.SymbolOverrides[i];
				var entry = current[i];
				string sourceKanim = entry.sourceSymbol != null && entry.sourceSymbol.build != null
					? entry.sourceSymbol.build.name
					: string.Empty;
				if (entry.targetSymbol.HashValue != desired.TargetSymbolHash
					|| entry.sourceSymbolId.HashValue != desired.SourceSymbolHash
					|| !string.Equals(sourceKanim, desired.SourceKanim)
					|| entry.priority != desired.Priority)
					return false;
			}
			return true;
		}
	}
}
