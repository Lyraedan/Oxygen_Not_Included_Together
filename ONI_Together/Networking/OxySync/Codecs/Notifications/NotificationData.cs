using UnityEngine;

namespace ONI_Together.Networking.OxySync.Codecs.Notifications
{
	internal enum SyncedNotificationKind : byte
	{
		Plain = 0,
		ManagementMenu = 1,
		Message = 2,
	}

	internal enum SyncedNotificationClickKind : byte
	{
		None = 0,
		OpenPlanCategory = 1,
		ZoomOxygenGenerator = 2,
		ZoomUnrefrigeratedFood = 3,
		OpenSkills = 4,
		OpenReports = 5,
		HostCallback = 6,
	}

	internal enum SyncedMessageKind : byte
	{
		Generic = 0,
		Tutorial = 1,
	}

	internal sealed class NotificationRecord
	{
		public uint Id;
		public SyncedNotificationKind Kind = SyncedNotificationKind.Plain;
		public NotificationType Type = NotificationType.Neutral;
		public string Title = string.Empty;
		public string Tooltip = string.Empty;
		public string NotifierName = string.Empty;
		public string CustomNotificationId = string.Empty;

		public bool ShowDismissButton;
		public bool ClearOnClick;
		public bool VolumeAttenuation = true;
		public bool PlaySound = true;

		public bool HasClickFocus;
		public int ClickFocusNetId;
		public int ClickFocusWorldId = -1;
		public Vector3 ClickFocusPosition;
		public int NotifierNetId;

		public SyncedNotificationClickKind ClickKind = SyncedNotificationClickKind.None;
		public string ClickArg = string.Empty;
		public int ClickIntArg;

		public NotificationValence Valence = NotificationValence.Good;
		public int TargetMenu;
		public int HighlightTargetNetId;

		public SyncedMessageKind MessageKind = SyncedMessageKind.Generic;
		public string MessageBody = string.Empty;
		public string MessageTooltip = string.Empty;
		public string MessageSound = string.Empty;
		public NotificationType MessageType = NotificationType.Messages;
		public bool MessageShowDialog = true;
		public bool MessagePlaySound = true;
		public bool MessageShowDismissButton = true;
		public int TutorialMessageId;
		public string VideoClipId = string.Empty;
		public string VideoOverlayName = string.Empty;
		public string VideoTitleText = string.Empty;
		public string TutorialIcon = string.Empty;
	}
}
