using KSerialization;

namespace ONI_Together.Networking.Rockets
{
	/// <summary>
	/// A counter on each rocket, saved with it, so a client that loads the host's save starts with the host's
	/// value. PhaseSeq counts launches and landings (odd: in the air, even: landing or on the ground), so a
	/// client can tell how many steps it is behind.
	/// </summary>
	[SerializationConfig(MemberSerialization.OptIn)]
	public class RocketCounters : KMonoBehaviour
	{
		[Serialize] public int PhaseSeq;
	}
}
