using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.Duplicant
{
	// Host-authoritative skill/hat actions. OxySync's MinionSkillSyncer replicates the
	// resulting MinionResume state back to every client.
	[HarmonyPatch(typeof(MinionResume), nameof(MinionResume.MasterSkill))]
	public static class MinionResume_MasterSkill_Patch
	{
		public static bool Prefix(MinionResume __instance, string skillId)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
				return true;

			if (EntityLifecycleSyncer.IsApplyingReconciliation)
				return true;

			if (!__instance.TryGetComponent(out MinionSkillSyncer syncer) || syncer == null)
			{
				DebugConsole.LogWarning("[MinionResumePatch] Minion has no MinionSkillSyncer; blocking client MasterSkill.");
				return false;
			}

			if (syncer.IsApplying)
				return true;

			syncer.RequestMasterSkill(skillId);
			return false;
		}

		public static void Postfix(MinionResume __instance)
		{
			MinionResumeSyncPatchHelpers.PublishHostState(__instance);
		}
	}

	[HarmonyPatch(typeof(MinionResume), nameof(MinionResume.AddExperience))]
	public static class MinionResume_AddExperience_Patch
	{
		public static bool Prefix(MinionResume __instance)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
				return true;

			if (__instance.TryGetComponent(out MinionSkillSyncer syncer) && syncer != null && syncer.IsApplying)
				return true;

			// Clients receive the host's TotalExperienceGained through MinionSkillSyncer.
			// Block local Sim200ms/StandardWorker experience drift.
			return false;
		}

		public static void Postfix(MinionResume __instance)
		{
			MinionResumeSyncPatchHelpers.PublishHostExperience(__instance, force: false);
		}
	}

	[HarmonyPatch(typeof(MinionResume), nameof(MinionResume.UnmasterSkill))]
	public static class MinionResume_UnmasterSkill_Patch
	{
		public static bool Prefix(MinionResume __instance, string skillId)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
				return true;

			if (EntityLifecycleSyncer.IsApplyingReconciliation)
				return true;

			if (!__instance.TryGetComponent(out MinionSkillSyncer syncer) || syncer == null)
			{
				DebugConsole.LogWarning("[MinionResumePatch] Minion has no MinionSkillSyncer; blocking client UnmasterSkill.");
				return false;
			}

			if (syncer.IsApplying)
				return true;

			syncer.RequestUnmasterSkill(skillId);
			return false;
		}

		public static void Postfix(MinionResume __instance)
		{
			MinionResumeSyncPatchHelpers.PublishHostState(__instance);
		}
	}

	[HarmonyPatch(typeof(MinionResume), nameof(MinionResume.GrantSkill))]
	public static class MinionResume_GrantSkill_Patch
	{
		public static bool Prefix(MinionResume __instance, string skillId)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
				return true;

			if (EntityLifecycleSyncer.IsApplyingReconciliation)
				return true;

			if (!__instance.TryGetComponent(out MinionSkillSyncer syncer) || syncer == null)
			{
				DebugConsole.LogWarning("[MinionResumePatch] Minion has no MinionSkillSyncer; blocking client GrantSkill.");
				return false;
			}

			if (syncer.IsApplying)
				return true;

			syncer.RequestGrantSkill(skillId);
			return false;
		}

		public static void Postfix(MinionResume __instance)
		{
			MinionResumeSyncPatchHelpers.PublishHostState(__instance);
		}
	}

	[HarmonyPatch(typeof(MinionResume), nameof(MinionResume.UngrantSkill))]
	public static class MinionResume_UngrantSkill_Patch
	{
		public static bool Prefix(MinionResume __instance, string skillId)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
				return true;

			if (EntityLifecycleSyncer.IsApplyingReconciliation)
				return true;

			if (!__instance.TryGetComponent(out MinionSkillSyncer syncer) || syncer == null)
			{
				DebugConsole.LogWarning("[MinionResumePatch] Minion has no MinionSkillSyncer; blocking client UngrantSkill.");
				return false;
			}

			if (syncer.IsApplying)
				return true;

			syncer.RequestUngrantSkill(skillId);
			return false;
		}

		public static void Postfix(MinionResume __instance)
		{
			MinionResumeSyncPatchHelpers.PublishHostState(__instance);
		}
	}

	[HarmonyPatch(typeof(MinionResume), nameof(MinionResume.SetAptitude))]
	public static class MinionResume_SetAptitude_Patch
	{
		public static void Postfix(MinionResume __instance)
		{
			MinionResumeSyncPatchHelpers.PublishHostState(__instance);
		}
	}

	[HarmonyPatch(typeof(MinionResume), nameof(MinionResume.ForceSetSkillPoints))]
	public static class MinionResume_ForceSetSkillPoints_Patch
	{
		public static void Postfix(MinionResume __instance)
		{
			MinionResumeSyncPatchHelpers.PublishHostExperience(__instance, force: true);
		}
	}

	[HarmonyPatch(typeof(MinionResume), nameof(MinionResume.SetHats))]
	public static class MinionResume_SetHats_Patch
	{
		public static bool Prefix(MinionResume __instance, string target)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
				return true;

			if (EntityLifecycleSyncer.IsApplyingReconciliation)
				return true;

			if (!__instance.TryGetComponent(out MinionSkillSyncer syncer) || syncer == null)
			{
				DebugConsole.LogWarning("[MinionResumePatch] Minion has no MinionSkillSyncer; blocking client SetHats.");
				return false;
			}

			if (syncer.IsApplying)
				return true;

			syncer.RequestSetHat(target);
			return false;
		}

		public static void Postfix(MinionResume __instance)
		{
			MinionResumeSyncPatchHelpers.PublishHostState(__instance);
		}
	}

	[HarmonyPatch(typeof(MinionResume), nameof(MinionResume.ApplyTargetHat))]
	public static class MinionResume_ApplyTargetHat_Patch
	{
		public static bool Prefix(MinionResume __instance)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
				return true;

			if (__instance.TryGetComponent(out MinionSkillSyncer syncer) && syncer != null && syncer.IsApplying)
				return true;

			return false;
		}

		public static void Postfix(MinionResume __instance)
		{
			MinionResumeSyncPatchHelpers.PublishHostState(__instance);
		}
	}

	[HarmonyPatch(typeof(MinionResume), nameof(MinionResume.CreateHatChangeChore))]
	public static class MinionResume_CreateHatChangeChore_Patch
	{
		public static bool Prefix(MinionResume __instance)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
				return true;

			if (__instance.TryGetComponent(out MinionSkillSyncer syncer) && syncer != null && syncer.IsApplying)
				return true;

			// Chores are host-owned; the host creates the hat chore after CmdSetHat.
			return false;
		}
	}

	[HarmonyPatch(typeof(SkillsScreen), nameof(SkillsScreen.OnHatDropEntryClick))]
	public static class SkillsScreen_OnHatDropEntryClick_Patch
	{
		public static bool Prefix(SkillsScreen __instance, IListableOption skill, object data)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
				return true;

			if (__instance == null)
				return false;

			__instance.GetMinionIdentity(__instance.CurrentlySelectedMinion, out var minionIdentity, out var storedMinionIdentity);
			if (minionIdentity == null)
				return false;

			var resume = minionIdentity.GetComponent<MinionResume>();
			if (resume == null)
				return false;

			if (!resume.TryGetComponent(out MinionSkillSyncer syncer) || syncer == null)
			{
				DebugConsole.LogWarning("[MinionResumePatch] Minion has no MinionSkillSyncer; blocking client hat change.");
				return false;
			}

			string targetHat = skill is HatListable hatListable ? hatListable.hat : null;
			syncer.RequestSetHat(targetHat);
			return false;
		}
	}

	[HarmonyPatch(typeof(SkillMinionWidget), nameof(SkillMinionWidget.OnHatDropEntryClick))]
	public static class SkillMinionWidget_OnHatDropEntryClick_Patch
	{
		public static bool Prefix(SkillMinionWidget __instance, IListableOption hatOption, object data)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
				return true;

			var resume = __instance != null ? ResolveResume(__instance.assignableIdentity) : null;
			if (resume == null)
				return false;

			if (!resume.TryGetComponent(out MinionSkillSyncer syncer) || syncer == null)
			{
				DebugConsole.LogWarning("[MinionResumePatch] Minion has no MinionSkillSyncer; blocking client hat change.");
				return false;
			}

			string targetHat = hatOption is HatListable hatListable ? hatListable.hat : null;
			syncer.RequestSetHat(targetHat);
			return false;
		}

		private static MinionResume ResolveResume(IAssignableIdentity identity)
		{
			if (identity is MinionAssignablesProxy proxy)
			{
				var target = proxy.GetTargetGameObject();
				return target != null ? target.GetComponent<MinionResume>() : null;
			}

			if (identity is MinionIdentity minionIdentity)
				return minionIdentity.GetComponent<MinionResume>();

			if (identity is StoredMinionIdentity storedMinionIdentity)
				return storedMinionIdentity.GetComponent<MinionResume>();

			return null;
		}
	}

	internal static class MinionResumeSyncPatchHelpers
	{
		public static void PublishHostState(MinionResume resume)
		{
			if (resume == null || !MultiplayerSession.IsHostInSession)
				return;

			if (resume.TryGetComponent(out MinionSkillSyncer syncer) && syncer != null)
				syncer.NotifyDiscreteStateChanged();
		}

		public static void PublishHostExperience(MinionResume resume, bool force)
		{
			if (resume == null || !MultiplayerSession.IsHostInSession)
				return;

			if (resume.TryGetComponent(out MinionSkillSyncer syncer) && syncer != null)
				syncer.NotifyExperienceChanged(force);
		}
	}
}
