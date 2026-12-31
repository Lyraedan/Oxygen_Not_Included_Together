using System;
using KSerialization;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Codecs.Navigation;
using ONI_Together.Networking.Transport;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[SyncPriority(350)]
	public class NavigatorSyncer : NetworkBehaviour
	{
		private const float TransitionHeartbeatSeconds = 1f;
		private const float IdleHeartbeatSeconds = 5f;
		private const float KeyframeRepairSeconds = 10f;
		private const float PositionPublishEpsilon = 0.02f;
		private const float TeleportSnapDistance = 8f;
		private const float ClientPlaybackDelaySeconds = 0.12f;
		private const float CatchUpStartError = 0.35f;
		private const float CatchUpStopError = 0.12f;
		private const float CatchUpGain = 2f;
		private const float CatchUpMaxBoost = 2.5f;
		private const float PositionCorrectionSpeed = 8f;
		private const float StoppedCatchUpSpeed = 8f;
		private const float ExternalAnimationGraceSeconds = 0.25f;
		private const int PlaybackBufferBaseMs = 0;

		private static readonly int StateBlobHash = nameof(_stateBlob).GetHashCode();
		private static readonly int KeyframeBlobHash = nameof(_keyframeBlob).GetHashCode();

		// Motion/transition stream is self-contained and latest-wins: never put it on the reliable queue.
		[SyncVar(Hook = nameof(OnStateBlobChanged), SendMode = (int)PacketSendMode.UnreliableNoDelay)]
		private byte[] _stateBlob = Array.Empty<byte>();

		// Low-frequency reliable keyframe for joins, repairs, and stop/pause/nav/facing changes.
		[SyncVar(Hook = nameof(OnKeyframeBlobChanged), SendMode = (int)PacketSendMode.ReliableImmediate)]
		private byte[] _keyframeBlob = Array.Empty<byte>();

		private Navigator _navigator;
		private TransitionDriver _driver;
		private Facing _facing;
		private KBatchedAnimController _anim;

		private int _revision;
		private NavigatorStateData _lastPublished;
		private bool _hasLastPublished;
		private long _nextHeartbeatHostMs;
		private long _lastKeyframeHostMs;
		private bool _keyframePending;
		private bool _hostTransitionActive;
		private Navigator.ActiveTransition _hostTransitionObject;
		private int _hostTransitionStartCell;
		private Vector3 _hostTransitionStartPosition;
		private Vector3 _hostTargetPosition;
		private int _hostTransitionX;
		private int _hostTransitionY;
		private bool _hostIsLooping;
		private byte _hostStartNavType;
		private byte _hostEndNavType;
		private int _hostPreAnimHash;
		private int _hostAnimHash;
		private int _previousHostPreAnimHash;
		private int _previousHostAnimHash;
		private float _hostSpeed;
		private float _hostAnimSpeed;
		private int _hostSceneLayer;
		private long _hostTransitionStartMs;

		private bool _hasAuthoritativeState;
		private NavigatorStateData _authoritativeState;
		private int _lastRevision = -1;
		private long _pendingPacketTimestamp;

		private byte _localState = NavigatorSyncStateKind.Stopped;
		private bool _localHasTransition;
		private bool _localLooping;
		private int _localX;
		private int _localY;
		private float _localSpeed;
		private Vector3 _localTransitionStart;
		private Vector3 _localTransitionTarget;
		private float _localElapsedSeconds;
		private int _localPreAnimHash;
		private int _localAnimHash;
		private int _previousPreAnimHash;
		private int _previousAnimHash;
		private float _localAnimSpeed;
		private int _localSceneLayer;
		private byte _appliedNavType = byte.MaxValue;
		private float _lastExternalAnimationTime = -10f;
		private Vector3 _stoppedTargetPosition;
		private bool _hasStoppedTarget;
		private bool _hasHostAnchor;
		private Vector3 _hostAnchorPosition;
		private long _hostAnchorHostMs;
		private float _localCatchUpBoost = 1f;
		private bool _catchUpActive;
		private Vector3 _positionCorrectionOffset;
		private bool _reportedEarlyArrival;

		private float _clockOffsetMs;
		private float _jitterEstimateMs;
		private bool _hasClockOffset;
		private long _lastHostTimestamp;

		private float _requestStateTimer;
		private int _requestStateAttempts;

		internal bool OwnsMovementAnimation
		{
			get
			{
				if (MultiplayerSession.IsHost)
					return _navigator != null && _navigator.smi != null && _navigator.IsMoving();
				if (MultiplayerSession.IsClient)
					return _localState == NavigatorSyncStateKind.Moving || _localState == NavigatorSyncStateKind.Paused;
				return false;
			}
		}

		internal bool ShouldIgnoreGenericAnimation(int animHash)
		{
			if (animHash == 0)
				return false;
			return animHash == _localAnimHash
				|| animHash == _localPreAnimHash
				|| animHash == _previousAnimHash
				|| animHash == _previousPreAnimHash;
		}

		internal bool ShouldSuppressHostAnimation(int animHash)
		{
			if (animHash == 0 || !MultiplayerSession.IsHost)
				return false;
			var transition = _driver != null ? _driver.GetTransition : null;
			if (transition != null
				&& (animHash == transition.anim.HashValue || animHash == transition.preAnim.HashValue))
				return true;
			return animHash == _previousHostAnimHash || animHash == _previousHostPreAnimHash;
		}

		internal void NotifyExternalAnimationApplied(int animHash)
		{
			_lastExternalAnimationTime = Time.unscaledTime;
		}

		public override void OnSpawn()
		{
			using var _ = Profiler.Scope();
			InterestGroup = -1;
			base.OnSpawn();
			SyncInterval = 0.05f;
			EnsureCached();
			NavigatorReconciliationSyncer.Instance?.Register(this);
		}

		internal bool HasAuthoritativeState => _hasAuthoritativeState;
		internal int LastRevision => _lastRevision;
		internal byte LocalPlaybackState => _localState;
		internal float CatchUpBoost => _localCatchUpBoost;
		internal bool TryGetAuthoritativeCell(out int cell)
		{
			if (!_hasAuthoritativeState)
			{
				cell = -1;
				return false;
			}
			cell = _authoritativeState.Cell;
			return true;
		}

		public override void OnCleanUp()
		{
			using var _ = Profiler.Scope();
			NavigatorReconciliationSyncer.Instance?.Unregister(this);
			ResetClientState();
			base.OnCleanUp();
		}

		private void EnsureCached()
		{
			if (_navigator == null)
				TryGetComponent(out _navigator);
			if (_driver == null && _navigator != null)
				_driver = _navigator.transitionDriver;
			if (_facing == null)
				TryGetComponent(out _facing);
			if (_anim == null && _navigator != null)
				_anim = _navigator.animController;
			if (_anim == null)
				TryGetComponent(out _anim);
		}

		private void Update()
		{
			using var _ = Profiler.Scope();
			EnsureCached();
			if (_navigator == null)
				return;

			if (MultiplayerSession.IsHost)
			{
				if (MultiplayerSession.InActiveSession)
					UpdateHost();
				return;
			}

			if (MultiplayerSession.IsClient)
				UpdateClient();
		}

		internal void OnHostTransitionBegun()
		{
			using var _ = Profiler.Scope();
			EnsureCached();
			if (!MultiplayerSession.IsHost || _navigator == null || _driver == null)
				return;
			RecordHostTransitionStart(_driver.GetTransition);
			PublishHostState(force: true, stableChange: false);
		}

		internal void OnHostNavigatorStateChanged()
		{
			using var _ = Profiler.Scope();
			EnsureCached();
			if (!MultiplayerSession.IsHost || _navigator == null)
				return;
			PublishHostState(force: true, stableChange: true);
		}

		private void UpdateHost()
		{
			if (_navigator == null || !MultiplayerSession.InActiveSession)
				return;

			TryFlushPendingKeyframe();
			bool moving = _navigator.smi != null && _navigator.IsMoving() && _driver != null && _driver.GetTransition != null;
			if (moving)
			{
				var transition = _driver.GetTransition;
				if (!_hostTransitionActive || _hostTransitionObject != transition || !HostTransitionMatches(transition))
					RecordHostTransitionStart(transition);
				PublishHostState(force: false, stableChange: false);
			}
			else
			{
				bool paused = _navigator.smi != null && _navigator.smi.sm != null
					&& _navigator.smi.IsInsideState(_navigator.smi.sm.paused);
				if (!paused && _hostTransitionActive)
				{
					_hostTransitionActive = false;
					_hostTransitionObject = null;
				}
				PublishHostState(force: false, stableChange: false);
			}
		}

		private bool HostTransitionMatches(Navigator.ActiveTransition transition)
		{
			return transition != null
				&& _hostTransitionX == transition.x
				&& _hostTransitionY == transition.y
				&& _hostIsLooping == transition.isLooping
				&& _hostStartNavType == (byte)transition.start
				&& _hostEndNavType == (byte)transition.end
				&& _hostPreAnimHash == transition.preAnim.HashValue
				&& _hostAnimHash == transition.anim.HashValue
				&& Mathf.Approximately(_hostAnimSpeed, transition.animSpeed);
		}

		private void RecordHostTransitionStart(Navigator.ActiveTransition transition)
		{
			if (_navigator == null || transition == null)
				return;

			int startCell = Grid.PosToCell(_navigator.transform.position);
			Grid.SceneLayer sceneLayer = _navigator.sceneLayer;
			if (transition.start == NavType.Tube || transition.end == NavType.Tube)
				sceneLayer = Grid.SceneLayer.BuildingUse;
			else if (transition.start == NavType.Solid && transition.end == NavType.Solid)
				sceneLayer = Grid.SceneLayer.FXFront;

			int targetCell = Grid.OffsetCell(startCell, transition.x, transition.y);
			Vector3 targetPosition;
			if (transition.navGridTransition.useXOffset)
			{
				if (transition.x < 0)
					targetPosition = Grid.CellToPosRBC(targetCell, sceneLayer);
				else if (transition.x > 0)
					targetPosition = Grid.CellToPosLBC(targetCell, sceneLayer);
				else
					targetPosition = Grid.CellToPosCBC(targetCell, sceneLayer);
			}
			else
			{
				targetPosition = Grid.CellToPosCBC(targetCell, sceneLayer);
			}

			_hostTransitionActive = true;
			_hostTransitionObject = transition;
			_hostTransitionStartCell = startCell;
			_hostTransitionStartPosition = _navigator.transform.position;
			_hostTargetPosition = targetPosition;
			_hostTransitionX = transition.x;
			_hostTransitionY = transition.y;
			_hostIsLooping = transition.isLooping;
			_hostStartNavType = (byte)transition.start;
			_hostEndNavType = (byte)transition.end;
			int preAnimHash = transition.preAnim.HashValue;
			int animHash = transition.anim.HashValue;
			if (animHash != _hostAnimHash || preAnimHash != _hostPreAnimHash)
			{
				_previousHostAnimHash = _hostAnimHash;
				_previousHostPreAnimHash = _hostPreAnimHash;
			}
			_hostPreAnimHash = preAnimHash;
			_hostAnimHash = animHash;
			_hostSpeed = transition.speed;
			_hostAnimSpeed = transition.animSpeed;
			_hostSceneLayer = (int)sceneLayer;
			_hostTransitionStartMs = NowHostMs();
		}

		private NavigatorStateData BuildHostState(int netId)
		{
			var state = new NavigatorStateData
			{
				NetId = netId,
				Revision = _revision,
				NavType = (byte)_navigator.CurrentNavType,
				WorldId = _navigator.GetMyWorldId(),
				Position = _navigator.transform.position,
				AnchorHostTimeMs = NowHostMs(),
			};
			if (state.WorldId < 0)
				state.WorldId = 0;
			state.Cell = Grid.PosToCell(state.Position);

			bool paused = _navigator.smi != null && _navigator.smi.sm != null
				&& _navigator.smi.IsInsideState(_navigator.smi.sm.paused);
			bool moving = _navigator.smi != null && _navigator.IsMoving();
			state.State = paused
				? NavigatorSyncStateKind.Paused
				: moving ? NavigatorSyncStateKind.Moving : NavigatorSyncStateKind.Stopped;

			bool facingLeft = _facing != null && _facing.GetFacing();
			bool flipY = _anim != null && _anim.FlipY;
			state.Facing = (byte)((facingLeft ? 1 : 0) | (flipY ? 2 : 0));

			if ((state.State == NavigatorSyncStateKind.Moving || state.State == NavigatorSyncStateKind.Paused)
				&& _hostTransitionActive)
			{
				state.HasTransition = true;
				state.IsLooping = _hostIsLooping;
				state.TransitionX = _hostTransitionX;
				state.TransitionY = _hostTransitionY;
				state.StartNavType = _hostStartNavType;
				state.EndNavType = _hostEndNavType;
				state.PreAnimHash = _hostPreAnimHash;
				state.AnimHash = _hostAnimHash;
				state.Speed = _hostSpeed;
				state.AnimSpeed = _hostAnimSpeed;
				state.SceneLayer = _hostSceneLayer;
				state.TransitionStartPosition = _hostTransitionStartPosition;
				state.TargetPosition = _hostTargetPosition;
				state.StartHostTimeMs = _hostTransitionStartMs;
			}
			else
			{
				state.SceneLayer = (int)_navigator.sceneLayer;
			}
			return state;
		}

		private void PublishHostState(bool force, bool stableChange)
		{
			EnsureCached();
			if (_navigator == null || _driver == null)
				return;
			int netId = NetId;
			if (netId == 0)
				return;

			var state = BuildHostState(netId);
			long now = NowHostMs();
			bool hadPrevious = _hasLastPublished;
			bool changed = !hadPrevious || !SamePublishedState(_lastPublished, state);
			bool heartbeat = hadPrevious && now >= _nextHeartbeatHostMs;
			if (!force && !changed && !heartbeat)
				return;

			bool stable = !hadPrevious || IsStableStateChange(_lastPublished, state) || stableChange;
			_revision++;
			state.Revision = _revision;
			state.Position = _navigator.transform.position;
			state.Cell = Grid.PosToCell(state.Position);
			state.AnchorHostTimeMs = now;
			byte[] blob = NavigatorStateCodec.EncodeState(state);
			_stateBlob = blob;
			_lastPublished = state;
			_hasLastPublished = true;

			double heartbeatSeconds = state.State == NavigatorSyncStateKind.Moving
				? TransitionHeartbeatSeconds
				: IdleHeartbeatSeconds;
			long heartbeatMs = (long)(heartbeatSeconds * 1000.0);
			long phaseMs = hadPrevious ? 0L : (long)((uint)(netId * 397) % (uint)Math.Max(1L, heartbeatMs));
			_nextHeartbeatHostMs = now + heartbeatMs + phaseMs;
			MarkSyncVarAsDirty(StateBlobHash);
			NavigatorSyncDiagnostics.RecordMotionPublish(heartbeat && !changed);

			bool keyframeDue = stable || now - _lastKeyframeHostMs >= (long)(KeyframeRepairSeconds * 1000f);
			if (keyframeDue)
			{
				if (!NetworkCongestion.HasCongestedHostClient())
					SendHostKeyframe(state, now);
				else
				{
					_keyframePending = true;
					NavigatorSyncDiagnostics.RecordKeyframeDeferred();
				}
			}

			NavigatorReconciliationSyncer.Instance?.NotifyNavigatorChanged(this, stable);
		}

		private static bool IsStableStateChange(in NavigatorStateData previous, in NavigatorStateData current)
		{
			return previous.State != current.State
				|| previous.NavType != current.NavType
				|| previous.Facing != current.Facing
				|| (!previous.HasTransition && current.HasTransition);
		}

		private void SendHostKeyframe(NavigatorStateData state, long now)
		{
			_keyframeBlob = NavigatorStateCodec.EncodeState(state);
			_lastKeyframeHostMs = now;
			_keyframePending = false;
			MarkSyncVarAsDirty(KeyframeBlobHash);
			NavigatorSyncDiagnostics.RecordKeyframeSent();
		}

		private void TryFlushPendingKeyframe()
		{
			if (!_keyframePending || !_hasLastPublished)
				return;
			if (NetworkCongestion.HasCongestedHostClient())
				return;
			long now = NowHostMs();
			var state = _lastPublished;
			state.Revision = _revision;
			state.Position = _navigator.transform.position;
			state.Cell = Grid.PosToCell(state.Position);
			state.AnchorHostTimeMs = now;
			SendHostKeyframe(state, now);
			NavigatorSyncDiagnostics.RecordKeyframeFlushed();
		}

		private static bool SamePublishedState(in NavigatorStateData a, in NavigatorStateData b)
		{
			if (a.State != b.State
				|| a.NavType != b.NavType
				|| a.Facing != b.Facing
				|| a.SceneLayer != b.SceneLayer
				|| a.HasTransition != b.HasTransition
				|| a.IsLooping != b.IsLooping
				|| a.TransitionX != b.TransitionX
				|| a.TransitionY != b.TransitionY
				|| a.StartNavType != b.StartNavType
				|| a.EndNavType != b.EndNavType
				|| a.PreAnimHash != b.PreAnimHash
				|| a.AnimHash != b.AnimHash
				|| !Mathf.Approximately(a.Speed, b.Speed)
				|| !Mathf.Approximately(a.AnimSpeed, b.AnimSpeed)
				|| a.StartHostTimeMs != b.StartHostTimeMs)
			{
				return false;
			}

			if (a.HasTransition)
			{
				if ((a.TransitionStartPosition - b.TransitionStartPosition).sqrMagnitude > 0.0001f
					|| (a.TargetPosition - b.TargetPosition).sqrMagnitude > 0.0001f)
					return false;
			}
			else if (a.State != NavigatorSyncStateKind.Moving
				&& (a.Position - b.Position).sqrMagnitude > PositionPublishEpsilon * PositionPublishEpsilon)
			{
				return false;
			}
			return true;
		}

		internal bool TryCaptureHostRecord(out NavigatorStateData record)
		{
			record = default;
			EnsureCached();
			if (_navigator == null)
				return false;
			int netId = NetId;
			if (netId == 0)
				return false;
			record = BuildHostState(netId);
			record.Revision = _revision;
			record.Position = _navigator.transform.position;
			record.Cell = Grid.PosToCell(record.Position);
			record.AnchorHostTimeMs = NowHostMs();
			return true;
		}

		internal bool TryCaptureLocalRecord(out NavigatorStateData record)
		{
			record = default;
			if (!_hasAuthoritativeState)
				return false;
			record = _authoritativeState;
			int netId = NetId;
			if (netId != 0)
				record.NetId = netId;
			return record.NetId != 0;
		}

		internal void ApplyReconciliationState(NavigatorStateData record)
		{
			using var _ = Profiler.Scope();
			if (MultiplayerSession.IsHost || record.NetId == 0)
				return;
			if (record.Revision < _lastRevision)
				return;
			// Reconciliation snapshots have no send timestamp; applying their capture time
			// would fold snapshot latency into the playback clock's jitter estimate.
			ApplyAuthoritativeState(record, 0);
		}

		public override void ApplySyncVar(int fieldHash, object value, long timestamp = 0)
		{
			if (fieldHash == StateBlobHash || fieldHash == KeyframeBlobHash)
				_pendingPacketTimestamp = timestamp;
			base.ApplySyncVar(fieldHash, value, timestamp);
		}

		private void OnStateBlobChanged(byte[] oldValue, byte[] newValue)
		{
			OnReplicatedStateBlobChanged(newValue);
		}

		private void OnKeyframeBlobChanged(byte[] oldValue, byte[] newValue)
		{
			OnReplicatedStateBlobChanged(newValue);
		}

		private void OnReplicatedStateBlobChanged(byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (MultiplayerSession.IsHost || !MultiplayerSession.InActiveSession)
				return;
			if (!NavigatorStateCodec.TryDecodeState(blob, out var state))
				return;
			long timestamp = _pendingPacketTimestamp != 0 ? _pendingPacketTimestamp : NowHostMs();
			_pendingPacketTimestamp = 0;
			if (state.NetId == 0)
				state.NetId = NetId;
			ApplyAuthoritativeState(state, timestamp);
		}

		private void ApplyAuthoritativeState(NavigatorStateData state, long hostTimestamp)
		{
			if (state.Revision < _lastRevision)
				return;

			EnsureCached();
			if (_navigator == null)
				return;

			UpdateClock(hostTimestamp);
			var previous = _authoritativeState;
			bool hadState = _hasAuthoritativeState;
			bool newTransition = !hadState
				|| !SameTransition(previous, state)
				|| previous.StartHostTimeMs != state.StartHostTimeMs;

			_authoritativeState = state;
			_hasAuthoritativeState = true;
			_lastRevision = Math.Max(_lastRevision, state.Revision);

			ApplyNavTypeAndFacing(state);

			if (state.State == NavigatorSyncStateKind.Paused)
			{
				_hasStoppedTarget = false;
				_hasHostAnchor = false;
				_catchUpActive = false;
				_positionCorrectionOffset = Vector3.zero;
				if (newTransition && state.HasTransition)
				{
					bool allowElapsed = !hadState;
					InitializeLocalTransition(state, state.Position, EstimateElapsedSeconds(state, allowElapsed));
					ApplyLocalTransitionAnimation(state, allowElapsed);
				}
				if (!hadState || previous.State != NavigatorSyncStateKind.Paused)
					ApplyPosition(state.Position);
				_localState = NavigatorSyncStateKind.Paused;
				return;
			}

			if (state.State == NavigatorSyncStateKind.Moving && state.HasTransition)
			{
				if (newTransition)
				{
					bool bridgeContinuousMotion = hadState
						&& previous.State == NavigatorSyncStateKind.Moving
						&& previous.HasTransition
						&& previous.IsLooping
						&& state.IsLooping
						&& _localState == NavigatorSyncStateKind.Moving
						&& _localHasTransition;
					bool allowElapsed = !hadState && !bridgeContinuousMotion;
					Vector3 startPosition = bridgeContinuousMotion
						? _navigator.transform.position
						: state.Position;
					float initialElapsed = bridgeContinuousMotion ? 0f : -ClientPlaybackDelaySeconds;
					Vector3 correctionOffset = Vector3.zero;
					if (!bridgeContinuousMotion && hadState && Time.timeScale > 0f)
					{
						Vector3 localPosition = _navigator.transform.position;
						Vector3 offset = localPosition - startPosition;
						if (offset.sqrMagnitude > 0.0025f && offset.sqrMagnitude <= TeleportSnapDistance * TeleportSnapDistance)
						{
							correctionOffset = offset;
							NavigatorSyncDiagnostics.RecordNonBridgedCorrection();
						}
					}
					InitializeLocalTransition(state, startPosition, initialElapsed);
					_positionCorrectionOffset = correctionOffset;
					_localState = NavigatorSyncStateKind.Moving;
					_hasStoppedTarget = false;
					_localCatchUpBoost = 1f;
					_catchUpActive = false;
					_reportedEarlyArrival = false;
					ApplyLocalTransitionAnimation(state, allowElapsed);
					UpdateHostAnchor(state);
					return;
				}

				_localState = NavigatorSyncStateKind.Moving;
				if (Time.timeScale <= 0f)
				{
					_localTransitionStart = state.Position;
					_localElapsedSeconds = 0f;
					_positionCorrectionOffset = Vector3.zero;
					ApplyPosition(state.Position);
				}
				else
				{
					UpdateHostAnchor(state);
					if (Vector3.Distance(_navigator.transform.position, state.Position) > TeleportSnapDistance)
					{
						_localTransitionStart = state.Position;
						_localElapsedSeconds = 0f;
						_positionCorrectionOffset = Vector3.zero;
						ApplyPosition(state.Position);
					}
				}
				return;
			}

			bool stoppedChanged = !hadState
				|| previous.State != NavigatorSyncStateKind.Stopped
				|| previous.NavType != state.NavType;
			_localState = NavigatorSyncStateKind.Stopped;
			_localHasTransition = false;
			_localElapsedSeconds = 0f;
			_hasHostAnchor = false;
			_localCatchUpBoost = 1f;
			_catchUpActive = false;
			_positionCorrectionOffset = Vector3.zero;
			_reportedEarlyArrival = false;
			if (!hadState || Time.timeScale <= 0f
				|| Vector3.Distance(_navigator.transform.position, state.Position) > TeleportSnapDistance)
			{
				ApplyPosition(state.Position);
				_hasStoppedTarget = false;
			}
			else
			{
				_stoppedTargetPosition = state.Position;
				_hasStoppedTarget = true;
			}
			if (stoppedChanged)
				ApplyIdleAnimation(state);
		}

		private void UpdateHostAnchor(in NavigatorStateData state)
		{
			if (!_localLooping || state.AnchorHostTimeMs <= 0)
			{
				_hasHostAnchor = false;
				return;
			}
			_hasHostAnchor = true;
			_hostAnchorPosition = state.Position;
			_hostAnchorHostMs = state.AnchorHostTimeMs;
		}

		private void InitializeLocalTransition(in NavigatorStateData state, Vector3 startPosition, float initialElapsedSeconds)
		{
			_localHasTransition = true;
			_localLooping = state.IsLooping;
			_localX = state.TransitionX;
			_localY = state.TransitionY;
			_localSpeed = state.Speed;
			_localTransitionStart = startPosition;
			_localTransitionTarget = state.TargetPosition;
			_localElapsedSeconds = initialElapsedSeconds;
			if (_localLooping && _localSpeed > 0f)
			{
				float duration = Vector3.Distance(_localTransitionStart, _localTransitionTarget) / _localSpeed;
				_localElapsedSeconds = Mathf.Min(_localElapsedSeconds, duration);
			}
			if (_localAnimHash != state.AnimHash || _localPreAnimHash != state.PreAnimHash)
			{
				_previousAnimHash = _localAnimHash;
				_previousPreAnimHash = _localPreAnimHash;
			}
			_localPreAnimHash = state.PreAnimHash;
			_localAnimHash = state.AnimHash;
			_localAnimSpeed = state.AnimSpeed;
			_localSceneLayer = state.SceneLayer;
		}

		private float EstimateElapsedSeconds(in NavigatorStateData state, bool allowElapsed)
		{
			if (!allowElapsed)
				return 0f;
			long realElapsedMs = EstimatedHostNowMs() - state.StartHostTimeMs;
			if (realElapsedMs <= 150)
				return 0f;
			float scale = Time.timeScale > 0f ? Time.timeScale : 0f;
			return (realElapsedMs / 1000f) * scale;
		}

		private static bool SameTransition(in NavigatorStateData a, in NavigatorStateData b)
		{
			if (a.HasTransition != b.HasTransition)
				return false;
			if (!a.HasTransition)
				return true;
			return a.IsLooping == b.IsLooping
				&& a.TransitionX == b.TransitionX
				&& a.TransitionY == b.TransitionY
				&& a.StartNavType == b.StartNavType
				&& a.EndNavType == b.EndNavType
				&& a.PreAnimHash == b.PreAnimHash
				&& a.AnimHash == b.AnimHash
				&& (a.TransitionStartPosition - b.TransitionStartPosition).sqrMagnitude <= 0.0001f
				&& (a.TargetPosition - b.TargetPosition).sqrMagnitude <= 0.0001f;
		}

		private void UpdateClient()
		{
			if (!MultiplayerSession.InActiveSession)
			{
				if (_hasAuthoritativeState)
					ResetClientState();
				return;
			}

			EnsureCached();
			if (_navigator == null)
				return;

			if (!_hasAuthoritativeState)
			{
				_requestStateTimer += Time.unscaledDeltaTime;
				float interval = _requestStateAttempts == 0 ? 0.5f : 1f;
				if (_requestStateTimer >= interval && NetId != 0)
				{
					_requestStateTimer = 0f;
					_requestStateAttempts++;
					NavigatorSyncDiagnostics.RecordStateRequestSent();
					CallCommand(nameof(CmdRequestState), MultiplayerSession.LocalUserID);
				}
				return;
			}

			if (_localState == NavigatorSyncStateKind.Moving && _localHasTransition)
			{
				float desiredBoost = 1f;
				if (_localLooping && _hasHostAnchor && Time.timeScale > 0f)
				{
					Vector3 hostNow = ComputeHostAnchorPositionNow();
					float localRemaining = Vector3.Distance(_navigator.transform.position, _localTransitionTarget);
					float hostRemaining = Vector3.Distance(hostNow, _localTransitionTarget);
					float delayDistance = ClientPlaybackDelaySeconds * Time.timeScale * _localSpeed;
					float targetRemaining = hostRemaining + delayDistance;
					float error = localRemaining - targetRemaining;
					if (!_catchUpActive)
					{
						if (error > CatchUpStartError)
						{
							_catchUpActive = true;
							NavigatorSyncDiagnostics.RecordCatchUpActivation();
						}
					}
					else if (error < CatchUpStopError)
					{
						_catchUpActive = false;
					}
					if (_catchUpActive)
					{
						desiredBoost = Mathf.Clamp(1f + error * CatchUpGain, 1f, CatchUpMaxBoost);
						if (targetRemaining > 0.01f)
							desiredBoost = Mathf.Min(desiredBoost, localRemaining / targetRemaining);
					}
					NavigatorSyncDiagnostics.RecordCatchUpSample(_localCatchUpBoost);
				}
				_localCatchUpBoost = Mathf.MoveTowards(_localCatchUpBoost, desiredBoost, Time.deltaTime * 4f);
				_localElapsedSeconds += Time.deltaTime * _localCatchUpBoost;
				Vector3 target = _localLooping ? ComputeLocalPosition() : _localTransitionStart;
				target += _positionCorrectionOffset;
				_positionCorrectionOffset = Vector3.MoveTowards(_positionCorrectionOffset, Vector3.zero, PositionCorrectionSpeed * Time.deltaTime);
				target.z = Grid.GetLayerZ((Grid.SceneLayer)_localSceneLayer);
				ApplyPosition(target);

				if (_localLooping)
				{
					float remaining = Vector3.Distance(ComputeLocalPosition(), _localTransitionTarget);
					if (remaining <= 0.02f)
					{
						NavigatorSyncDiagnostics.RecordTargetWait(Time.deltaTime);
						if (!_reportedEarlyArrival && _hasHostAnchor)
						{
							float hostRemaining = Vector3.Distance(ComputeHostAnchorPositionNow(), _localTransitionTarget);
							if (hostRemaining > 0.15f)
							{
								_reportedEarlyArrival = true;
								NavigatorSyncDiagnostics.RecordEarlyArrival();
							}
						}
					}
				}
			}
			else if (_localState == NavigatorSyncStateKind.Stopped && _hasStoppedTarget)
			{
				Vector3 current = _navigator.transform.position;
				if ((current - _stoppedTargetPosition).sqrMagnitude > 0.000001f)
				{
					float step = Mathf.Max(StoppedCatchUpSpeed, _localSpeed * 2f) * Time.deltaTime;
					ApplyPosition(Vector3.MoveTowards(current, _stoppedTargetPosition, step));
				}
			}
		}

		[Command(SendMode = (int)PacketSendMode.UnreliableNoDelay)]
		private void CmdRequestState(ulong requesterId)
		{
			using var _ = Profiler.Scope();
			if (!isServer || requesterId == 0)
				return;
			if (!MultiplayerSession.ConnectedPlayers.TryGetValue(requesterId, out var player) || player?.Connection == null)
				return;
			if (NetworkCongestion.ShouldDeferReliable(player.Connection))
			{
				NavigatorSyncDiagnostics.RecordStateRequestDeferred();
				return;
			}
			OxySyncManager.SendFullStateForEntityToPlayer(requesterId, NetId);
		}

		private Vector3 ComputeLocalPosition()
		{
			return ComputePositionAlongTransition(_localTransitionStart, _localElapsedSeconds);
		}

		private Vector3 ComputeHostAnchorPositionNow()
		{
			float hostElapsed = Mathf.Max(0f, (EstimatedHostNowMs() - _hostAnchorHostMs) / 1000f)
				* (Time.timeScale > 0f ? Time.timeScale : 0f);
			return ComputePositionAlongTransition(_hostAnchorPosition, hostElapsed);
		}

		private Vector3 ComputePositionAlongTransition(Vector3 start, float elapsedSeconds)
		{
			if (elapsedSeconds <= 0f)
				return start;
			float distance = elapsedSeconds * _localSpeed;
			Vector3 position = start;
			if (_localX > 0)
				position.x = Mathf.Min(start.x + distance, _localTransitionTarget.x);
			else if (_localX < 0)
				position.x = Mathf.Max(start.x - distance, _localTransitionTarget.x);
			else
				position.x = _localTransitionTarget.x;

			if (_localY > 0)
				position.y = Mathf.Min(start.y + distance, _localTransitionTarget.y);
			else if (_localY < 0)
				position.y = Mathf.Max(start.y - distance, _localTransitionTarget.y);
			else
				position.y = _localTransitionTarget.y;
			return position;
		}

		private void ApplyNavTypeAndFacing(in NavigatorStateData state)
		{
			if (_navigator != null)
			{
				var navType = (NavType)state.NavType;
				if (navType < NavType.NumNavTypes && _navigator.CurrentNavType != navType)
				{
					_navigator.SetCurrentNavType(navType);
					_appliedNavType = state.NavType;
				}
			}

			bool facingLeft = (state.Facing & 1) != 0;
			bool flipY = (state.Facing & 2) != 0;
			if (_facing != null && _facing.GetFacing() != facingLeft)
				_facing.SetFacing(facingLeft);
			if (_anim != null)
			{
				if (_anim.FlipX != facingLeft)
					_anim.FlipX = facingLeft;
				if (_anim.FlipY != flipY)
					_anim.FlipY = flipY;
			}
		}

		private float GetAnimDuration(HashedString animHash)
		{
			if (_anim == null || !animHash.IsValid)
				return 0f;
			var anim = _anim.GetAnim(animHash);
			if (anim == null)
				return 0f;
			if (anim.frameRate > 0f && anim.numFrames > 0)
				return anim.numFrames / anim.frameRate;
			return anim.totalTime;
		}

		private void ApplyLocalTransitionAnimation(in NavigatorStateData state, bool allowElapsed)
		{
			if (_anim == null)
				return;
			var preAnim = new HashedString(state.PreAnimHash);
			var anim = new HashedString(state.AnimHash);
			if (!anim.IsValid && !preAnim.IsValid)
				return;

			float speedScale = state.AnimSpeed > 0f ? state.AnimSpeed : 1f;
			float timelineElapsed = EstimateElapsedSeconds(state, allowElapsed) * speedScale;
			float preDuration = GetAnimDuration(preAnim);
			float animDuration = GetAnimDuration(anim);

			NavigatorAnimationOwnership.BeginLocalNavigationAnimation();
			try
			{
				var sceneLayer = (Grid.SceneLayer)state.SceneLayer;
				if (_anim.sceneLayer != sceneLayer)
					_anim.SetSceneLayer(sceneLayer);
				_anim.PlaySpeedMultiplier = speedScale;

				if (state.IsLooping)
				{
					bool hasPre = preAnim.IsValid;
					bool sameAnim = _anim.currentAnim == anim;
					bool samePre = hasPre && _anim.currentAnim == preAnim;
					if (samePre)
					{
						_anim.ClearQueue();
						_anim.Queue(anim, KAnim.PlayMode.Loop);
					}
					else if (sameAnim)
					{
						if (_anim.PlayMode != KAnim.PlayMode.Loop)
						{
							_anim.ClearQueue();
							_anim.Queue(anim, KAnim.PlayMode.Loop);
						}
					}
					else if (hasPre && preDuration > 0f && timelineElapsed >= preDuration)
					{
						_anim.Play(anim, KAnim.PlayMode.Loop);
						if (animDuration > 0f)
							_anim.SetElapsedTime((timelineElapsed - preDuration) % animDuration);
					}
					else if (hasPre)
					{
						_anim.Play(preAnim);
						_anim.Queue(anim, KAnim.PlayMode.Loop);
						if (timelineElapsed > 0f)
							_anim.SetElapsedTime(preDuration > 0f
								? Mathf.Min(timelineElapsed, preDuration - 0.001f)
								: timelineElapsed);
					}
					else
					{
						_anim.Play(anim, KAnim.PlayMode.Loop);
						if (animDuration > 0f && timelineElapsed > 0f)
							_anim.SetElapsedTime(timelineElapsed % animDuration);
					}
				}
				else if (preAnim.IsValid)
				{
					if (preDuration > 0f && timelineElapsed >= preDuration)
					{
						_anim.Play(anim);
						float animElapsed = timelineElapsed - preDuration;
						if (animDuration > 0f)
							animElapsed = Mathf.Min(animElapsed, animDuration - 0.001f);
						if (animElapsed > 0f)
							_anim.SetElapsedTime(animElapsed);
					}
					else
					{
						_anim.Play(preAnim);
						_anim.Queue(anim);
						if (timelineElapsed > 0f)
							_anim.SetElapsedTime(preDuration > 0f
								? Mathf.Min(timelineElapsed, preDuration - 0.001f)
								: timelineElapsed);
					}
				}
				else
				{
					_anim.Play(anim);
					float animElapsed = timelineElapsed;
					if (animDuration > 0f)
						animElapsed = Mathf.Clamp(animElapsed, 0f, animDuration - 0.001f);
					if (animElapsed > 0f)
						_anim.SetElapsedTime(animElapsed);
				}
			}
			finally
			{
				NavigatorAnimationOwnership.EndLocalNavigationAnimation();
			}
		}

		private void ApplyIdleAnimation(in NavigatorStateData state)
		{
			if (_anim == null || _navigator == null || _navigator.NavGrid == null)
				return;
			if (Time.unscaledTime - _lastExternalAnimationTime < ExternalAnimationGraceSeconds)
				return;
			var idle = _navigator.NavGrid.GetIdleAnim((NavType)state.NavType);
			if (!idle.IsValid)
				return;

			NavigatorAnimationOwnership.BeginLocalNavigationAnimation();
			try
			{
				_anim.PlaySpeedMultiplier = 1f;
				if (_anim.currentAnim != idle || _anim.PlayMode != KAnim.PlayMode.Loop)
					_anim.Play(idle, KAnim.PlayMode.Loop);
			}
			finally
			{
				NavigatorAnimationOwnership.EndLocalNavigationAnimation();
			}
		}

		private void ApplyPosition(Vector3 position)
		{
			if ((_navigator.transform.position - position).sqrMagnitude <= 0.000001f)
				return;
			_navigator.transform.SetPosition(position);
		}

		private void UpdateClock(long hostTimestamp)
		{
			long localNow = NowHostMs();
			if (hostTimestamp <= 0)
				return;
			double measuredOffset = localNow - hostTimestamp;
			if (!_hasClockOffset || Math.Abs(measuredOffset - _clockOffsetMs) > 1000.0)
			{
				_clockOffsetMs = (float)measuredOffset;
				_jitterEstimateMs = 0f;
				_hasClockOffset = true;
			}
			else
			{
				double delta = measuredOffset - _clockOffsetMs;
				if (delta < 0.0)
				{
					_clockOffsetMs += (float)(delta * 0.25);
				}
				else
				{
					_clockOffsetMs += (float)(delta * 0.002);
					_jitterEstimateMs = Mathf.Min(100f, _jitterEstimateMs + ((float)delta - _jitterEstimateMs) * 0.15f);
				}
				_jitterEstimateMs *= 0.995f;
			}
			_lastHostTimestamp = hostTimestamp;
		}

		private long EstimatedHostNowMs()
		{
			long localNow = NowHostMs();
			if (!_hasClockOffset)
				return localNow;
			int buffer = PlaybackBufferBaseMs + Mathf.RoundToInt(_jitterEstimateMs);
			return (long)(localNow - _clockOffsetMs) - buffer;
		}

		private static long NowHostMs()
		{
			return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
		}

		private void ResetClientState()
		{
			_hasAuthoritativeState = false;
			_authoritativeState = default;
			_lastRevision = -1;
			_pendingPacketTimestamp = 0;
			_localState = NavigatorSyncStateKind.Stopped;
			_localHasTransition = false;
			_localLooping = false;
			_localX = 0;
			_localY = 0;
			_localSpeed = 0f;
			_localTransitionStart = default;
			_localTransitionTarget = default;
			_localElapsedSeconds = 0f;
			_localPreAnimHash = 0;
			_localAnimHash = 0;
			_previousPreAnimHash = 0;
			_previousAnimHash = 0;
			_localAnimSpeed = 1f;
			_localSceneLayer = 0;
			_appliedNavType = byte.MaxValue;
			_lastExternalAnimationTime = -10f;
			_stoppedTargetPosition = default;
			_hasStoppedTarget = false;
			_hasHostAnchor = false;
			_hostAnchorPosition = default;
			_hostAnchorHostMs = 0;
			_localCatchUpBoost = 1f;
			_catchUpActive = false;
			_positionCorrectionOffset = Vector3.zero;
			_reportedEarlyArrival = false;
			_clockOffsetMs = 0f;
			_jitterEstimateMs = 0f;
			_hasClockOffset = false;
			_lastHostTimestamp = 0;
			_requestStateTimer = 0f;
			_requestStateAttempts = 0;
		}
	}
}
