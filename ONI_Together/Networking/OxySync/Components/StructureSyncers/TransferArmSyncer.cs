using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// Where the arm of an auto-sweeper points and what it does there.
	[SkipSaveFileSerialization]
	public class TransferArmSyncer : NetworkBehaviour
	{
		[MyCmpGet]
		private SolidTransferArm _arm;

		[SyncVar(Epsilon = 1f, SendMode = (int)PacketSendMode.Reliable)]
		private float _angle;

		[SyncVar(SendMode = (int)PacketSendMode.Reliable)]
		private int _anim;

		public override void OnSpawn()
		{
			base.OnSpawn();
			SyncInterval = 0.1f;
			_angle = _arm.arm_rot;
		}

		private void Update()
		{
			if (!isServer || !inSession)
				return;
			_anim = (int)_arm.arm_anim;
			var workable = _arm.worker.GetWorkable();
			if (workable == null)
				return;
			Vector3 direction = workable.GetTargetPoint() - transform.GetPosition();
			direction.z = 0f;
			_angle = MathUtil.AngleSigned(Vector3.up, direction.normalized, Vector3.forward);
		}

		// Clients turn the arm with the game's own speed and sound.
		internal void Show(float dt)
		{
			_arm.RotateArm(Quaternion.Euler(0f, 0f, _angle) * Vector3.up, warp: false, dt);
			_arm.SetArmAnim((SolidTransferArm.ArmAnim)_anim);
		}
	}
}
