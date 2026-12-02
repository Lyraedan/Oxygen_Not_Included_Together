using System;
using System.Threading.Tasks;
using ONI_Together.DebugTools;
using Shared.Networking.Dedicated;

namespace ONI_Together.Networking.Transport.Relay
{
	// The join password of one server. Only in memory, a game that loads the colony has to connect again with it.
	internal static class RelayJoin
	{
		private static string _server, _password, _keyFor;
		private static byte[] _key;

		private static string Name(string address, int port) => $"{address}:{port}";

		internal static void Set(string address, int port, string password)
		{
			Forget();
			_server = Name(address, port);
			_password = password;
		}

		internal static bool Knows(string address, int port) => _password != null && _server == Name(address, port);

		internal static void Forget() => (_server, _password, _keyFor, _key) = (null, null, null, null);

		internal static void OnChallenge(byte[] frame) =>
			Answer(MultiplayerSession.ServerIp, MultiplayerSession.ServerPort, frame, proof => RelaySession.SendFrame(proof),
				() => RelaySession.LeaveWithMessage(STRINGS.UI.MP_OVERLAY.CLIENT.RELAY.REJECT.JOIN_PASSWORD));

		internal static async void Answer(string address, int port, byte[] frame, System.Action<byte[]> send, System.Action unknown)
		{
			if (!Knows(address, port) || !RelayAdmin.TryReadChallenge(frame, out byte[] salt, out int iterations, out byte[] nonce))
			{
				unknown();
				return;
			}

			string password = _password;
			string keyFor = $"{_server}|{Convert.ToBase64String(salt)}|{iterations}";
			try
			{
				byte[] key = keyFor == _keyFor ? _key : await Task.Run(() => RelayAdmin.DeriveKey(password, salt, iterations));
				if (_password != password)
					return;
				(_keyFor, _key) = (keyFor, key);
				byte[] mine = RelayAdmin.RandomBytes(RelayAdmin.NonceBytes);
				send(RelayAdmin.Login(mine, RelayAdmin.Proof(key, "login", nonce, mine)).As(RelayFrameType.JoinProof));
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[RelayJoin] {ex.Message}");
			}
		}

		// The password itself never leaves this PC
		internal static async void SetOnServer(string password)
		{
			if (password.Length < RelayAdmin.MinJoinPasswordLength)
				return;
			try
			{
				byte[] salt = RelayAdmin.RandomBytes(RelayAdmin.SaltBytes);
				byte[] key = await Task.Run(() => RelayAdmin.DeriveKey(password, salt, RelayAdmin.Iterations));
				RelayAdminClient.Request("set", "JoinPassword", $"{Convert.ToBase64String(salt)}:{Convert.ToBase64String(key)}");
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[RelayJoin] {ex.Message}");
			}
		}
	}
}
