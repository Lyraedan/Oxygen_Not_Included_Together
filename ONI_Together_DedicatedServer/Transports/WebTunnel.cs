using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ONI_Together_DedicatedServer.Logging;

namespace ONI_Together_DedicatedServer.Transports
{
    // Carries the UDP packets of one client inside one WebSocket, for reverse proxies that only speak HTTP.
    public sealed class WebTunnel : IDisposable
    {
        private const int MaxConnections = 128;
        private const int MaxPerAddress = 32;
        private const int MaxHeaderBytes = 8 * 1024;
        private const int MaxDatagram = 64 * 1024;
        private static readonly TimeSpan HeaderTime = TimeSpan.FromSeconds(10);

        internal static TimeSpan IdleTime { get; set; } = TimeSpan.FromSeconds(60);

        private readonly TcpListener _listener;
        private readonly IPEndPoint _server;
        private readonly CancellationTokenSource _stop = new();
        private readonly ConcurrentDictionary<int, IPAddress> _clients = new();
        private readonly string[] _trustedProxies;
        private int _connections;

        public ConcurrentQueue<IPEndPoint> Closed { get; } = new();

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public WebTunnel(IPAddress listen, int port, IPEndPoint server, string[] trustedProxies)
        {
            _trustedProxies = trustedProxies;
            _server = server;
            _listener = new TcpListener(listen, port);
            _listener.Start();
            _ = AcceptAsync();
        }

        // The real client behind a tunnelled peer, so that limits per address do not hit everyone behind the proxy.
        public IPAddress ClientOf(IPEndPoint peer) =>
            IPAddress.IsLoopback(peer.Address) && _clients.TryGetValue(peer.Port, out var client) ? client : peer.Address;

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
        }

        private async Task AcceptAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
                catch (OperationCanceledException) { return; }
                catch (ObjectDisposedException) { return; }
                catch (SocketException) { await Task.Delay(100); continue; }
                _ = ServeAsync(client);
            }
        }

        private async Task ServeAsync(TcpClient client)
        {
            using (client)
            {
                try
                {
                    if (Interlocked.Increment(ref _connections) > MaxConnections)
                        return;
                    client.NoDelay = true;
                    var remote = ((IPEndPoint)client.Client.RemoteEndPoint!).Address.MapToIPv4();
                    var stream = client.GetStream();

                    Dictionary<string, string>? headers;
                    using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
                    {
                        timeout.CancelAfter(HeaderTime);
                        headers = await ReadHeadersAsync(stream, timeout.Token);
                    }
                    if (headers == null)
                        return;

                    if (!headers.GetValueOrDefault("upgrade", "").Equals("websocket", StringComparison.OrdinalIgnoreCase) || !headers.TryGetValue("sec-websocket-key", out string? key))
                    {
                        const string body = "ONI Together dedicated server. Add this address in the game: Multiplayer, Dedicated Servers.\n";
                        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}"), _stop.Token);
                        return;
                    }

                    string accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
                    await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"), _stop.Token);
                    using var socket = WebSocket.CreateFromStream(stream, true, null, TimeSpan.FromSeconds(15));
                    await PumpAsync(socket, RealClient(remote, headers, _trustedProxies));
                }
                catch (Exception ex) when (ex is IOException || ex is SocketException || ex is WebSocketException || ex is OperationCanceledException || ex is ObjectDisposedException || ex is InvalidOperationException)
                {
                    ServerLogger.Current.Debug($"[WebTunnel] {ex.Message}");
                }
                finally
                {
                    Interlocked.Decrement(ref _connections);
                }
            }
        }

        private async Task PumpAsync(WebSocket socket, IPAddress client)
        {
            using var udp = new UdpClient(new IPEndPoint(_server.Address, 0));
            udp.Connect(_server);
            int port = ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
            lock (_clients)
            {
                if (_clients.Values.Count(client.Equals) >= MaxPerAddress)
                    return;
                _clients[port] = client;
            }
            ServerLogger.Current.Info($"[WebTunnel] {client} connected.");
            using var end = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            try
            {
                await await Task.WhenAny(ToServerAsync(socket, udp, end.Token), ToClientAsync(socket, udp, end.Token));
            }
            finally
            {
                end.Cancel();
                _clients.TryRemove(port, out _);
                Closed.Enqueue(new IPEndPoint(_server.Address, port));
                ServerLogger.Current.Info($"[WebTunnel] {client} disconnected.");
            }
        }

        private static async Task ToServerAsync(WebSocket socket, UdpClient udp, CancellationToken token)
        {
            var buffer = new byte[MaxDatagram];
            while (true)
            {
                // A game sends several times a second, a loading one every two seconds.
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(token);
                idle.CancelAfter(IdleTime);
                int length = 0;
                ValueWebSocketReceiveResult part;
                do
                {
                    if (length == buffer.Length)
                        return;
                    part = await socket.ReceiveAsync(buffer.AsMemory(length), idle.Token);
                    if (part.MessageType != WebSocketMessageType.Binary)
                        return;
                    length += part.Count;
                } while (!part.EndOfMessage);
                await udp.SendAsync(buffer.AsMemory(0, length), token);
            }
        }

        private static async Task ToClientAsync(WebSocket socket, UdpClient udp, CancellationToken token)
        {
            while (true)
            {
                var packet = await udp.ReceiveAsync(token);
                await socket.SendAsync(packet.Buffer, WebSocketMessageType.Binary, true, token);
            }
        }

        private static async Task<Dictionary<string, string>?> ReadHeadersAsync(NetworkStream stream, CancellationToken token)
        {
            var bytes = new List<byte>();
            var one = new byte[1];
            while (bytes.Count < MaxHeaderBytes)
            {
                if (await stream.ReadAsync(one, token) == 0)
                    return null;
                bytes.Add(one[0]);
                if (bytes.Count >= 4 && bytes[^1] == '\n' && bytes[^2] == '\r' && bytes[^3] == '\n' && bytes[^4] == '\r')
                {
                    string[] lines = Encoding.ASCII.GetString(bytes.ToArray()).Split("\r\n");
                    if (!lines[0].StartsWith("GET ", StringComparison.Ordinal))
                        return null;
                    var headers = new Dictionary<string, string>();
                    foreach (string line in lines.Skip(1))
                    {
                        int colon = line.IndexOf(':');
                        if (colon > 0)
                            headers[line[..colon].Trim().ToLowerInvariant()] = line[(colon + 1)..].Trim();
                    }
                    return headers;
                }
            }
            return null;
        }

        // Anyone can write this header, so it only counts from a proxy the admin named.
        internal static IPAddress RealClient(IPAddress remote, IReadOnlyDictionary<string, string> headers, string[] trustedProxies)
        {
            if (!trustedProxies.Contains(remote.ToString()))
                return remote;
            string forwarded = headers.GetValueOrDefault("x-forwarded-for", "").Split(',').Last().Trim();
            return IPAddress.TryParse(forwarded, out var client) ? client : remote;
        }
    }
}
