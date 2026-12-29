using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// Where the cannon of a meteor blaster points.
	[SkipSaveFileSerialization]
	public class MissileCannonSyncer : NetworkBehaviour
	{
		private const float DegreesPerSecond = 120f;

		[SyncVar(Epsilon = 1f)]
		private float _angle;

		private MissileLauncher.Instance _launcher;

		private void Update()
		{
			if (!inSession)
				return;
			_launcher ??= gameObject.GetSMI<MissileLauncher.Instance>();
			var cannon = _launcher?.cannonAnimController;
			if (cannon == null)
				return;
			if (isServer)
				_angle = cannon.Rotation;
			else
				cannon.Rotation = Mathf.MoveTowardsAngle(cannon.Rotation, _angle, DegreesPerSecond * Time.deltaTime);
		}
	}
}
