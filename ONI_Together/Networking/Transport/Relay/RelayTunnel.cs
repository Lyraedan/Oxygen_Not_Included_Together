using System;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using ONI_Together.DebugTools;

namespace ONI_Together.Networking.Transport.Relay
{
	// Lets LiteNetLib reach a server behind an HTTP reverse proxy: a local UDP port whose packets travel in a WebSocket.
	internal sealed class RelayTunnel : IDisposable
	{
		private const int MaxDatagram = 64 * 1024;

		private readonly UdpClient _udp = new(new IPEndPoint(IPAddress.Loopback, 0));
		private readonly ClientWebSocket _socket = new();
		private readonly CancellationTokenSource _stop = new();
		private IPEndPoint _game;

		public int Port => ((IPEndPoint)_udp.Client.LocalEndPoint).Port;

		public static bool IsUrl(string address) => TryUri(address, out _);

		private static bool TryUri(string address, out Uri uri)
		{
			uri = null;
			return address != null && address.Contains("://") && Uri.TryCreate(address, UriKind.Absolute, out uri)
				&& uri.Scheme is "http" or "https" or "ws" or "wss" && uri.Host.Length > 0;
		}

		public static RelayTunnel Open(ref string address, ref int port)
		{
			if (!TryUri(address, out Uri uri))
				return null;

			var target = new UriBuilder(uri) { Scheme = uri.Scheme is "https" or "wss" ? "wss" : "ws", Port = uri.IsDefaultPort ? -1 : uri.Port };
			var tunnel = new RelayTunnel();
			_ = tunnel.Run(target.Uri);
			address = "127.0.0.1";
			port = tunnel.Port;
			return tunnel;
		}

		private async Task Run(Uri uri)
		{
			try
			{
				await _socket.ConnectAsync(uri, _stop.Token).ConfigureAwait(false);
				await Task.WhenAny(ToServer(), ToGame()).Unwrap().ConfigureAwait(false);
			}
			catch (Exception ex)
			{
				if (!_stop.IsCancellationRequested)
					DebugConsole.LogWarning($"[RelayTunnel] {ex.GetBaseException().Message}");
			}
			finally
			{
				Dispose();
			}
		}

		private async Task ToServer()
		{
			while (!_stop.IsCancellationRequested)
			{
				UdpReceiveResult packet = await _udp.ReceiveAsync().ConfigureAwait(false);
				_game = packet.RemoteEndPoint;
				await _socket.SendAsync(new ArraySegment<byte>(packet.Buffer), WebSocketMessageType.Binary, true, _stop.Token).ConfigureAwait(false);
			}
		}

		private async Task ToGame()
		{
			var buffer = new byte[MaxDatagram];
			while (!_stop.IsCancellationRequested)
			{
				int length = 0;
				WebSocketReceiveResult part;
				do
				{
					if (length == buffer.Length)
						return;
					part = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer, length, buffer.Length - length), _stop.Token).ConfigureAwait(false);
					if (part.MessageType != WebSocketMessageType.Binary)
						return;
					length += part.Count;
				} while (!part.EndOfMessage);
				if (_game != null)
					await _udp.SendAsync(buffer, length, _game).ConfigureAwait(false);
			}
		}

		public void Dispose()
		{
			_stop.Cancel();
			_udp.Dispose();
			_socket.Dispose();
		}
	}
}
