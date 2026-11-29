using System;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ONI_Together.DebugTools;
using Shared.Networking.Dedicated;

namespace ONI_Together.Networking.Transport.Relay
{
	public static class RelayAdminClient
	{
		private static string _password;
		private static byte[] _sessionKey;
		private static byte[] _pendingKey;
		private static long _sent;
		private static long _received;

		public static bool LoggedIn => _sessionKey != null;
		public static JObject State { get; private set; }
		internal static Func<byte[], bool> Link { get; set; }

		public static event System.Action<AdminLoginResult> OnLogin;
		public static event System.Action<JObject> OnState;

		private static bool Send(byte[] frame) => Link != null ? Link(frame) : RelaySession.SendFrame(frame);

		internal static void Reset()
		{
			_password = null;
			_sessionKey = _pendingKey = null;
			State = null;
			_sent = _received = 0;
		}

		public static bool Login(string password)
		{
			Reset();
			_password = password;
			return Send(RelayProtocol.Signal(RelayFrameType.AdminHello));
		}

		public static void Request(string command, string key = "", string value = "")
		{
			if (_sessionKey == null)
				return;
			string json = new JObject { ["cmd"] = command, ["key"] = key, ["value"] = value }.ToString(Formatting.None);
			Send(RelayAdmin.Sealed(RelayFrameType.AdminRequest, _sessionKey, ++_sent, json));
		}

		internal static async void OnChallenge(byte[] frame)
		{
			string password = _password;
			_password = null;
			if (password == null || !RelayAdmin.TryReadChallenge(frame, out byte[] salt, out int iterations, out byte[] nonce))
				return;

			try
			{
				byte[] key = await Task.Run(() => RelayAdmin.DeriveKey(password, salt, iterations));
				byte[] clientNonce = RelayAdmin.RandomBytes(RelayAdmin.NonceBytes);
				_pendingKey = RelayAdmin.SessionKey(key, nonce, clientNonce);
				Send(RelayAdmin.Login(clientNonce, RelayAdmin.Proof(key, "login", nonce, clientNonce)));
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[RelayAdmin] Login failed: {ex.Message}");
				OnLogin?.Invoke(AdminLoginResult.WrongPassword);
			}
		}

		internal static void OnResult(byte[] frame)
		{
			AdminLoginResult result = RelayAdmin.ReadResult(frame);
			byte[] key = _pendingKey;
			Reset();
			if (result == AdminLoginResult.Ok)
				_sessionKey = key;
			OnLogin?.Invoke(result);
			if (LoggedIn)
				Request("refresh");
		}

		internal static void OnReply(byte[] frame)
		{
			if (_sessionKey == null || !RelayAdmin.TryOpen(frame, _sessionKey, _received, out long counter, out string json))
				return;

			_received = counter;
			try
			{
				State = JObject.Parse(json);
			}
			catch (JsonException)
			{
				return;
			}
			OnState?.Invoke(State);
		}
	}
}
