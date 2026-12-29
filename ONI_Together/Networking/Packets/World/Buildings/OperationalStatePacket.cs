using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.States;
using ONI_Together.Scripts.Buildings;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Shared.Interfaces.Networking;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.World.Buildings
{
	internal class OperationalStatePacket : IPacket, IBulkablePacket
	{
		// A client that joins is sent the state of every building, see RequestOperationalStatePacket
		public int MaxPackSize => 500;
		public uint IntervalMs => 50;

		public OperationalStatePacket() { }
		public OperationalStatePacket(Operational o)
		{
			using var _ = Profiler.Scope();

			NetId = o.GetNetId();
			if (NetId == 0)
				return;
			IsOperational = o.IsOperational;
			IsFunctional = o.IsFunctional;
			IsActive = o.IsActive;
		}

		public int NetId;
		public bool IsActive, IsOperational, IsFunctional;
		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();

			NetId = reader.ReadInt32();
			IsOperational = reader.ReadBoolean();
			IsFunctional = reader.ReadBoolean();
			IsActive = reader.ReadBoolean();
		}

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();

			writer.Write(NetId);
			writer.Write(IsOperational);
			writer.Write(IsFunctional);
			writer.Write(IsActive);
		}

		public void OnDispatched()
		{
			using var _ = Profiler.Scope();

			if (MultiplayerSession.IsHost)
				return;

			if (!NetworkIdentityRegistry.TryGet(NetId, out var entity))
				return;
			if (!entity.TryGetComponent<ClientReceiver_Operational>(out var client))
				return;

			client.IsFunctional = IsFunctional;
			client.IsOperational = IsOperational;
			client.IsActive = IsActive;

			// OperationalChanged doesn't fire here, so the lamp has to be switched directly.
			if (entity.TryGetComponent<Light2D>(out var light) && light.autoRespondToOperational
				&& entity.GetSMI<LightController.Instance>() != null)
				light.enabled = IsOperational;
		}
	}
}
