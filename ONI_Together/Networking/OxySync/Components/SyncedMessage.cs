using System;
using ONI_Together.Networking.OxySync.Codecs.Notifications;

namespace ONI_Together.Networking.OxySync.Components
{
	internal sealed class SyncedMessage : Message
	{
		public NotificationRecord Record { get; private set; }

		public SyncedMessage(NotificationRecord record)
		{
			Record = record;
		}

		public void Update(NotificationRecord record)
		{
			Record = record;
		}

		public override string GetTitle()
		{
			return Record?.Title ?? string.Empty;
		}

		public override string GetSound()
		{
			return Record?.MessageSound ?? string.Empty;
		}

		public override string GetMessageBody()
		{
			return Record?.MessageBody ?? string.Empty;
		}

		public override string GetTooltip()
		{
			return Record?.MessageTooltip ?? string.Empty;
		}

		public override bool ShowDialog()
		{
			return Record == null || Record.MessageShowDialog;
		}

		public override bool PlayNotificationSound()
		{
			return Record == null || Record.MessagePlaySound;
		}

		public override bool ShowDismissButton()
		{
			return Record == null || Record.MessageShowDismissButton;
		}

		public override NotificationType GetMessageType()
		{
			return Record?.MessageType ?? NotificationType.Messages;
		}

		public override bool IsValid()
		{
			return true;
		}

		public override void OnClick()
		{
			try
			{
				NotificationSyncer.HandleSyncedMessageClick(Record);
			}
			catch (Exception)
			{
			}
		}
	}
}
