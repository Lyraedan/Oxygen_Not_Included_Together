using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.Events
{
	[HarmonyPatch(typeof(NotificationScreen), nameof(NotificationScreen.OnPrefabInit))]
	public static class NotificationSyncerAttachPatch
	{
		public static void Postfix(NotificationScreen __instance)
		{
			using var _ = Profiler.Scope();

			if (__instance == null)
				return;
			if (!__instance.TryGetComponent<NotificationSyncer>(out var existingSyncer) || existingSyncer == null)
				__instance.gameObject.AddComponent<NotificationSyncer>();
		}
	}

	[HarmonyPatch(typeof(NotificationScreen), nameof(NotificationScreen.AddNotification))]
	public static class NotificationScreenAddPatch
	{
		public static bool Prefix(Notification notification)
		{
			using var _ = Profiler.Scope();

			return NotificationSyncer.AllowClientLocalAdd(notification);
		}

		public static void Postfix()
		{
			using var _ = Profiler.Scope();

			NotificationSyncer.NotifyHostScreenChanged();
		}
	}

	[HarmonyPatch(typeof(NotificationScreen), nameof(NotificationScreen.RemoveNotification))]
	public static class NotificationScreenRemovePatch
	{
		public static void Prefix(Notification notification)
		{
			using var _ = Profiler.Scope();

			NotificationSyncer.NotifyHostNotificationRemoved(notification);
		}
	}

	[HarmonyPatch(typeof(Notifier), nameof(Notifier.Add))]
	public static class NotifierAddPatch
	{
		public static bool Prefix(Notification notification)
		{
			using var _ = Profiler.Scope();

			return NotificationSyncer.AllowClientLocalAdd(notification);
		}
	}

	[HarmonyPatch(typeof(NotificationManager), nameof(NotificationManager.AddNotification))]
	public static class NotificationManagerAddPatch
	{
		public static bool Prefix(Notification notification)
		{
			using var _ = Profiler.Scope();

			return NotificationSyncer.AllowClientLocalAdd(notification);
		}
	}

	[HarmonyPatch(typeof(NotificationManager), nameof(NotificationManager.RemoveNotification))]
	public static class NotificationManagerRemovePatch
	{
		public static bool Prefix(Notification notification)
		{
			using var _ = Profiler.Scope();

			return NotificationSyncer.AllowClientRemove(notification);
		}
	}

	[HarmonyPatch(typeof(Notification), nameof(Notification.Clear))]
	public static class NotificationClearPatch
	{
		public static bool Prefix(Notification __instance)
		{
			using var _ = Profiler.Scope();

			return NotificationSyncer.AllowClientClear(__instance);
		}
	}

	[HarmonyPatch(typeof(NotificationScreen), nameof(NotificationScreen.ShowMessage))]
	public static class NotificationShowMessageGuardPatch
	{
		public static bool Prefix(MessageNotification mn)
		{
			using var _ = Profiler.Scope();

			return mn != null && mn.message != null;
		}
	}

	[HarmonyPatch(typeof(NotificationScreen), nameof(NotificationScreen.OnClickNextMessage))]
	public static class NotificationNextMessagePatch
	{
		public static bool Prefix(NotificationScreen __instance)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.IsClient)
				return true;
			if (__instance == null)
				return false;

			var next = NotificationSyncer.FindNextMessageNotification(__instance.notifications);
			if (next == null)
				return false;

			__instance.ShowMessage(next);
			return false;
		}
	}

	[HarmonyPatch(typeof(MessageDialogFrame), nameof(MessageDialogFrame.OnMessagesChanged))]
	public static class MessageDialogFrameMessagesChangedPatch
	{
		public static void Postfix(MessageDialogFrame __instance)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.IsClient || __instance == null)
				return;

			NotificationMessageDialogPatch.RefreshFrame(__instance);
		}
	}

	public static class NotificationMessageDialogPatch
	{
		internal static void RefreshOpenDialog()
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.IsClient || NotificationScreen.Instance == null)
				return;

			RefreshFrame(NotificationScreen.Instance.messageDialog);
		}

		internal static void RefreshFrame(MessageDialogFrame frame)
		{
			if (frame == null)
				return;

			var nextButton = frame.nextMessageButton;
			if (nextButton == null)
				return;

			bool hasNext = NotificationSyncer.FindNextMessageNotification(
				NotificationScreen.Instance?.notifications,
				frame.Message) != null;
			nextButton.gameObject.SetActive(hasNext);
		}
	}
}
