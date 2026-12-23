using System;
using System.Collections.Generic;
using System.Reflection;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Codecs.Notifications;
using ONI_Together.Networking.OxySync.Components;
using Shared.OxySync.Attributes;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class NotificationSyncTests
	{
		[UnitTest(name: "Notification sync codec round-trips all kinds", category: "OxySync")]
		public static UnitTestResult CodecRoundTrip()
		{
			var plain = new NotificationRecord
			{
				Id = 1,
				Kind = SyncedNotificationKind.Plain,
				Type = NotificationType.DuplicantThreatening,
				Title = "Suffocating",
				Tooltip = "These Duplicants cannot breathe:\n• Dupe",
				NotifierName = "• Dupe",
				ShowDismissButton = true,
				ClearOnClick = true,
				VolumeAttenuation = false,
				PlaySound = true,
				HasClickFocus = true,
				ClickFocusNetId = 4242,
				NotifierNetId = 4242,
				ClickKind = SyncedNotificationClickKind.None,
			};

			var management = new NotificationRecord
			{
				Id = 2,
				Kind = SyncedNotificationKind.ManagementMenu,
				Type = NotificationType.Good,
				Title = "Skill Point Available",
				Tooltip = "Tooltip",
				Valence = NotificationValence.Good,
				TargetMenu = (int)global::Action.ManageSkills,
				HighlightTargetNetId = 77,
				ClickKind = SyncedNotificationClickKind.OpenSkills,
			};

			var message = new NotificationRecord
			{
				Id = 3,
				Kind = SyncedNotificationKind.Message,
				Type = NotificationType.Messages,
				Title = "Tutorial",
				Tooltip = "Learn how to dig",
				MessageKind = SyncedMessageKind.Tutorial,
				MessageBody = "Dig stuff",
				MessageTooltip = "Learn how to dig",
				MessageSound = "AI_Notification_ResearchComplete",
				MessageType = NotificationType.Messages,
				MessageShowDialog = false,
				MessagePlaySound = false,
				MessageShowDismissButton = false,
				TutorialMessageId = (int)Tutorial.TutorialMessages.TM_Digging,
				VideoClipId = "tutorials\\Digging",
				VideoOverlayName = "Tute_Digging",
				VideoTitleText = "Digging",
				TutorialIcon = "icon_action_dig",
			};

			byte[] blob = NotificationListCodec.Instance.Encode(new List<NotificationRecord> { plain, management, message });
			if (!NotificationListCodec.Instance.TryDecode(blob, out var decoded) || decoded.Count != 3)
				return UnitTestResult.Fail("Failed to decode notification snapshot");

			var p = decoded[0];
			if (p.Id != plain.Id || p.Type != plain.Type || p.Title != plain.Title || p.Tooltip != plain.Tooltip
				|| !p.ShowDismissButton || !p.ClearOnClick || p.VolumeAttenuation || !p.PlaySound
				|| !p.HasClickFocus || p.ClickFocusNetId != plain.ClickFocusNetId || p.NotifierNetId != plain.NotifierNetId)
				return UnitTestResult.Fail("Plain notification fields changed during roundtrip");

			var m = decoded[1];
			if (m.Kind != SyncedNotificationKind.ManagementMenu || m.Valence != management.Valence
				|| m.TargetMenu != management.TargetMenu || m.HighlightTargetNetId != management.HighlightTargetNetId
				|| m.ClickKind != SyncedNotificationClickKind.OpenSkills)
				return UnitTestResult.Fail("Management menu notification fields changed during roundtrip");

			var msg = decoded[2];
			if (msg.Kind != SyncedNotificationKind.Message || msg.MessageKind != SyncedMessageKind.Tutorial
				|| msg.MessageBody != message.MessageBody || msg.MessageTooltip != message.MessageTooltip
				|| msg.MessageShowDialog || msg.MessagePlaySound || msg.MessageShowDismissButton
				|| msg.TutorialMessageId != message.TutorialMessageId || msg.VideoClipId != message.VideoClipId
				|| msg.VideoOverlayName != message.VideoOverlayName || msg.VideoTitleText != message.VideoTitleText
				|| msg.TutorialIcon != message.TutorialIcon)
				return UnitTestResult.Fail("Message notification fields changed during roundtrip");

			return UnitTestResult.Pass("Notification codec roundtrips all notification kinds");
		}

		[UnitTest(name: "Notification sync codec rejects malformed blobs", category: "OxySync")]
		public static UnitTestResult CodecRejectsMalformed()
		{
			if (NotificationListCodec.Instance.TryDecode(null, out _))
				return UnitTestResult.Fail("Null blob should be rejected");
			if (NotificationListCodec.Instance.TryDecode(Array.Empty<byte>(), out _))
				return UnitTestResult.Fail("Empty blob should be rejected");
			if (NotificationListCodec.Instance.TryDecode(new byte[] { 99 }, out _))
				return UnitTestResult.Fail("Unknown version should be rejected");

			byte[] valid = NotificationListCodec.Instance.Encode(new List<NotificationRecord> { new NotificationRecord { Id = 1, Title = "A", Tooltip = "B" } });
			byte[] truncated = new byte[valid.Length - 1];
			Array.Copy(valid, truncated, truncated.Length);
			if (NotificationListCodec.Instance.TryDecode(truncated, out _))
				return UnitTestResult.Fail("Truncated blob should be rejected");

			// Version 1 followed by an absurd entry count.
			if (NotificationListCodec.Instance.TryDecode(new byte[] { 1, 255, 255, 255, 127 }, out _))
				return UnitTestResult.Fail("Oversized entry count should be rejected");

			return UnitTestResult.Pass("Malformed notification blobs are rejected");
		}

		[UnitTest(name: "Notification sync uses UI priority commands and SyncVar", category: "OxySync")]
		public static UnitTestResult UsesPrioritySendModes()
		{
			const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
			var blobField = typeof(NotificationSyncer).GetField("_notificationsBlob", flags);
			if (blobField == null)
				return UnitTestResult.Fail("NotificationSyncer SyncVar field missing");

			var attr = blobField.GetCustomAttribute<SyncVarAttribute>();
			if (attr == null || attr.SendMode != (int)PacketSendMode.ReliableImmediatePriority)
				return UnitTestResult.Fail("Notification snapshot SyncVar is not ReliableImmediatePriority");

			foreach (string methodName in new[] { "CmdRequestSnapshot", "CmdNotificationClicked" })
			{
				var method = typeof(NotificationSyncer).GetMethod(methodName, flags);
				var command = method?.GetCustomAttribute<CommandAttribute>();
				if (command == null || command.SendMode != (int)PacketSendMode.ReliableImmediatePriority)
					return UnitTestResult.Fail(methodName + " is not ReliableImmediatePriority");
			}

			return UnitTestResult.Pass("Notification sync traffic uses the priority lane");
		}

		[UnitTest(name: "Notification suppression only applies to active clients", category: "OxySync")]
		public static UnitTestResult ClientSuppressionGate()
		{
			bool oldInSession = MultiplayerSession.InActiveSession;
			bool oldIsHost = MultiplayerSession.IsHost;
			try
			{
				MultiplayerSession.InActiveSession = false;
				MultiplayerSession.IsHost = false;
				if (!NotificationSyncer.AllowClientLocalAdd(null))
					return UnitTestResult.Fail("Local notification should be allowed outside a session");

				MultiplayerSession.InActiveSession = true;
				MultiplayerSession.IsHost = true;
				if (!NotificationSyncer.AllowClientLocalAdd(null))
					return UnitTestResult.Fail("Host should be allowed to add notifications");

				MultiplayerSession.IsHost = false;
				if (NotificationSyncer.AllowClientLocalAdd(null))
					return UnitTestResult.Fail("Client should not add local gameplay notifications");

				return UnitTestResult.Pass("Notification client gate matches host/single-player behavior");
			}
			finally
			{
				MultiplayerSession.InActiveSession = oldInSession;
				MultiplayerSession.IsHost = oldIsHost;
			}
		}

		[UnitTest(name: "SyncedMessage exposes synced dialog fields", category: "OxySync")]
		public static UnitTestResult SyncedMessageFields()
		{
			var record = new NotificationRecord
			{
				Kind = SyncedNotificationKind.Message,
				Title = "Daily Report",
				MessageBody = "Body",
				MessageTooltip = "Tooltip",
				MessageSound = "Sound",
				MessageType = NotificationType.MessageImportant,
				MessageShowDialog = false,
				MessagePlaySound = false,
				MessageShowDismissButton = false,
			};
			var message = new SyncedMessage(record);
			if (message.GetTitle() != record.Title
				|| message.GetMessageBody() != record.MessageBody
				|| message.GetTooltip() != record.MessageTooltip
				|| message.GetSound() != record.MessageSound
				|| message.GetMessageType() != record.MessageType
				|| message.ShowDialog() != record.MessageShowDialog
				|| message.PlayNotificationSound() != record.MessagePlaySound
				|| message.ShowDismissButton() != record.MessageShowDismissButton)
				return UnitTestResult.Fail("SyncedMessage did not expose synced message fields");

			return UnitTestResult.Pass("SyncedMessage fields match synced payload");
		}

		[UnitTest(name: "Notification next-message selection skips invalid entries", category: "OxySync")]
		public static UnitTestResult NextMessageSelection()
		{
			if (NotificationSyncer.FindNextMessageNotification(null) != null)
				return UnitTestResult.Fail("Null notification list produced a next message");

			var invalid = new Notification("Invalid", NotificationType.Messages);
			var plainList = new List<Notification> { invalid };
			if (NotificationSyncer.FindNextMessageNotification(plainList) != null)
				return UnitTestResult.Fail("Plain Messages notification was treated as a MessageNotification");

			var firstMessage = MakeSyncedMessage("First");
			var secondMessage = MakeSyncedMessage("Second");
			var firstNotification = new MessageNotification(firstMessage);
			var secondNotification = new MessageNotification(secondMessage);
			var list = new List<Notification> { invalid, firstNotification, secondNotification };

			if (!ReferenceEquals(NotificationSyncer.FindNextMessageNotification(list), firstNotification))
				return UnitTestResult.Fail("Valid MessageNotification was not selected");
			if (!ReferenceEquals(NotificationSyncer.FindNextMessageNotification(list, firstMessage), secondNotification))
				return UnitTestResult.Fail("Current message was not excluded from next-message selection");
			if (NotificationSyncer.FindNextMessageNotification(list, secondMessage) == null)
				return UnitTestResult.Fail("Earlier message was not found when excluding second");

			return UnitTestResult.Pass("Next-message selection skips invalid entries and excludes the current message");
		}

		private static SyncedMessage MakeSyncedMessage(string title)
		{
			return new SyncedMessage(new NotificationRecord
			{
				Kind = SyncedNotificationKind.Message,
				Title = title,
				MessageBody = title,
				MessageTooltip = title,
				MessageType = NotificationType.Messages,
				MessageShowDialog = true,
				MessagePlaySound = true,
				MessageShowDismissButton = true,
			});
		}
	}
}
