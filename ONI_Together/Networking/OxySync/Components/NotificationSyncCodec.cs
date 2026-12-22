using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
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

	internal static class NotificationSyncCodec
	{
		private const byte CurrentVersion = 1;
		internal const int MaxEntries = 256;
		private const int MaxBlobBytes = 4 * 1024 * 1024;

		public static byte[] Encode(List<NotificationRecord> records)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			writer.Write(CurrentVersion);

			var list = records ?? new List<NotificationRecord>();
			int count = Math.Min(list.Count, MaxEntries);
			writer.Write(count);

			for (int i = 0; i < count; i++)
			{
				var record = list[i] ?? new NotificationRecord();
				WriteRecord(writer, record);
			}

			return stream.ToArray();
		}

		public static bool TryDecode(byte[] data, out List<NotificationRecord> records)
		{
			records = null;
			if (data == null || data.Length == 0 || data.Length > MaxBlobBytes)
				return false;

			try
			{
				using var stream = new MemoryStream(data, false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);

				if (reader.ReadByte() != CurrentVersion)
					return false;

				int count = ReadCount(reader);
				if (count < 0)
					return false;

				var result = new List<NotificationRecord>(count);
				for (int i = 0; i < count; i++)
				{
					if (!TryReadRecord(reader, out var record))
						return false;
					result.Add(record);
				}

				records = result;
				return true;
			}
			catch (Exception)
			{
				records = null;
				return false;
			}
		}

		private static void WriteRecord(BinaryWriter writer, NotificationRecord record)
		{
			writer.Write(record.Id);
			writer.Write((byte)record.Kind);
			writer.Write((byte)record.Type);
			writer.Write(record.Title ?? string.Empty);
			writer.Write(record.Tooltip ?? string.Empty);
			writer.Write(record.NotifierName ?? string.Empty);
			writer.Write(record.CustomNotificationId ?? string.Empty);

			writer.Write(record.ShowDismissButton);
			writer.Write(record.ClearOnClick);
			writer.Write(record.VolumeAttenuation);
			writer.Write(record.PlaySound);

			writer.Write(record.HasClickFocus);
			writer.Write(record.ClickFocusNetId);
			writer.Write(record.ClickFocusWorldId);
			writer.Write(record.ClickFocusPosition.x);
			writer.Write(record.ClickFocusPosition.y);
			writer.Write(record.ClickFocusPosition.z);
			writer.Write(record.NotifierNetId);

			writer.Write((byte)record.ClickKind);
			writer.Write(record.ClickArg ?? string.Empty);
			writer.Write(record.ClickIntArg);

			if (record.Kind == SyncedNotificationKind.ManagementMenu)
			{
				writer.Write((byte)record.Valence);
				writer.Write(record.TargetMenu);
				writer.Write(record.HighlightTargetNetId);
			}
			else if (record.Kind == SyncedNotificationKind.Message)
			{
				writer.Write((byte)record.MessageKind);
				writer.Write(record.MessageBody ?? string.Empty);
				writer.Write(record.MessageTooltip ?? string.Empty);
				writer.Write(record.MessageSound ?? string.Empty);
				writer.Write((byte)record.MessageType);
				writer.Write(record.MessageShowDialog);
				writer.Write(record.MessagePlaySound);
				writer.Write(record.MessageShowDismissButton);

				if (record.MessageKind == SyncedMessageKind.Tutorial)
				{
					writer.Write(record.TutorialMessageId);
					writer.Write(record.VideoClipId ?? string.Empty);
					writer.Write(record.VideoOverlayName ?? string.Empty);
					writer.Write(record.VideoTitleText ?? string.Empty);
					writer.Write(record.TutorialIcon ?? string.Empty);
				}
			}
		}

		private static bool TryReadRecord(BinaryReader reader, out NotificationRecord record)
		{
			record = null;

			var result = new NotificationRecord
			{
				Id = reader.ReadUInt32(),
				Kind = (SyncedNotificationKind)reader.ReadByte(),
				Type = (NotificationType)reader.ReadByte(),
				Title = reader.ReadString(),
				Tooltip = reader.ReadString(),
				NotifierName = reader.ReadString(),
				CustomNotificationId = reader.ReadString(),
				ShowDismissButton = reader.ReadBoolean(),
				ClearOnClick = reader.ReadBoolean(),
				VolumeAttenuation = reader.ReadBoolean(),
				PlaySound = reader.ReadBoolean(),
				HasClickFocus = reader.ReadBoolean(),
				ClickFocusNetId = reader.ReadInt32(),
				ClickFocusWorldId = reader.ReadInt32(),
			};

			float x = reader.ReadSingle();
			float y = reader.ReadSingle();
			float z = reader.ReadSingle();
			result.ClickFocusPosition = new Vector3(x, y, z);
			result.NotifierNetId = reader.ReadInt32();

			result.ClickKind = (SyncedNotificationClickKind)reader.ReadByte();
			result.ClickArg = reader.ReadString();
			result.ClickIntArg = reader.ReadInt32();

			if (!Enum.IsDefined(typeof(SyncedNotificationKind), result.Kind)
				|| !Enum.IsDefined(typeof(NotificationType), result.Type)
				|| !Enum.IsDefined(typeof(SyncedNotificationClickKind), result.ClickKind))
				return false;

			if (result.Kind == SyncedNotificationKind.ManagementMenu)
			{
				result.Valence = (NotificationValence)reader.ReadByte();
				result.TargetMenu = reader.ReadInt32();
				result.HighlightTargetNetId = reader.ReadInt32();
				if (!Enum.IsDefined(typeof(NotificationValence), result.Valence))
					return false;
			}
			else if (result.Kind == SyncedNotificationKind.Message)
			{
				result.MessageKind = (SyncedMessageKind)reader.ReadByte();
				if (!Enum.IsDefined(typeof(SyncedMessageKind), result.MessageKind))
					return false;

				result.MessageBody = reader.ReadString();
				result.MessageTooltip = reader.ReadString();
				result.MessageSound = reader.ReadString();
				result.MessageType = (NotificationType)reader.ReadByte();
				if (!Enum.IsDefined(typeof(NotificationType), result.MessageType))
					return false;

				result.MessageShowDialog = reader.ReadBoolean();
				result.MessagePlaySound = reader.ReadBoolean();
				result.MessageShowDismissButton = reader.ReadBoolean();

				if (result.MessageKind == SyncedMessageKind.Tutorial)
				{
					result.TutorialMessageId = reader.ReadInt32();
					result.VideoClipId = reader.ReadString();
					result.VideoOverlayName = reader.ReadString();
					result.VideoTitleText = reader.ReadString();
					result.TutorialIcon = reader.ReadString();
				}
			}

			record = result;
			return true;
		}

		private static int ReadCount(BinaryReader reader)
		{
			int count = reader.ReadInt32();
			if (count < 0 || count > MaxEntries)
				return -1;
			return count;
		}
	}
}
