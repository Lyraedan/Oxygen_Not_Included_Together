using ONI_Together.Networking.OxySync.Components;
using UnityEngine;

namespace ONI_Together.Networking.Components
{
	internal static class NavigatorAnimationOwnership
	{
		[System.ThreadStatic]
		private static int _localApplyDepth;

		internal static bool IsApplyingLocalNavigationAnimation => _localApplyDepth > 0;

		internal static void BeginLocalNavigationAnimation()
		{
			_localApplyDepth++;
		}

		internal static void EndLocalNavigationAnimation()
		{
			if (_localApplyDepth > 0)
				_localApplyDepth--;
		}

		internal static bool IsOwnedByNavigator(GameObject go)
		{
			if (go == null)
				return false;
			return go.TryGetComponent<NavigatorSyncer>(out var syncer) && syncer != null && syncer.OwnsMovementAnimation;
		}

		internal static bool HasNavigatorSyncer(GameObject go)
		{
			return go != null && go.TryGetComponent<NavigatorSyncer>(out var syncer) && syncer != null;
		}

		internal static bool ShouldIgnoreGenericAnimation(GameObject go, int animHash)
		{
			if (go == null || animHash == 0)
				return false;
			return go.TryGetComponent<NavigatorSyncer>(out var syncer)
				&& syncer != null
				&& syncer.ShouldIgnoreGenericAnimation(animHash);
		}

		internal static void NotifyExternalAnimation(GameObject go, int animHash)
		{
			if (go == null)
				return;
			if (go.TryGetComponent<NavigatorSyncer>(out var syncer) && syncer != null)
				syncer.NotifyExternalAnimationApplied(animHash);
		}

		internal static bool ShouldSuppressHostAnimation(GameObject go, HashedString[] anims)
		{
			if (go == null || anims == null || anims.Length == 0)
				return false;
			if (!go.TryGetComponent<NavigatorSyncer>(out var syncer) || syncer == null)
				return false;
			for (int i = 0; i < anims.Length; i++)
			{
				if (!syncer.ShouldSuppressHostAnimation(anims[i].HashValue))
					return false;
			}
			return true;
		}

		internal static bool ShouldSuppressHostAnimation(GameObject go, int animHash)
		{
			if (go == null || animHash == 0)
				return false;
			return go.TryGetComponent<NavigatorSyncer>(out var syncer)
				&& syncer != null
				&& syncer.ShouldSuppressHostAnimation(animHash);
		}
	}
}
