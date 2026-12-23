using System;
using System.Collections.Generic;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Codecs.Notifications;
using ONI_Together.Patches.Events;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using STRINGS;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class NotificationSyncer : NetworkBehaviour
	{
		private const float TooltipRefreshInterval = 1f;
		private const float HeartbeatInterval = 2f;
		private const float ClientRequestRetryInterval = 2f;
		private const string LogPrefix = "[NotificationSyncer] ";

		private static readonly int NotificationsBlobHash = nameof(_notificationsBlob).GetHashCode();

		private sealed class ClientEntry
		{
			public uint Id;
			public NotificationRecord Record;
			public Notification Notification;
			public SyncedMessage SyncedMessage;
		}

		public static NotificationSyncer Instance { get; private set; }

		[SyncVar(Hook = nameof(OnNotificationsChanged), SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
		private byte[] _notificationsBlob = Array.Empty<byte>();

		private bool _dirty = true;
		private float _tooltipTimer;
		private float _heartbeatTimer;
		private PlayerJoinReconciler _joinReconciler;

		private uint _nextId = unchecked((uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
		private readonly Dictionary<Notification, uint> _hostIds = new Dictionary<Notification, uint>();
		private readonly Dictionary<uint, Notification> _hostNotifications = new Dictionary<uint, Notification>();
		private byte[] _lastPublishedBlob = Array.Empty<byte>();

		private readonly Dictionary<uint, ClientEntry> _clientEntries = new Dictionary<uint, ClientEntry>();
		private readonly Dictionary<Notification, uint> _clientIds = new Dictionary<Notification, uint>();
		private readonly HashSet<Notification> _approvedClientNotifications = new HashSet<Notification>();
		private readonly HashSet<uint> _locallyDismissedIds = new HashSet<uint>();
		private bool _applying;
		private bool _hasReceivedSnapshot;
		private bool _wasClientInSession;
		private float _requestRetryTimer;
		private byte[] _pendingClientBlob;

		public static bool AllowClientLocalAdd(Notification notification)
		{
			if (!MultiplayerSession.IsClient)
				return true;

			var instance = Instance;
			if (instance == null)
				return false;
			if (instance._applying)
				return true;
			return notification != null && instance._approvedClientNotifications.Contains(notification);
		}

		public static bool AllowClientRemove(Notification notification)
		{
			var instance = Instance;
			if (!MultiplayerSession.IsClient || instance == null)
				return true;
			if (instance._applying)
				return true;
			if (notification == null || !instance._clientIds.ContainsKey(notification))
				return true;

			instance.LocalDismiss(notification);
			return false;
		}

		public static bool AllowClientClear(Notification notification)
		{
			var instance = Instance;
			if (!MultiplayerSession.IsClient || instance == null)
				return true;
			if (instance._applying)
				return true;
			if (notification == null || !instance._clientIds.ContainsKey(notification))
				return true;

			instance.LocalDismiss(notification);
			return false;
		}

		public static void NotifyHostScreenChanged()
		{
			if (MultiplayerSession.IsHost && Instance != null)
				Instance._dirty = true;
		}

		public static void NotifyHostNotificationRemoved(Notification notification)
		{
			if (!MultiplayerSession.IsHost || Instance == null)
				return;

			Instance._dirty = true;
			if (notification == null)
				return;
			if (Instance._hostIds.TryGetValue(notification, out uint id))
			{
				Instance._hostIds.Remove(notification);
				Instance._hostNotifications.Remove(id);
			}
		}

		internal static MessageNotification FindNextMessageNotification(IList<Notification> notifications, Message exclude = null)
		{
			if (notifications == null)
				return null;

			for (int i = 0; i < notifications.Count; i++)
			{
				var notification = notifications[i];
				if (notification == null || notification.Type != NotificationType.Messages)
					continue;
				if (!(notification is MessageNotification messageNotification) || messageNotification.message == null)
					continue;
				if (exclude != null && ReferenceEquals(messageNotification.message, exclude))
					continue;
				return messageNotification;
			}

			return null;
		}

		internal static void HandleSyncedMessageClick(NotificationRecord record)
		{
			if (record == null)
				return;

			switch (record.ClickKind)
			{
				case SyncedNotificationClickKind.OpenPlanCategory:
					PlanScreen.Instance?.OpenCategoryByName(record.ClickArg);
					break;
				case SyncedNotificationClickKind.ZoomOxygenGenerator:
					Tutorial.Instance?.ZoomToNextOxygenGenerator();
					break;
				case SyncedNotificationClickKind.ZoomUnrefrigeratedFood:
					Tutorial.Instance?.ZoomToNextUnrefrigeratedFood();
					break;
				case SyncedNotificationClickKind.OpenSkills:
					OpenSkills(record);
					break;
				case SyncedNotificationClickKind.OpenReports:
					ManagementMenu.Instance?.OpenReports(record.ClickIntArg);
					break;
				case SyncedNotificationClickKind.HostCallback:
					Instance?.SendHostNotificationClick(record.Id);
					break;
			}
		}

		private static void OpenSkills(NotificationRecord record)
		{
			var minion = ResolveClientMinion(record.HighlightTargetNetId);
			if (minion != null)
				ManagementMenu.Instance?.OpenSkills(minion);
		}

		public override void OnSpawn()
		{
			using var _ = Profiler.Scope();

			NetId = nameof(NotificationScreen).GetHashCode();
			InterestGroup = -1;
			base.OnSpawn();

			Instance = this;
			SyncInterval = 0.05f;
			_dirty = true;
			_tooltipTimer = 0f;
			_heartbeatTimer = 0f;
		}

		public override void OnCleanUp()
		{
			using var _ = Profiler.Scope();

			if (Instance == this)
				Instance = null;

			_hostIds.Clear();
			_hostNotifications.Clear();
			_lastPublishedBlob = Array.Empty<byte>();
			_clientEntries.Clear();
			_clientIds.Clear();
			_approvedClientNotifications.Clear();
			_locallyDismissedIds.Clear();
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
			_tooltipTimer += dt;
			_heartbeatTimer += dt;

			if (_tooltipTimer >= TooltipRefreshInterval)
			{
				_tooltipTimer = 0f;
				_dirty = true;
			}

			if (_dirty && NotificationScreen.Instance != null)
			{
				_dirty = false;
				ScanAndPublish();
			}

			if (_heartbeatTimer < HeartbeatInterval)
				return;

			_heartbeatTimer = 0f;
			if (!inSession)
				return;

			bool joined = _joinReconciler.Poll();
			if (joined && NotificationScreen.Instance != null)
				ScanAndPublish();

			MarkSyncVarAsDirty(NotificationsBlobHash);
		}

		private void UpdateClient()
		{
			float dt = Time.unscaledDeltaTime;

			if (!_wasClientInSession)
				EnsureClientSessionStarted();

			if (!_hasReceivedSnapshot)
			{
				_requestRetryTimer += dt;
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
			byte[] pending = _pendingClientBlob;
			ResetClientState();
			_pendingClientBlob = pending;
			ClearUntrackedClientNotifications();
		}

		private void ExitClientSession()
		{
			bool previous = _applying;
			_applying = true;
			try
			{
				var ids = new List<uint>(_clientEntries.Keys);
				for (int i = 0; i < ids.Count; i++)
				{
					if (_clientEntries.TryGetValue(ids[i], out var entry) && entry?.Notification != null)
					{
						try
						{
							if (NotificationManager.Instance != null)
								NotificationManager.Instance.RemoveNotification(entry.Notification);
							else
								NotificationScreen.Instance?.RemoveNotification(entry.Notification);
						}
						catch (Exception)
						{
						}
					}
				}
			}
			finally
			{
				_applying = previous;
			}

			ResetClientState();
			_wasClientInSession = false;
		}

		private void ResetClientState()
		{
			_hasReceivedSnapshot = false;
			_requestRetryTimer = ClientRequestRetryInterval;
			_pendingClientBlob = null;
			_locallyDismissedIds.Clear();
			_clientEntries.Clear();
			_clientIds.Clear();
			_approvedClientNotifications.Clear();
		}

		private void ClearUntrackedClientNotifications()
		{
			if (NotificationManager.Instance == null && NotificationScreen.Instance == null)
				return;

			var toRemove = new HashSet<Notification>();
			if (NotificationManager.Instance != null)
			{
				if (NotificationManager.Instance.pendingNotifications != null)
				{
					for (int i = 0; i < NotificationManager.Instance.pendingNotifications.Count; i++)
						if (NotificationManager.Instance.pendingNotifications[i] != null)
							toRemove.Add(NotificationManager.Instance.pendingNotifications[i]);
				}
				if (NotificationManager.Instance.notifications != null)
				{
					for (int i = 0; i < NotificationManager.Instance.notifications.Count; i++)
						if (NotificationManager.Instance.notifications[i] != null)
							toRemove.Add(NotificationManager.Instance.notifications[i]);
				}
			}
			if (NotificationScreen.Instance != null)
			{
				if (NotificationScreen.Instance.pendingNotifications != null)
				{
					for (int i = 0; i < NotificationScreen.Instance.pendingNotifications.Count; i++)
						if (NotificationScreen.Instance.pendingNotifications[i] != null)
							toRemove.Add(NotificationScreen.Instance.pendingNotifications[i]);
				}
				if (NotificationScreen.Instance.notifications != null)
				{
					for (int i = 0; i < NotificationScreen.Instance.notifications.Count; i++)
						if (NotificationScreen.Instance.notifications[i] != null)
							toRemove.Add(NotificationScreen.Instance.notifications[i]);
				}
			}

			bool previous = _applying;
			_applying = true;
			try
			{
				foreach (var notification in toRemove)
				{
					if (NotificationManager.Instance != null)
						NotificationManager.Instance.RemoveNotification(notification);
					else
						NotificationScreen.Instance?.RemoveNotification(notification);
				}
			}
			catch (Exception ex)
			{
				DebugConsole.LogError(LogPrefix + "Failed clearing client notifications: " + ex);
			}
			finally
			{
				_applying = previous;
			}
		}

		private bool IsClientReady()
		{
			return MultiplayerSession.IsClient
				&& NotificationScreen.Instance != null
				&& NotificationManager.Instance != null
				&& inSession;
		}

		private void OnNotificationsChanged(byte[] oldValue, byte[] newValue)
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

		private void ApplyClientSnapshot(byte[] blob)
		{
			if (!NotificationListCodec.Instance.TryDecode(blob, out var records) || records == null)
			{
				DebugConsole.LogWarning(LogPrefix + "Ignoring malformed notification snapshot.");
				return;
			}

			var incoming = new Dictionary<uint, NotificationRecord>(records.Count);
			for (int i = 0; i < records.Count; i++)
			{
				var record = records[i];
				if (record != null)
					incoming[record.Id] = record;
			}

			_locallyDismissedIds.RemoveWhere(id => !incoming.ContainsKey(id));

			var existingIds = new List<uint>(_clientEntries.Keys);
			for (int i = 0; i < existingIds.Count; i++)
			{
				uint id = existingIds[i];
				if (!incoming.ContainsKey(id) || _locallyDismissedIds.Contains(id))
					RemoveClientEntry(id);
			}

			bool initialSnapshot = !_hasReceivedSnapshot;
			foreach (var record in incoming.Values)
			{
				if (_locallyDismissedIds.Contains(record.Id))
					continue;

				if (_clientEntries.TryGetValue(record.Id, out var entry))
				{
					if (NeedsRebuild(entry.Record, record))
					{
						RemoveClientEntry(record.Id);
						CreateClientEntry(record, suppressSound: true);
					}
					else
					{
						UpdateClientEntry(entry, record);
					}
					continue;
				}

				CreateClientEntry(record, suppressSound: initialSnapshot);
			}

			_hasReceivedSnapshot = true;
			NotificationMessageDialogPatch.RefreshOpenDialog();
		}

		private static bool NeedsRebuild(NotificationRecord oldRecord, NotificationRecord newRecord)
		{
			if (oldRecord == null || newRecord == null)
				return true;
			if (oldRecord.Kind != newRecord.Kind
				|| oldRecord.Type != newRecord.Type
				|| oldRecord.Title != newRecord.Title
				|| oldRecord.CustomNotificationId != newRecord.CustomNotificationId
				|| oldRecord.ShowDismissButton != newRecord.ShowDismissButton
				|| oldRecord.ClearOnClick != newRecord.ClearOnClick
				|| oldRecord.VolumeAttenuation != newRecord.VolumeAttenuation
				|| oldRecord.HasClickFocus != newRecord.HasClickFocus
				|| oldRecord.ClickFocusNetId != newRecord.ClickFocusNetId
				|| oldRecord.NotifierNetId != newRecord.NotifierNetId
				|| oldRecord.ClickKind != newRecord.ClickKind
				|| oldRecord.ClickArg != newRecord.ClickArg
				|| oldRecord.ClickIntArg != newRecord.ClickIntArg)
				return true;

			if (oldRecord.Kind == SyncedNotificationKind.ManagementMenu)
			{
				if (oldRecord.Valence != newRecord.Valence
					|| oldRecord.TargetMenu != newRecord.TargetMenu
					|| oldRecord.HighlightTargetNetId != newRecord.HighlightTargetNetId)
					return true;
			}
			else if (oldRecord.Kind == SyncedNotificationKind.Message)
			{
				if (oldRecord.MessageKind != newRecord.MessageKind
					|| oldRecord.MessageBody != newRecord.MessageBody
					|| oldRecord.MessageTooltip != newRecord.MessageTooltip
					|| oldRecord.MessageSound != newRecord.MessageSound
					|| oldRecord.MessageType != newRecord.MessageType
					|| oldRecord.MessageShowDialog != newRecord.MessageShowDialog
					|| oldRecord.MessagePlaySound != newRecord.MessagePlaySound
					|| oldRecord.MessageShowDismissButton != newRecord.MessageShowDismissButton
					|| oldRecord.TutorialMessageId != newRecord.TutorialMessageId
					|| oldRecord.VideoClipId != newRecord.VideoClipId
					|| oldRecord.VideoOverlayName != newRecord.VideoOverlayName
					|| oldRecord.VideoTitleText != newRecord.VideoTitleText
					|| oldRecord.TutorialIcon != newRecord.TutorialIcon)
					return true;
			}

			return false;
		}

		private void UpdateClientEntry(ClientEntry entry, NotificationRecord record)
		{
			entry.Record = record;
			if (entry.Notification != null)
				entry.Notification.playSound = record.PlaySound;
			entry.SyncedMessage?.Update(record);
		}

		private void CreateClientEntry(NotificationRecord record, bool suppressSound)
		{
			if (record == null || NotificationManager.Instance == null)
				return;

			var entry = new ClientEntry
			{
				Id = record.Id,
				Record = record,
			};

			Notification notification = null;
			switch (record.Kind)
			{
				case SyncedNotificationKind.ManagementMenu:
					notification = CreateManagementMenuNotification(entry);
					break;
				case SyncedNotificationKind.Message:
					notification = CreateMessageNotification(entry);
					break;
				default:
					notification = CreatePlainNotification(entry);
					break;
			}

			if (notification == null)
				return;

			entry.Notification = notification;
			notification.playSound = suppressSound ? false : record.PlaySound;
			notification.expires = false;
			notification.showDismissButton = record.ShowDismissButton;
			notification.clearOnClick = record.ClearOnClick;
			notification.customNotificationID = record.CustomNotificationId;
			notification.clickFocus = ResolveClientClickFocus(record);
			notification.Notifier = ResolveClientNotifier(record.NotifierNetId);

			_clientEntries[record.Id] = entry;
			_clientIds[notification] = record.Id;
			_approvedClientNotifications.Add(notification);

			bool previous = _applying;
			_applying = true;
			try
			{
				NotificationManager.Instance.AddNotification(notification);
			}
			catch (Exception ex)
			{
				DebugConsole.LogError(LogPrefix + "Failed adding synced notification: " + ex);
			}
			finally
			{
				_applying = previous;
			}
		}

		private Notification CreatePlainNotification(ClientEntry entry)
		{
			var record = entry.Record;
			Notification.ClickCallback callback = BuildClickCallback(record);
			var notification = new Notification(
				record.Title,
				record.Type,
				(list, data) => entry.Record?.Tooltip ?? string.Empty,
				null,
				false,
				0f,
				callback,
				null,
				null,
				record.VolumeAttenuation,
				record.ClearOnClick,
				record.ShowDismissButton);
			return notification;
		}

		private Notification CreateManagementMenuNotification(ClientEntry entry)
		{
			var record = entry.Record;
			Notification.ClickCallback callback = BuildClickCallback(record);
			string highlight = ResolveHighlightTarget(record);
			var notification = new ManagementMenuNotification(
				(global::Action)record.TargetMenu,
				record.Valence,
				highlight,
				record.Title,
				record.Type,
				(list, data) => entry.Record?.Tooltip ?? string.Empty,
				null,
				false,
				0f,
				callback,
				null,
				null,
				record.VolumeAttenuation);
			return notification;
		}

		private Notification CreateMessageNotification(ClientEntry entry)
		{
			var record = entry.Record;
			Message message;
			if (record.MessageKind == SyncedMessageKind.Tutorial)
			{
				message = new TutorialMessage(
					(Tutorial.TutorialMessages)record.TutorialMessageId,
					record.Title,
					record.MessageBody,
					record.MessageTooltip,
					EmptyToNull(record.VideoClipId),
					EmptyToNull(record.VideoOverlayName),
					EmptyToNull(record.VideoTitleText),
					record.TutorialIcon ?? string.Empty);
			}
			else
			{
				var syncedMessage = new SyncedMessage(record);
				entry.SyncedMessage = syncedMessage;
				message = syncedMessage;
			}

			var notification = new MessageNotification(message);
			notification.Type = record.Type;
			return notification;
		}

		private Notification.ClickCallback BuildClickCallback(NotificationRecord record)
		{
			if (record == null)
				return null;

			// Story trait popups are tagged by StorySyncPatches on the host; the
			// client shows a local replica and forwards the click as a command
			// instead of replaying the host callback blindly.
			if (StorySyncer.IsStoryNotificationTag(record.CustomNotificationId))
			{
				string storyTag = record.CustomNotificationId;
				return _ => StorySyncer.HandleClientNotificationTag(storyTag);
			}

			switch (record.ClickKind)
			{
				case SyncedNotificationClickKind.OpenPlanCategory:
					return _ => PlanScreen.Instance?.OpenCategoryByName(record.ClickArg);
				case SyncedNotificationClickKind.ZoomOxygenGenerator:
					return _ => Tutorial.Instance?.ZoomToNextOxygenGenerator();
				case SyncedNotificationClickKind.ZoomUnrefrigeratedFood:
					return _ => Tutorial.Instance?.ZoomToNextUnrefrigeratedFood();
				case SyncedNotificationClickKind.OpenSkills:
					return _ => OpenSkills(record);
				case SyncedNotificationClickKind.OpenReports:
					return _ => ManagementMenu.Instance?.OpenReports(record.ClickIntArg);
				case SyncedNotificationClickKind.HostCallback:
					return _ => Instance?.SendHostNotificationClick(record.Id);
			}

			return null;
		}

		private void SendHostNotificationClick(uint id)
		{
			if (MultiplayerSession.IsClient && inSession)
				CallCommand(nameof(CmdNotificationClicked), id);
		}

		private void LocalDismiss(Notification notification)
		{
			if (notification == null || !_clientIds.TryGetValue(notification, out uint id))
				return;

			_locallyDismissedIds.Add(id);
			RemoveClientEntry(id);
		}

		private void RemoveClientEntry(uint id)
		{
			if (!_clientEntries.TryGetValue(id, out var entry))
				return;

			_clientEntries.Remove(id);
			if (entry.Notification != null)
			{
				_clientIds.Remove(entry.Notification);
				_approvedClientNotifications.Remove(entry.Notification);
			}

			bool previous = _applying;
			_applying = true;
			try
			{
				if (NotificationManager.Instance != null)
					NotificationManager.Instance.RemoveNotification(entry.Notification);
				else
					NotificationScreen.Instance?.RemoveNotification(entry.Notification);
			}
			catch (Exception ex)
			{
				DebugConsole.LogError(LogPrefix + "Failed removing client notification: " + ex);
			}
			finally
			{
				_applying = previous;
			}
		}

		private static string ResolveHighlightTarget(NotificationRecord record)
		{
			if (record == null || record.TargetMenu != (int)global::Action.ManageSkills)
				return string.Empty;

			var minion = ResolveClientMinion(record.HighlightTargetNetId);
			if (minion == null)
				return string.Empty;

			try
			{
				var owner = minion.GetSoleOwner();
				if (owner != null && owner.gameObject != null)
					return owner.gameObject.GetInstanceID().ToString();
			}
			catch (Exception)
			{
			}
			return string.Empty;
		}

		private static MinionIdentity ResolveClientMinion(int netId)
		{
			if (netId == 0)
				return null;
			if (!NetworkIdentityRegistry.TryGet(netId, out var identity) || identity == null || identity.gameObject == null)
				return null;
			return identity.GetComponent<MinionIdentity>();
		}

		private static Transform ResolveClientClickFocus(NotificationRecord record)
		{
			if (record == null || !record.HasClickFocus || record.ClickFocusNetId == 0)
				return null;
			if (!NetworkIdentityRegistry.TryGet(record.ClickFocusNetId, out var identity) || identity == null || identity.gameObject == null)
				return null;
			return identity.transform;
		}

		private static Notifier ResolveClientNotifier(int netId)
		{
			if (netId == 0)
				return null;
			if (!NetworkIdentityRegistry.TryGet(netId, out var identity) || identity == null || identity.gameObject == null)
				return null;
			return identity.GetComponent<Notifier>();
		}

		private static string EmptyToNull(string value)
		{
			return string.IsNullOrEmpty(value) ? null : value;
		}

		private bool ScanAndPublish()
		{
			var screen = NotificationScreen.Instance;
			if (screen == null)
				return false;

			var visible = new List<Notification>();
			if (screen.notifications != null)
			{
				for (int i = 0; i < screen.notifications.Count; i++)
				{
					var notification = screen.notifications[i];
					if (notification != null)
						visible.Add(notification);
				}
			}

			var current = new HashSet<Notification>(visible);
			foreach (var notification in visible)
			{
				if (_hostIds.ContainsKey(notification))
					continue;
				uint id = _nextId++;
				_hostIds[notification] = id;
				_hostNotifications[id] = notification;
			}

			var staleIds = new List<uint>();
			foreach (var kvp in _hostNotifications)
			{
				if (kvp.Value == null || !current.Contains(kvp.Value))
					staleIds.Add(kvp.Key);
			}
			for (int i = 0; i < staleIds.Count; i++)
			{
				uint id = staleIds[i];
				if (_hostNotifications.TryGetValue(id, out var notification) && notification != null)
					_hostIds.Remove(notification);
				_hostNotifications.Remove(id);
			}

			var grouped = new Dictionary<string, List<Notification>>(StringComparer.Ordinal);
			for (int i = 0; i < visible.Count; i++)
			{
				var notification = visible[i];
				string title = notification.titleText ?? string.Empty;
				if (!grouped.TryGetValue(title, out var list))
				{
					list = new List<Notification>();
					grouped[title] = list;
				}
				list.Add(notification);
			}

			var records = new List<NotificationRecord>(visible.Count);
			for (int i = 0; i < visible.Count; i++)
			{
				var notification = visible[i];
				if (!_hostIds.TryGetValue(notification, out uint id))
					continue;
				try
				{
					records.Add(BuildHostRecord(notification, id, grouped));
				}
				catch (Exception ex)
				{
					DebugConsole.LogWarning(LogPrefix + "Failed capturing notification: " + ex.Message);
				}
			}

			records.Sort((a, b) => a.Id.CompareTo(b.Id));
			if (records.Count > NotificationListCodec.MaxEntries)
			{
				DebugConsole.LogWarning(LogPrefix + "Notification snapshot truncated to " + NotificationListCodec.MaxEntries + " entries.");
				records.RemoveRange(NotificationListCodec.MaxEntries, records.Count - NotificationListCodec.MaxEntries);
			}

			byte[] next = NotificationListCodec.Instance.Encode(records);
			if (!Utils.ByteArraysEqual(_lastPublishedBlob, next))
			{
				_lastPublishedBlob = next;
				_notificationsBlob = next;
			}
			return true;
		}

		private NotificationRecord BuildHostRecord(Notification notification, uint id, Dictionary<string, List<Notification>> grouped)
		{
			var record = new NotificationRecord
			{
				Id = id,
				Type = notification.Type,
				Title = notification.titleText ?? string.Empty,
				Tooltip = EvaluateTooltip(notification, grouped),
				NotifierName = notification.NotifierName ?? string.Empty,
				CustomNotificationId = notification.customNotificationID ?? string.Empty,
				ShowDismissButton = notification.showDismissButton,
				ClearOnClick = notification.clearOnClick,
				VolumeAttenuation = notification.volume_attenuation,
				PlaySound = notification.playSound,
			};

			if (notification.clickFocus != null)
			{
				record.HasClickFocus = true;
				record.ClickFocusNetId = ResolveNetId(notification.clickFocus.gameObject);
				if (record.ClickFocusNetId == 0)
				{
					record.ClickFocusWorldId = notification.clickFocus.gameObject.GetMyWorldId();
					record.ClickFocusPosition = notification.clickFocus.GetPosition();
				}
				else
				{
					record.ClickFocusWorldId = -1;
				}
			}

			if (notification.Notifier != null)
				record.NotifierNetId = ResolveNetId(notification.Notifier.gameObject);

			if (notification is ManagementMenuNotification managementNotification)
			{
				BuildManagementMenuRecord(record, managementNotification);
			}
			else if (notification is MessageNotification messageNotification)
			{
				BuildMessageRecord(record, messageNotification);
			}
			else
			{
				BuildPlainClickRecord(record, notification);
			}

			return record;
		}

		private void BuildManagementMenuRecord(NotificationRecord record, ManagementMenuNotification notification)
		{
			record.Kind = SyncedNotificationKind.ManagementMenu;
			record.Valence = notification.valence;
			record.TargetMenu = (int)notification.targetMenu;

			if (notification.targetMenu == global::Action.ManageSkills)
			{
				int minionNetId = 0;
				if (notification.tooltipData is MinionIdentity minion)
					minionNetId = ResolveNetId(minion.gameObject);
				record.HighlightTargetNetId = minionNetId;
				record.ClickKind = minionNetId != 0
					? SyncedNotificationClickKind.OpenSkills
					: (notification.customClickCallback != null ? SyncedNotificationClickKind.HostCallback : SyncedNotificationClickKind.None);
			}
			else if (notification.targetMenu == global::Action.ManageReport)
			{
				record.ClickKind = SyncedNotificationClickKind.OpenReports;
				record.ClickIntArg = ResolveReportDay(notification);
			}
			else
			{
				record.ClickKind = notification.customClickCallback != null
					? SyncedNotificationClickKind.HostCallback
					: SyncedNotificationClickKind.None;
			}
		}

		private void BuildMessageRecord(NotificationRecord record, MessageNotification notification)
		{
			record.Kind = SyncedNotificationKind.Message;
			var message = notification.message;
			if (message == null)
			{
				record.MessageKind = SyncedMessageKind.Generic;
				record.ClickKind = SyncedNotificationClickKind.None;
				return;
			}

			record.MessageBody = message.GetMessageBody() ?? string.Empty;
			record.MessageTooltip = message.GetTooltip() ?? string.Empty;
			record.MessageSound = message.GetSound() ?? string.Empty;
			record.MessageType = message.GetMessageType();
			record.MessageShowDialog = message.ShowDialog();
			record.MessagePlaySound = message.PlayNotificationSound();
			record.MessageShowDismissButton = message.ShowDismissButton();

			if (message is TutorialMessage tutorialMessage)
			{
				record.MessageKind = SyncedMessageKind.Tutorial;
				record.TutorialMessageId = (int)tutorialMessage.messageId;
				record.VideoClipId = tutorialMessage.videoClipId ?? string.Empty;
				record.VideoOverlayName = tutorialMessage.videoOverlayName ?? string.Empty;
				record.VideoTitleText = tutorialMessage.videoTitleText ?? string.Empty;
				record.TutorialIcon = tutorialMessage.icon ?? string.Empty;
				record.ClickKind = SyncedNotificationClickKind.None;
				return;
			}

			record.MessageKind = SyncedMessageKind.Generic;
			if (message is EODReportMessage reportMessage)
			{
				record.ClickKind = SyncedNotificationClickKind.OpenReports;
				record.ClickIntArg = reportMessage.day;
			}
			else if (message is AchievementEarnedMessage)
			{
				record.ClickKind = SyncedNotificationClickKind.HostCallback;
			}
			else if (message is DiscoveredSpaceMessage)
			{
				record.ClickKind = SyncedNotificationClickKind.HostCallback;
			}
			else
			{
				record.ClickKind = SyncedNotificationClickKind.None;
			}
		}

		private void BuildPlainClickRecord(NotificationRecord record, Notification notification)
		{
			string title = notification.titleText ?? string.Empty;
			if (MatchesTitle(title, MISC.NOTIFICATIONS.NEEDTOILET.NAME))
			{
				record.ClickKind = SyncedNotificationClickKind.OpenPlanCategory;
				record.ClickArg = "Plumbing";
				return;
			}
			if (MatchesTitle(title, MISC.NOTIFICATIONS.NEEDFOOD.NAME))
			{
				record.ClickKind = SyncedNotificationClickKind.OpenPlanCategory;
				record.ClickArg = "Food";
				return;
			}
			if (MatchesTitle(title, MISC.NOTIFICATIONS.HYGENE_NEEDED.NAME)
				|| MatchesTitle(title, MISC.NOTIFICATIONS.NO_MEDICAL_COTS.NAME))
			{
				record.ClickKind = SyncedNotificationClickKind.OpenPlanCategory;
				record.ClickArg = "Medicine";
				return;
			}
			if (MatchesTitle(title, MISC.NOTIFICATIONS.NO_OXYGEN_GENERATOR.NAME))
			{
				record.ClickKind = SyncedNotificationClickKind.OpenPlanCategory;
				record.ClickArg = "Oxygen";
				return;
			}
			if (MatchesTitle(title, MISC.NOTIFICATIONS.INSUFFICIENTOXYGENLASTCYCLE.NAME))
			{
				record.ClickKind = SyncedNotificationClickKind.ZoomOxygenGenerator;
				return;
			}
			if (MatchesTitle(title, MISC.NOTIFICATIONS.UNREFRIGERATEDFOOD.NAME))
			{
				record.ClickKind = SyncedNotificationClickKind.ZoomUnrefrigeratedFood;
				return;
			}
			if (MatchesTitle(title, global::STRINGS.UI.ENDOFDAYREPORT.TRAVELTIMEWARNING.WARNING_TITLE))
			{
				record.ClickKind = SyncedNotificationClickKind.OpenReports;
				record.ClickIntArg = GameClock.Instance != null ? GameClock.Instance.GetCycle() : 0;
				return;
			}

			record.ClickKind = notification.customClickCallback != null
				? SyncedNotificationClickKind.HostCallback
				: SyncedNotificationClickKind.None;
		}

		private static string EvaluateTooltip(Notification notification, Dictionary<string, List<Notification>> grouped)
		{
			if (notification == null)
				return string.Empty;

			if (notification.ToolTip == null)
				return notification.NotifierName ?? string.Empty;

			try
			{
				List<Notification> list = null;
				string title = notification.titleText ?? string.Empty;
				grouped?.TryGetValue(title, out list);
				if (list == null)
					list = new List<Notification> { notification };
				return notification.ToolTip(list, notification.tooltipData) ?? string.Empty;
			}
			catch (Exception)
			{
				return notification.NotifierName ?? string.Empty;
			}
		}

		private static int ResolveReportDay(Notification notification)
		{
			var manager = ReportManager.Instance;
			if (manager == null || manager.reports == null || notification == null)
				return 0;

			string title = notification.titleText ?? string.Empty;
			for (int i = manager.reports.Count - 1; i >= 0; i--)
			{
				var report = manager.reports[i];
				if (report == null)
					continue;
				try
				{
					string formatted = string.Format((string)global::STRINGS.UI.ENDOFDAYREPORT.NOTIFICATION_TITLE, report.day);
					if (string.Equals(formatted, title, StringComparison.Ordinal))
						return report.day;
				}
				catch (Exception)
				{
				}
			}
			return 0;
		}

		private static bool MatchesTitle(string title, LocString locString)
		{
			if (string.IsNullOrEmpty(title) || locString == null)
				return false;
			try
			{
				if (string.Equals(title, locString.text, StringComparison.Ordinal))
					return true;
				return string.Equals(title, locString.ToString(), StringComparison.Ordinal);
			}
			catch (Exception)
			{
				return false;
			}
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

			if (!isServer || NotificationScreen.Instance == null)
				return;

			ScanAndPublish();
			MarkSyncVarAsDirty(NotificationsBlobHash);
		}

		[Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
		private void CmdNotificationClicked(uint id)
		{
			using var _ = Profiler.Scope();

			if (!isServer)
				return;
			if (!_hostNotifications.TryGetValue(id, out var notification) || notification == null)
			{
				ScanAndPublish();
				if (!_hostNotifications.TryGetValue(id, out notification) || notification == null)
					return;
			}

			var callback = notification.customClickCallback;
			if (callback == null)
				return;

			// The click originated on a remote client: run the host callback
			// under StorySyncer's remote bridge so host-side screens (focus
			// sequences, popups, codex) are not opened on the host player's
			// screen for remote clicks.
			StorySyncer.PushBridge();
			try
			{
				callback(notification.customClickData);
			}
			catch (Exception ex)
			{
				DebugConsole.LogError(LogPrefix + "Host notification click callback failed: " + ex);
			}
			finally
			{
				StorySyncer.PopBridge();
			}
			_dirty = true;
		}
	}
}
