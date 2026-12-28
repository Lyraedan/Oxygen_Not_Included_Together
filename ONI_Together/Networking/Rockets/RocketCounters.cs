using KSerialization;

namespace ONI_Together.Networking.Rockets
{
	/// <summary>
	/// Two counters on each rocket, saved with it, so a client that loads the host's save starts with the
	/// host's values. PhaseSeq counts launches and landings (odd: in the air, even: landing or on the
	/// ground), so a client can tell how many steps it is behind. BurnCount counts BurnFuelForTravel
	/// calls, so a client burns fuel and data banks as many times as the host did.
	/// </summary>
	[SerializationConfig(MemberSerialization.OptIn)]
	public class RocketCounters : KMonoBehaviour
	{
		[Serialize] public int PhaseSeq;
		[Serialize] public int BurnCount;
	}
}
