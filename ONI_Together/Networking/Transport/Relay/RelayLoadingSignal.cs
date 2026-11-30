using System;
using HarmonyLib;
using LiteNetLib;
using LiteNetLib.Utils;
using Shared.Networking.Dedicated;

namespace ONI_Together.Networking.Transport.Relay
{
	// While the world loads the game is not connected. This tells the server that it still lives, so its slot stays reserved.
	internal static class RelayLoadingSignal
	{
		private static NetManager _net;
		private static RelayTunnel _tunnel;
		private static System.Threading.Timer _timer;

		public static void Start(string address, int port, ulong token)
		{
			Stop();
			_tunnel = RelayTunnel.Open(ref address, ref port);
			NetManager net = _net = new NetManager(new EventBasedNetListener());
			net.Start();
			var message = new NetDataWriter();
			message.Put(RelayProtocol.LoadingKey);
			message.Put(token);
			_timer = new System.Threading.Timer(_ =>
			{
				try { net.SendUnconnectedMessage(message, address, port); }
				catch (Exception) { }
			}, null, 0, 2000);
		}

		public static void Stop()
		{
			_timer?.Dispose();
			_net?.Stop();
			_tunnel?.Dispose();
			_timer = null;
			_net = null;
			_tunnel = null;
		}

		[HarmonyPatch(typeof(MainMenu), nameof(MainMenu.OnSpawn))]
		private static class MainMenu_OnSpawn_Patch
		{
			private static void Postfix()
			{
				Stop();
				RelayModSync.OnServer = false;
			}
		}
	}
}
