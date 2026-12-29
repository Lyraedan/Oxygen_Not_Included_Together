using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// Oxygen and fuel in a suit locker. The suit is in the same storage, so BuildingContentsSyncer
	// can't be used here, it would replace the suit with a new one.
	[SkipSaveFileSerialization]
	public class SuitLockerSupplySyncer : NetworkBehaviour
	{
		private const float CheckInterval = 1f;
		private const float Tolerance = 1f;
		private const float Temperature = 293.15f;

		[MyCmpGet]
		private Storage _storage;

		[SyncVar(SendMode = (int)PacketSendMode.Reliable)]
		private float _oxygen = -1f;

		[SyncVar(SendMode = (int)PacketSendMode.Reliable)]
		private float _fuel = -1f;

		private float _timer;

		private void Update()
		{
			if (!inSession || _storage == null)
				return;
			_timer += Time.unscaledDeltaTime;
			if (_timer < CheckInterval)
				return;
			_timer = 0f;

			using var _ = Profiler.Scope();
			if (isServer)
			{
				_oxygen = Read(GameTags.Oxygen, _oxygen);
				_fuel = Read(GameTags.CombustibleLiquid, _fuel);
				return;
			}
			// Again and again, because the pipes on clients still fill it.
			Apply(GameTags.Oxygen, _oxygen);
			Apply(GameTags.CombustibleLiquid, _fuel);
		}

		private float Read(Tag tag, float sent)
		{
			float mass = _storage.GetMassAvailable(tag);
			return sent < 0f || Mathf.Abs(mass - sent) > Tolerance || (mass == 0f) != (sent == 0f) ? mass : sent;
		}

		private void Apply(Tag tag, float mass)
		{
			if (mass < 0f || Mathf.Abs(_storage.GetMassAvailable(tag) - mass) <= Tolerance)
				return;
			var item = _storage.FindFirst(tag);
			if (mass == 0f)
			{
				if (item != null)
					_storage.ConsumeIgnoringDisease(item);
			}
			else if (item != null)
				item.GetComponent<PrimaryElement>().Mass = mass;
			else if (tag == GameTags.Oxygen)
				_storage.AddGasChunk(SimHashes.Oxygen, mass, Temperature, byte.MaxValue, 0, keep_zero_mass: false);
			else
				_storage.AddLiquid(SimHashes.Petroleum, mass, Temperature, byte.MaxValue, 0);
		}
	}
}
