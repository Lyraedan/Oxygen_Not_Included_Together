using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Patches.KleiPatches;
using System;
using System.Reflection;
using UnityEngine;

namespace ONI_Together.Networking.Components
{
	/// <summary>
	/// Static helper for setting animation elapsed time via reflection.
	/// Used by DuplicantStatePacket for continuous animation reconciliation.
	/// Resolves SetElapsedTime method or elapsedTime field once, then caches.
	/// </summary>
	internal static class AnimReconciliationHelper
	{
		private const float DriftThreshold = 0.6f;

		internal static void Reconcile(KBatchedAnimController kbac, HashedString animHash, KAnim.PlayMode playMode, float animSpeed, float elapsedTime, string source)
		{
			if (kbac != null && NavigatorAnimationOwnership.ShouldIgnoreGenericAnimation(kbac.gameObject, animHash.HashValue))
				return;
			try
			{
				if (kbac.currentAnim != animHash)
				{
					KAnimControllerBase_Patches.AllowAnims();
					try
					{
						kbac.Play(animHash, playMode, animSpeed, 0f);
					}
					finally
					{
						// Invariant #10: a throw in Play must not leak globally-allowed anims.
						KAnimControllerBase_Patches.ForbidAnims();
					}
					ForceAnimUpdate(kbac, source);
					TrySetElapsedTime(kbac, elapsedTime);
					NavigatorAnimationOwnership.NotifyExternalAnimation(kbac.gameObject, animHash.HashValue);
                    return;
				}

				// Looping animations (walk, climb, work) play smoothly on their own;
				// frequent elapsed-time rewinds from RTT lag cause visible leg/body twitching.
				if (playMode == KAnim.PlayMode.Loop)
					return;

				float localElapsed = kbac.GetElapsedTime();
				if (Mathf.Abs(localElapsed - elapsedTime) > DriftThreshold)
                    TrySetElapsedTime(kbac, elapsedTime);
				NavigatorAnimationOwnership.NotifyExternalAnimation(kbac.gameObject, animHash.HashValue);
            }
            catch (Exception ex)
			{
				DebugConsole.LogWarning($"[{source}] Anim reconciliation failed: {ex}");
			}
		}

		internal static void TrySetElapsedTime(KBatchedAnimController kbac, float elapsedTime)
		{
			try
			{
                kbac.SetElapsedTime(elapsedTime);
            } catch(Exception e)
			{
				DebugConsole.LogWarning("[AnimReconciliationHelper] Something went wrong setting elapsed time");
			}
		}

		internal static void ForceAnimUpdate(KBatchedAnimController kbac, string source)
		{
			try
			{
				kbac.SetVisiblity(true);
				kbac.forceRebuild = true;
				kbac.SuspendUpdates(false);
				kbac.ConfigureUpdateListener();
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[{source}] ForceAnimUpdate failed: {ex}");
			}
		}
	}
}
