using ONI_Together.Misc;
using Shared.Intervals;

namespace ONI_Together.Networking.Components
{
	public class LogicPortManager : KMonoBehaviour, IIntervalTickable
	{
		// I hate this but its the only way that works
		[Every(5f)]
		private void CleanupOrphanedLogicVisElements()
		{
			BuildingUtils.CleanupOrphanedLogicVisElements();
		}
	}
}
