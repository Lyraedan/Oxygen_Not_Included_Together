using System.Collections.Generic;
using ONI_Together.Networking.Packets.World;
using Shared.Interfaces.Networking;
using Shared.Intervals;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.Components
{
	/// <summary>
	/// Replicates host-authoritative state machines that are not covered by the
	/// normal creature and building synchronization paths. Story trait state
	/// machines (FossilHuntInitializer, LonelyMinionHouse,
	/// MorbRoverMakerStorytrait) are handled by the OxySync trait syncers in
	/// Networking\OxySync\Components\StateMachines and are intentionally not
	/// listed here anymore.
	/// </summary>
	public sealed class StateMachineStateSyncer : KMonoBehaviour, IIntervalTickable
	{
		public const string ConfigKey = "StateMachineState";

		private static readonly HashSet<string> _supportedStateMachines = new HashSet<string>
		{
			"HappinessMonitor+Instance"
		};

		private readonly Dictionary<string, string> _lastStates = new Dictionary<string, string>();

		public static bool IsSupported(StateMachine.Instance smi)
		{
			return smi != null && _supportedStateMachines.Contains(smi.GetType().FullName);
		}

		[Every(0.5f)]
		private void SendStateOnInterval()
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.IsHostInSession)
				return;

			var identity = gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();
			if (identity.NetId == 0)
				return;

			foreach (var controller in gameObject.GetComponents<StateMachineController>())
			{
				if (controller == null)
					continue;

				foreach (var smi in controller.GetAllSMI<StateMachine.Instance>())
				{
					if (!IsSupported(smi))
						continue;

					var state = smi.GetCurrentState();
					string stateName = state?.name;
					string typeName = smi.GetType().FullName;
					if (string.IsNullOrEmpty(stateName) || string.IsNullOrEmpty(typeName))
						continue;

					if (_lastStates.TryGetValue(typeName, out var previous) && previous == stateName)
						continue;
					_lastStates[typeName] = stateName;

					PacketSender.SendToAllClients(new BuildingConfigPacket
					{
						NetId = identity.NetId,
						Cell = Grid.PosToCell(gameObject),
						ConfigHash = ConfigKey.GetHashCode(),
						ConfigType = BuildingConfigType.String,
						StringValue = typeName + "\n" + stateName
					}, PacketSendMode.Reliable);
				}
			}
		}
	}
}
