#nullable enable
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Shared.Networking.Dedicated
{
	public enum AdminLoginResult : byte
	{
		Ok = 0,
		WrongPassword = 1,
		Locked = 2,
		Disabled = 3,
	}

	public static class RelayAdmin
	{
		public const int MinPasswordLength = 8;
		public const int MinJoinPasswordLength = 4;
		public const int Iterations = 100_000;
		public const int MinIterations = 10_000;
		public const int MaxIterations = 1_000_000;
		public const int SaltBytes = 16;
		public const int NonceBytes = 32;
		public const int MacBytes = 32;
		public const int MaxJsonBytes = 128 * 1024;

		public static byte[] RandomBytes(int count)
		{
			var bytes = new byte[count];
			using (var random = RandomNumberGenerator.Create())
				random.GetBytes(bytes);
			return bytes;
		}

		public static byte[] DeriveKey(string password, byte[] salt, int iterations)
		{
			using var derive = new Rfc2898DeriveBytes(password, salt, iterations, HashAlgorithmName.SHA256);
			return derive.GetBytes(MacBytes);
		}

		public static byte[] Proof(byte[] key, string purpose, byte[] serverNonce, byte[] clientNonce)
		{
			byte[] label = Encoding.ASCII.GetBytes(purpose);
			var message = new byte[label.Length + serverNonce.Length + clientNonce.Length];
			Buffer.BlockCopy(label, 0, message, 0, label.Length);
			Buffer.BlockCopy(serverNonce, 0, message, label.Length, serverNonce.Length);
			Buffer.BlockCopy(clientNonce, 0, message, label.Length + serverNonce.Length, clientNonce.Length);
			using var hmac = new HMACSHA256(key);
			return hmac.ComputeHash(message);
		}

		public static byte[] SessionKey(byte[] key, byte[] serverNonce, byte[] clientNonce) => Proof(key, "session", serverNonce, clientNonce);

		public static bool Same(byte[] a, byte[] b)
		{
			if (a.Length != b.Length)
				return false;
			int difference = 0;
			for (int i = 0; i < a.Length; i++)
				difference |= a[i] ^ b[i];
			return difference == 0;
		}

		public static byte[] Challenge(byte[] salt, int iterations, byte[] nonce) => RelayProtocol.Build(RelayFrameType.AdminChallenge, w =>
		{
			w.Write(salt);
			w.Write(iterations);
			w.Write(nonce);
		});

		public static bool TryReadChallenge(byte[] frame, out byte[] salt, out int iterations, out byte[] nonce)
		{
			salt = nonce = Array.Empty<byte>();
			iterations = 0;
			if (frame.Length != RelayProtocol.HeaderSize + SaltBytes + 4 + NonceBytes)
				return false;
			using var reader = RelayProtocol.ReadBody(frame);
			salt = reader.ReadBytes(SaltBytes);
			iterations = reader.ReadInt32();
			nonce = reader.ReadBytes(NonceBytes);
			return iterations >= MinIterations && iterations <= MaxIterations;
		}

		public static byte[] Login(byte[] clientNonce, byte[] proof) => RelayProtocol.Build(RelayFrameType.AdminLogin, w =>
		{
			w.Write(clientNonce);
			w.Write(proof);
		});

		public static bool TryReadLogin(byte[] frame, out byte[] clientNonce, out byte[] proof)
		{
			clientNonce = proof = Array.Empty<byte>();
			if (frame.Length != RelayProtocol.HeaderSize + NonceBytes + MacBytes)
				return false;
			using var reader = RelayProtocol.ReadBody(frame);
			clientNonce = reader.ReadBytes(NonceBytes);
			proof = reader.ReadBytes(MacBytes);
			return true;
		}

		public static byte[] Result(AdminLoginResult result) => RelayProtocol.Build(RelayFrameType.AdminResult, w => w.Write((byte)result));

		public static AdminLoginResult ReadResult(byte[] frame) =>
			frame.Length > RelayProtocol.HeaderSize ? (AdminLoginResult)frame[RelayProtocol.HeaderSize] : AdminLoginResult.WrongPassword;

		public static byte[] Sealed(RelayFrameType type, byte[] sessionKey, long counter, string json)
		{
			byte[] body = Encoding.UTF8.GetBytes(json);
			byte[] mac = Mac(type, sessionKey, counter, body);
			return RelayProtocol.Build(type, w =>
			{
				w.Write(counter);
				w.Write(mac);
				w.Write(body);
			});
		}

		public static bool TryOpen(byte[] frame, byte[] sessionKey, long lastCounter, out long counter, out string json)
		{
			counter = 0;
			json = string.Empty;
			int length = frame.Length - RelayProtocol.HeaderSize - 8 - MacBytes;
			if (length < 0 || length > MaxJsonBytes)
				return false;

			using var reader = RelayProtocol.ReadBody(frame);
			counter = reader.ReadInt64();
			byte[] mac = reader.ReadBytes(MacBytes);
			byte[] body = reader.ReadBytes(length);
			if (counter <= lastCounter || !Same(mac, Mac(RelayProtocol.TypeOf(frame), sessionKey, counter, body)))
				return false;

			json = Encoding.UTF8.GetString(body);
			return true;
		}

		private static byte[] Mac(RelayFrameType type, byte[] sessionKey, long counter, byte[] body)
		{
			using var ms = new MemoryStream();
			using (var writer = new BinaryWriter(ms, Encoding.UTF8, true))
			{
				writer.Write((byte)type);
				writer.Write(counter);
				writer.Write(body);
			}
			using var hmac = new HMACSHA256(sessionKey);
			return hmac.ComputeHash(ms.ToArray());
		}
	}
}
