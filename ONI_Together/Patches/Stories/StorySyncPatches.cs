using System.Collections;
using Database;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.OxySync.StateMachines;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.Stories
{
	/// <summary>
	/// Host-authoritative story trait sync glue (decompilation: StoryManager,
	/// StoryInstance, StoryTraitStateMachine\T, FocusTargetSequence,
	/// EventInfoScreen). On clients the vanilla popup/focus/unlock side effects
	/// are suppressed and replicated by StorySyncer instead; on the host,
	/// remote-bridge execution (client-initiated commands) suppresses the
	/// host-side screens the client already shows as a local replica.
	/// </summary>
	internal static class StorySyncPatches
	{
		private static bool IsClientInSession => MultiplayerSession.InActiveSession && MultiplayerSession.IsClient;

		// --- StorySyncer attach (mirrors ResearchPatch) ---

		[HarmonyPatch(typeof(StoryManager), nameof(StoryManager.OnPrefabInit))]
		internal static class StoryManager_Attach_Patch
		{
			public static void Postfix(StoryManager __instance)
			{
				using var _ = Profiler.Scope();

				if (__instance == null)
					return;
				if (!__instance.TryGetComponent<StorySyncer>(out var existingSyncer) || existingSyncer == null)
					__instance.gameObject.AddComponent<StorySyncer>();
			}
		}

		// --- StoryManager popups / completion ---

		[HarmonyPatch(typeof(StoryManager), nameof(StoryManager.DisplayPopup))]
		internal static class StoryManager_DisplayPopup_Patch
		{
			public static bool Prefix(ref StoryInstance __result)
			{
				using var _ = Profiler.Scope();

				if (!IsClientInSession)
					return true;

				// Client popups are rebuilt as replicas by StorySyncer from the
				// synced snapshot; the host notification is mirrored separately
				// by NotificationSyncer.
				__result = null;
				return false;
			}

			public static void Postfix(Story story, StoryManager.PopupInfo info, StoryInstance __result)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.IsHost || story == null)
					return;

				if (__result != null && __result.Notification != null)
					__result.Notification.customNotificationID = StorySyncer.MakeStoryTag(story.Id, (int)info.PopupType);
				StorySyncer.MarkDirty();
			}
		}

		[HarmonyPatch(typeof(StoryManager), nameof(StoryManager.CompleteStoryEvent), new[] { typeof(Story), typeof(Vector3) })]
		internal static class StoryManager_CompleteStoryEventPosition_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				// Keepsake spawn, COMPLETE state and the <id>_STORY_COMPLETE unlock
				// are host-only; the snapshot and building reconciliation carry
				// them to clients.
				return !IsClientInSession;
			}

			public static void Postfix()
			{
				using var _ = Profiler.Scope();

				if (MultiplayerSession.IsHost)
					StorySyncer.MarkDirty();
			}
		}

		[HarmonyPatch(typeof(StoryManager), nameof(StoryManager.CompleteStoryEvent), new[] { typeof(Story), typeof(MonoBehaviour), typeof(FocusTargetSequence.Data) })]
		internal static class StoryManager_CompleteStoryEventSequence_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				// Focus/cinematic sequences are host UI; clients are driven by
				// commands + snapshots (see bridge handling below).
				return !IsClientInSession;
			}

			public static void Postfix()
			{
				using var _ = Profiler.Scope();

				if (MultiplayerSession.IsHost)
					StorySyncer.MarkDirty();
			}
		}

		[HarmonyPatch(typeof(StoryManager), nameof(StoryManager.DiscoverStoryEvent))]
		internal static class StoryManager_DiscoverStoryEvent_Patch
		{
			public static void Postfix()
			{
				using var _ = Profiler.Scope();

				if (MultiplayerSession.IsHost)
					StorySyncer.MarkDirty();
			}
		}

		[HarmonyPatch(typeof(StoryManager), nameof(StoryManager.BeginStoryEvent))]
		internal static class StoryManager_BeginStoryEvent_Patch
		{
			public static void Postfix()
			{
				using var _ = Profiler.Scope();

				if (MultiplayerSession.IsHost)
					StorySyncer.MarkDirty();
			}
		}

		// --- Remote bridge: suppress host-side screens for client-initiated flows ---

		[HarmonyPatch(typeof(FocusTargetSequence), nameof(FocusTargetSequence.Start))]
		internal static class FocusTargetSequence_Start_Patch
		{
			public static bool Prefix(MonoBehaviour coroutineRunner, FocusTargetSequence.Data sequenceData)
			{
				using var _ = Profiler.Scope();

				if (!StorySyncer.IsBridgeActive)
					return !IsClientInSession;

				// The requesting client already shows the popup. The host still has to
				// mark it as displayed, or the closing lore never unlocks.
				sequenceData.PopupData?.showCallback?.Invoke();
				if (sequenceData.CanCompleteCB == null)
					sequenceData.CompleteCB?.Invoke();
				else
					FocusTargetSequence.sequenceCoroutine = coroutineRunner.StartCoroutine(CompleteWhenReady(sequenceData));
				return false;
			}

			// CanCompleteCB also drives the door answer in LonelyMinionHouse, so it has
			// to be polled like in FocusTargetSequence.RunSequence.
			private static IEnumerator CompleteWhenReady(FocusTargetSequence.Data sequenceData)
			{
				do
					yield return null;
				while (!sequenceData.CanCompleteCB());

				FocusTargetSequence.sequenceCoroutine = null;
				sequenceData.CompleteCB?.Invoke();
			}
		}

		[HarmonyPatch(typeof(EventInfoScreen), nameof(EventInfoScreen.ShowPopup))]
		internal static class EventInfoScreen_ShowPopup_Patch
		{
			public static bool Prefix(EventInfoData eventInfoData, ref EventInfoScreen __result)
			{
				using var _ = Profiler.Scope();

				if (StorySyncer.IsBridgeActive)
				{
					// Fire showCallback so StoryInstance marks the popup displayed
					// on the host, but do not open the modal on the host screen.
					eventInfoData?.showCallback?.Invoke();
					__result = null;
					return false;
				}

				if (IsClientInSession && !StorySyncer.IsShowingReplica)
				{
					__result = null;
					return false;
				}

				return true;
			}
		}

		[HarmonyPatch(typeof(ManagementMenu), nameof(ManagementMenu.OpenCodexToEntry))]
		internal static class ManagementMenu_OpenCodexToEntry_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				return !StorySyncer.IsBridgeActive;
			}
		}

		// --- Client building-select routing ---

		[HarmonyPatch(typeof(FossilHuntInitializer.Instance), nameof(FossilHuntInitializer.Instance.OnObjectSelect))]
		internal static class FossilHunt_OnObjectSelect_Patch
		{
			public static bool Prefix(FossilHuntInitializer.Instance __instance, object clicked)
			{
				using var _ = Profiler.Scope();

				if (!IsClientInSession)
					return true;

				if (((Boxed<bool>)clicked).value)
					StorySyncer.HandleStorySelect("FossilHunt", __instance.def.IsMainDigsite);
				return false;
			}
		}

		[HarmonyPatch(typeof(LonelyMinionHouse.Instance), nameof(LonelyMinionHouse.Instance.OnObjectSelect))]
		internal static class LonelyMinionHouse_OnObjectSelect_Patch
		{
			public static bool Prefix(LonelyMinionHouse.Instance __instance, object clicked)
			{
				using var _ = Profiler.Scope();

				if (!IsClientInSession)
					return true;

				if (((Boxed<bool>)clicked).value)
					StorySyncer.HandleStorySelect("LonelyMinion");
				return false;
			}
		}

		[HarmonyPatch(typeof(MegaBrainTank), nameof(MegaBrainTank.OnBuildingSelect))]
		internal static class MegaBrainTank_OnBuildingSelect_Patch
		{
			public static bool Prefix(MegaBrainTank __instance, object obj)
			{
				using var _ = Profiler.Scope();

				if (!IsClientInSession)
					return true;

				if (((Boxed<bool>)obj).value)
					StorySyncer.HandleMegaBrainSelect(__instance);
				return false;
			}
		}

		[HarmonyPatch(typeof(GravitasCreatureManipulator.Instance), nameof(GravitasCreatureManipulator.Instance.OnBuildingSelect))]
		internal static class Gravitas_OnBuildingSelect_Patch
		{
			public static bool Prefix(GravitasCreatureManipulator.Instance __instance, object obj)
			{
				using var _ = Profiler.Scope();

				if (!IsClientInSession)
					return true;

				if (((Boxed<bool>)obj).value)
					StorySyncer.HandleGravitasSelect(__instance);
				return false;
			}
		}

		[HarmonyPatch(typeof(HijackedHeadquarters.Instance), nameof(HijackedHeadquarters.Instance.OnBuildingSelect))]
		internal static class Hijacked_OnBuildingSelect_Patch
		{
			public static bool Prefix(HijackedHeadquarters.Instance __instance, object obj)
			{
				using var _ = Profiler.Scope();

				if (!IsClientInSession)
					return true;

				if (((Boxed<bool>)obj).value)
					StorySyncer.HandleHijackedSelect(__instance);
				return false;
			}
		}

		// --- MegaBrainTank completion is host-only (replica via notification click) ---

		[HarmonyPatch(typeof(MegaBrainTank.StatesInstance), nameof(MegaBrainTank.StatesInstance.CompleteEvent))]
		internal static class MegaBrain_CompleteEvent_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				return !IsClientInSession;
			}
		}

		[HarmonyPatch(typeof(MegaBrainTank.StatesInstance), nameof(MegaBrainTank.StatesInstance.ShowEventCompleteUI))]
		internal static class MegaBrain_ShowEventCompleteUI_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				if (!IsClientInSession)
					return true;

				StorySyncer.HandleClientNotificationTag(StorySyncer.MakeTraitTag("MegaBrain"));
				return false;
			}
		}

		// --- GravitasCreatureManipulator client-side simulation side effects ---

		[HarmonyPatch(typeof(GravitasCreatureManipulator.Instance), nameof(GravitasCreatureManipulator.Instance.Scan))]
		internal static class Gravitas_Scan_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				return !IsClientInSession;
			}
		}

		[HarmonyPatch(typeof(GravitasCreatureManipulator.Instance), nameof(GravitasCreatureManipulator.Instance.StoreCreature))]
		internal static class Gravitas_StoreCreature_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				return !IsClientInSession;
			}
		}

		[HarmonyPatch(typeof(GravitasCreatureManipulator.Instance), nameof(GravitasCreatureManipulator.Instance.DropCritter))]
		internal static class Gravitas_DropCritter_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				return !IsClientInSession;
			}
		}

		[HarmonyPatch(typeof(GravitasCreatureManipulator.Instance), nameof(GravitasCreatureManipulator.Instance.ShowIntroNotification))]
		internal static class Gravitas_ShowIntroNotification_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				if (!IsClientInSession)
					return true;

				StorySyncer.ShowTraitIntroReplica("Gravitas");
				return false;
			}
		}

		[HarmonyPatch(typeof(GravitasCreatureManipulator.Instance), nameof(GravitasCreatureManipulator.Instance.UnlockMorphMode))]
		internal static class Gravitas_UnlockMorphMode_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				if (!IsClientInSession)
					return true;

				StorySyncer.HandleClientNotificationTag(StorySyncer.MakeTraitTag("Gravitas"));
				return false;
			}
		}

		[HarmonyPatch(typeof(GravitasCreatureManipulator.Instance), nameof(GravitasCreatureManipulator.Instance.TryShowCompletedNotification))]
		internal static class Gravitas_TryShowCompletedNotification_Patch
		{
			public static void Postfix(GravitasCreatureManipulator.Instance __instance)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.IsHost || __instance == null)
					return;
				if (__instance.m_endNotification != null)
					__instance.m_endNotification.customNotificationID = StorySyncer.MakeTraitTag("Gravitas");
			}
		}

		[HarmonyPatch(typeof(GravitasCreatureManipulator.Instance), nameof(GravitasCreatureManipulator.Instance.ShowCritterScannedNotification))]
		internal static class Gravitas_ShowCritterScannedNotification_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				// Host notification is mirrored by NotificationSyncer; the species
				// lore unlock arrives silently via the StorySyncer snapshot.
				return !IsClientInSession;
			}
		}

		[HarmonyPatch(typeof(GravitasCreatureManipulator.Instance), nameof(GravitasCreatureManipulator.Instance.ShowLoreUnlockedPopup))]
		internal static class Gravitas_ShowLoreUnlockedPopup_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				return !StorySyncer.IsBridgeActive;
			}
		}

		// --- HijackedHeadquarters client actions are forwarded to the host ---

		[HarmonyPatch(typeof(HijackedHeadquarters.Instance), nameof(HijackedHeadquarters.Instance.Intercept))]
		internal static class Hijacked_Intercept_Patch
		{
			public static bool Prefix(HijackedHeadquarters.Instance __instance)
			{
				using var _ = Profiler.Scope();

				if (!IsClientInSession)
					return true;

				HijackedHeadquartersStateSyncer.SendInterceptRequest(__instance.gameObject);
				return false;
			}
		}

		[HarmonyPatch(typeof(HijackedHeadquarters.Instance), nameof(HijackedHeadquarters.Instance.ShowIntroNotification))]
		internal static class Hijacked_ShowIntroNotification_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				if (!IsClientInSession)
					return true;

				StorySyncer.ShowTraitIntroReplica("Hijacked");
				return false;
			}
		}

		[HarmonyPatch(typeof(HijackedHeadquarters.Instance), nameof(HijackedHeadquarters.Instance.CompleteStory))]
		internal static class Hijacked_CompleteStory_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				if (!IsClientInSession)
					return true;

				StorySyncer.HandleClientNotificationTag(StorySyncer.MakeTraitTag("Hijacked"));
				return false;
			}
		}

		[HarmonyPatch(typeof(HijackedHeadquarters.Instance), nameof(HijackedHeadquarters.Instance.ShowCompletedNotification))]
		internal static class Hijacked_ShowCompletedNotification_Patch
		{
			public static bool Prefix() => !IsClientInSession;

			public static void Postfix(HijackedHeadquarters.Instance __instance)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.IsHost || __instance == null)
					return;
				if (__instance.m_endNotification != null)
					__instance.m_endNotification.customNotificationID = StorySyncer.MakeTraitTag("Hijacked");
			}
		}

		[HarmonyPatch(typeof(PrinterceptorScreen), nameof(PrinterceptorScreen.SetTarget))]
		internal static class PrinterceptorScreen_SetTarget_Patch
		{
			public static void Postfix(PrinterceptorScreen __instance, HijackedHeadquarters.Instance target)
			{
				using var _ = Profiler.Scope();

				if (!IsClientInSession)
					return;

				__instance.printButton.ClearOnClick();
				__instance.printButton.onClick += () =>
				{
					HijackedHeadquartersStateSyncer.SendPrintRequest(target.gameObject, __instance.selectedEntityTag.Name);
					__instance.Show(false);
				};
			}
		}

		// The print state also runs on clients, where the selection belongs to
		// whoever used the screen last. Let the animation finish and nothing else.
		[HarmonyPatch(typeof(HijackedHeadquarters.Instance), nameof(HijackedHeadquarters.Instance.CanAffordSelectedEntity))]
		internal static class Hijacked_CanAffordSelectedEntity_Patch
		{
			public static bool Prefix(ref bool __result)
			{
				using var _ = Profiler.Scope();

				if (!IsClientInSession)
					return true;

				__result = true;
				return false;
			}
		}

		[HarmonyPatch(typeof(HijackedHeadquarters.Instance), nameof(HijackedHeadquarters.Instance.ConsumeDatabanksForSelectedEntity))]
		internal static class Hijacked_ConsumeDatabanks_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				return !IsClientInSession;
			}
		}

		[HarmonyPatch(typeof(HijackedHeadquarters.Instance), nameof(HijackedHeadquarters.Instance.PrintSelectedEntity))]
		internal static class Hijacked_PrintSelectedEntity_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				return !IsClientInSession;
			}
		}

		// --- MegaBrainTank completion notification tagging + syncer attach ---

		[HarmonyPatch(typeof(MegaBrainTank.StatesInstance), nameof(MegaBrainTank.StatesInstance.CompleteEvent))]
		internal static class MegaBrain_CompleteEvent_Tag_Patch
		{
			public static void Postfix(MegaBrainTank.StatesInstance __instance)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.IsHost || __instance == null)
					return;
				if (__instance.eventComplete != null)
					__instance.eventComplete.customNotificationID = StorySyncer.MakeTraitTag("MegaBrain");
			}
		}

		[HarmonyPatch(typeof(MegaBrainTank), nameof(MegaBrainTank.OnSpawn))]
		internal static class MegaBrainTank_Attach_Patch
		{
			public static void Postfix(MegaBrainTank __instance)
			{
				using var _ = Profiler.Scope();

				if (__instance == null)
					return;

				__instance.gameObject.AddOrGet<NetworkIdentity>().RegisterIdentity();
				__instance.gameObject.AddOrGet<MegaBrainTankStateSyncer>();
			}
		}

		// --- LonelyMinionHouse: knock notification tagging, host-only conversion ---

		[HarmonyPatch(typeof(LonelyMinionHouse.Instance), nameof(LonelyMinionHouse.Instance.OnWorkStateChanged))]
		internal static class LonelyMinionHouse_OnWorkStateChanged_Patch
		{
			public static void Postfix(LonelyMinionHouse.Instance __instance)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.IsHost || __instance == null)
					return;
				if (__instance.knockNotification != null)
					__instance.knockNotification.customNotificationID = StorySyncer.MakeTraitTag("LonelyKnock");
			}
		}

		[HarmonyPatch(typeof(LonelyMinionHouse.Instance), nameof(LonelyMinionHouse.Instance.CompleteEvent))]
		internal static class LonelyMinionHouse_CompleteEvent_Patch
		{
			public static bool Prefix(LonelyMinionHouse.Instance __instance)
			{
				using var _ = Profiler.Scope();

				// A synced state can enter StoryComplete again after the house already
				// became storage. Converting it twice adds a second FilteredStorage.
				return !IsClientInSession || __instance.lonelyMinion != null || __instance.storageFilter == null;
			}
		}

		// --- Buttons on story buildings ---

		[HarmonyPatch(typeof(MorbRoverMaker.Instance), nameof(MorbRoverMaker.Instance.OnSidescreenButtonPressed))]
		internal static class MorbRoverMaker_OnSidescreenButtonPressed_Patch
		{
			public static bool Prefix(MorbRoverMaker.Instance __instance)
			{
				using var _ = Profiler.Scope();

				if (!IsClientInSession || !__instance.gameObject.TryGetComponent<MorbRoverMakerStateSyncer>(out var syncer))
					return true;

				syncer.RequestButtonPress();
				return false;
			}
		}

		[HarmonyPatch(typeof(MajorFossilDigSite.Instance), nameof(MajorFossilDigSite.Instance.OnExcavateButtonPressed))]
		internal static class MajorFossilDigSite_OnExcavateButtonPressed_Patch
		{
			public static bool Prefix(MajorFossilDigSite.Instance __instance) => !FossilDigSiteSyncer.TryRequestToggle(__instance.gameObject);
		}

		[HarmonyPatch(typeof(MinorFossilDigSite.Instance), nameof(MinorFossilDigSite.Instance.OnExcavateButtonPressed))]
		internal static class MinorFossilDigSite_OnExcavateButtonPressed_Patch
		{
			public static bool Prefix(MinorFossilDigSite.Instance __instance) => !FossilDigSiteSyncer.TryRequestToggle(__instance.gameObject);
		}

		[HarmonyPatch(typeof(Activatable), nameof(Activatable.OnSidescreenButtonPressed))]
		internal static class Activatable_OnSidescreenButtonPressed_Patch
		{
			public static bool Prefix(Activatable __instance) => !ActivatableSyncer.TryRequestToggle(__instance);
		}

		[HarmonyPatch(typeof(Activatable), nameof(Activatable.OnSpawn))]
		internal static class Activatable_OnSpawn_Patch
		{
			public static void Postfix(Activatable __instance)
			{
				using var _ = Profiler.Scope();

				__instance.gameObject.AddOrGet<NetworkIdentity>().RegisterIdentity();
				__instance.gameObject.AddOrGet<ActivatableSyncer>();
			}
		}

		// --- FossilHunt local notification dialogs are host-only ---

		[HarmonyPatch(typeof(FossilHuntInitializer.Instance), nameof(FossilHuntInitializer.Instance.ShowObjectiveCompletedNotification))]
		internal static class FossilHunt_ShowObjectiveCompletedNotification_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				return !IsClientInSession;
			}
		}

		[HarmonyPatch(typeof(FossilHuntInitializer.Instance), nameof(FossilHuntInitializer.Instance.ShowFirstFossilExcavatedNotification))]
		internal static class FossilHunt_ShowFirstFossilExcavatedNotification_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				return !IsClientInSession;
			}
		}

		[HarmonyPatch(typeof(FossilHuntInitializer.Instance), nameof(FossilHuntInitializer.Instance.ShowLoreUnlockedPopup))]
		internal static class FossilHunt_ShowLoreUnlockedPopup_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				return !IsClientInSession && !StorySyncer.IsBridgeActive;
			}
		}

		[HarmonyPatch(typeof(FossilHuntInitializer.Instance), nameof(FossilHuntInitializer.Instance.ShowQuestUnlockedPopup))]
		internal static class FossilHunt_ShowQuestUnlockedPopup_Patch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();

				return !IsClientInSession && !StorySyncer.IsBridgeActive;
			}
		}

		// --- Quest progress and codex notifications are host-authoritative ---

		[HarmonyPatch(typeof(QuestInstance), nameof(QuestInstance.TrackProgress))]
		internal static class QuestInstance_TrackProgress_Patch
		{
			public static bool Prefix(ref bool dataSatisfies, ref bool itemIsRedundant, ref int __result)
			{
				using var _ = Profiler.Scope();

				if (!IsClientInSession)
					return true;

				// Quest criteria arrive via the StorySyncer snapshot instead.
				dataSatisfies = false;
				itemIsRedundant = false;
				__result = -1;
				return false;
			}
		}

		[HarmonyPatch(typeof(Unlocks), nameof(Unlocks.Unlock))]
		internal static class Unlocks_Unlock_Patch
		{
			public static void Prefix(ref bool shouldTryShowCodexNotification)
			{
				using var _ = Profiler.Scope();

				// Codex notifications are mirrored from the host by
				// NotificationSyncer; never duplicate them locally on clients.
				// (Does not affect singleplayer or host behaviour.)
				if (MultiplayerSession.IsClient)
					shouldTryShowCodexNotification = false;
			}
		}
	}
}
