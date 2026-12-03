#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Shared.Networking.Dedicated
{
	public static class RelayProtocol
	{
		public const string ConnectionKey = "ONI_TOGETHER";

		public const string LoadingKey = "ONI_RELAY_LOADING";

		public const string ManageKey = "ONI_RELAY_MANAGE";

		public const string RejectKey = "ONI_RELAY_REJECT";
		public const int Version = 11;

		public const int Magic = 0x52594C52;

		public const int HeaderSize = 5;
		public const int PeerHeaderSize = HeaderSize + 8;

		public const int SaveChunkBytes = 32 * 1024;

		public const byte FirstSaveChannel = 4;
		public const int SaveChannelCount = 8;
		public const byte ChannelCount = FirstSaveChannel + SaveChannelCount;

		public static byte SaveChannel(int frame) => (byte)(FirstSaveChannel + frame % SaveChannelCount);

		private const int MaxDlcEntries = 64;
		private const int MaxNameLength = 128;

		public static bool IsFrame(byte[]? data)
		{
			return data != null && data.Length >= HeaderSize && BitConverter.ToInt32(data, 0) == Magic;
		}

		public static RelayFrameType TypeOf(byte[] frame) => (RelayFrameType)frame[4];

		internal static byte[] Build(RelayFrameType type, Action<BinaryWriter>? body = null)
		{
			using var ms = new MemoryStream();
			using (var writer = new BinaryWriter(ms, Encoding.UTF8, true))
			{
				writer.Write(Magic);
				writer.Write((byte)type);
				body?.Invoke(writer);
			}
			return ms.ToArray();
		}

		public static BinaryReader ReadBody(byte[] frame)
		{
			return new BinaryReader(new MemoryStream(frame, HeaderSize, frame.Length - HeaderSize, false), Encoding.UTF8);
		}

		public static byte[] MasterAssigned(bool hasSave, string saveName, int saveSize)
		{
			return Build(RelayFrameType.MasterAssigned, w =>
			{
				w.Write(Version);
				w.Write(hasSave);
				w.Write(saveName ?? string.Empty);
				w.Write(saveSize);
			});
		}

		public static byte[] ServerInfo(ulong sessionId, int players, int maxPlayers) => Build(RelayFrameType.ServerInfo, w =>
		{
			w.Write(sessionId);
			w.Write(players);
			w.Write(maxPlayers);
		});

		public static bool TryReadServerInfo(byte[] frame, out ulong sessionId, out int players, out int maxPlayers)
		{
			sessionId = 0;
			players = maxPlayers = 0;
			if (frame.Length != HeaderSize + 16)
				return false;
			sessionId = BitConverter.ToUInt64(frame, HeaderSize);
			players = BitConverter.ToInt32(frame, HeaderSize + 8);
			maxPlayers = BitConverter.ToInt32(frame, HeaderSize + 12);
			return players > 0 && maxPlayers > 0;
		}

		public static byte[] HostLost(bool keepWorld) => Build(RelayFrameType.HostLost, w => w.Write(keepWorld));

		public static bool KeepsWorld(byte[] frame) => frame.Length > HeaderSize && frame[HeaderSize] == 1;

		public static byte[] SaveStored(int id) => Build(RelayFrameType.SaveStored, w => w.Write(id));

		public static byte[] DeliverSave(ulong peerId, int id) => Build(RelayFrameType.DeliverSave, w =>
		{
			w.Write(peerId);
			w.Write(id);
		});

		public static byte[] HostSettings(int hardSyncInterval, bool pauseOnDisconnect, int tickRate) => Build(RelayFrameType.HostSettings, w =>
		{
			w.Write(hardSyncInterval);
			w.Write(pauseOnDisconnect);
			w.Write(tickRate);
		});

		public static (int hardSyncInterval, bool pauseOnDisconnect, int tickRate) ReadHostSettings(byte[] frame)
		{
			using var reader = ReadBody(frame);
			return (reader.ReadInt32(), reader.ReadBoolean(), reader.ReadInt32());
		}

		public const int UploadTestParts = 16;

		public static byte[] UploadTestPart() => Build(RelayFrameType.UploadTest, w => w.Write(new byte[SaveChunkBytes]));

		public static byte[] RestartWarning(int minutes) => Build(RelayFrameType.RestartWarning, w => w.Write(minutes));

		// The join password uses the same proof as the admin login, under its own frame types
		public static byte[] As(this byte[] frame, RelayFrameType type)
		{
			frame[4] = (byte)type;
			return frame;
		}

		public static byte[] Signal(RelayFrameType type) => Build(type);

		public const int MaxRequestedMods = 64;

		// Mods that are not in the Workshop, asked from the host by a player who lacks them
		public static byte[] ModRequest(ulong peerId, IReadOnlyCollection<string> staticIds) => Build(RelayFrameType.ModRequest, w =>
		{
			w.Write(peerId);
			w.Write(Math.Min(staticIds.Count, MaxRequestedMods));
			foreach (string id in staticIds.Take(MaxRequestedMods))
				w.Write(id);
		});

		public static bool TryReadModRequest(byte[] frame, out ulong peerId, out List<string> staticIds)
		{
			peerId = 0;
			staticIds = new List<string>();
			try
			{
				using var reader = ReadBody(frame);
				peerId = reader.ReadUInt64();
				int count = reader.ReadInt32();
				if (count < 0 || count > MaxRequestedMods)
					return false;
				for (int i = 0; i < count; i++)
					staticIds.Add(reader.ReadString());
				return true;
			}
			catch (Exception ex) when (ex is IOException || ex is FormatException || ex is ArgumentException)
			{
				return false;
			}
		}

		public static byte[] PeerEvent(RelayFrameType type, ulong peerId) => Build(type, w => w.Write(peerId));

		public static byte[] PeerData(RelayFrameType type, ulong peerId, byte[] payload, int count)
		{
			return Build(type, w =>
			{
				w.Write(peerId);
				w.Write(payload, 0, count);
			});
		}

		public static byte[] PeerData(RelayFrameType type, ulong peerId, byte[] payload) => PeerData(type, peerId, payload, payload.Length);

		public static bool TryReadPeerData(byte[] frame, out ulong peerId, out byte[] payload)
		{
			peerId = 0;
			payload = Array.Empty<byte>();
			if (frame.Length < PeerHeaderSize)
				return false;

			peerId = BitConverter.ToUInt64(frame, HeaderSize);
			payload = new byte[frame.Length - PeerHeaderSize];
			Buffer.BlockCopy(frame, PeerHeaderSize, payload, 0, payload.Length);
			return true;
		}

		public static IEnumerable<byte[]> SaveFrames(string name, byte[] data, int id = 1, RelaySaveKind kind = RelaySaveKind.Colony)
		{
			yield return Build(RelayFrameType.SaveBegin, w =>
			{
				w.Write(id);
				w.Write(data.Length);
				w.Write((byte)kind);
				w.Write(name ?? string.Empty);
			});

			for (int offset = 0; offset < data.Length; offset += SaveChunkBytes)
			{
				int start = offset;
				int length = Math.Min(SaveChunkBytes, data.Length - start);
				yield return Build(RelayFrameType.SaveData, w =>
				{
					w.Write(id);
					w.Write(data.Length);
					w.Write(start);
					w.Write(data, start, length);
				});
			}
		}

		public static string Plain(string? text)
		{
			var result = new StringBuilder();
			foreach (char c in text ?? string.Empty)
			{
				if (!char.IsControl(c) && c != '<' && c != '>')
					result.Append(c);
				if (result.Length >= MaxNameLength)
					break;
			}
			return result.ToString().Trim();
		}

		public static string SanitizeColonyName(string? name)
		{
			var result = new StringBuilder();
			foreach (char c in name ?? string.Empty)
			{
				if (c < 32 || "<>:\"/\\|?*".IndexOf(c) >= 0)
					continue;
				result.Append(c);
				if (result.Length >= MaxNameLength)
					break;
			}

			string cleaned = result.ToString().Trim().Trim('.').Trim();
			return cleaned.Length == 0 ? "Dedicated Colony" : cleaned;
		}

		public sealed class Hello
		{
			public ulong InstanceToken;
			public int ProtocolVersion = Version;
			public int Score;
			public string Name = string.Empty;
			public ulong DiscordId;
			public string DiscordName = string.Empty;
			public List<string> ActiveDlcIds = new List<string>();
			public List<string> OwnedDlcIds = new List<string>();

			public byte[] ToBytes()
			{
				using var ms = new MemoryStream();
				using (var writer = new BinaryWriter(ms, Encoding.UTF8, true))
				{
					writer.Write(InstanceToken);
					writer.Write(ProtocolVersion);
					WriteList(writer, ActiveDlcIds);
					WriteList(writer, OwnedDlcIds);
					writer.Write(Score);
					writer.Write(CleanName(Name));
					writer.Write(DiscordId);
					writer.Write(CleanName(DiscordName));
				}
				return ms.ToArray();
			}

			public static bool TryParse(byte[] bytes, out Hello hello)
			{
				hello = new Hello();
				try
				{
					using var reader = new BinaryReader(new MemoryStream(bytes, false), Encoding.UTF8);
					hello.InstanceToken = reader.ReadUInt64();
					hello.ProtocolVersion = reader.ReadInt32();
					if (!TryReadList(reader, hello.ActiveDlcIds) || !TryReadList(reader, hello.OwnedDlcIds))
						return false;
					hello.Score = Math.Max(0, Math.Min(reader.ReadInt32(), 10_000_000));
					hello.Name = CleanName(reader.ReadString());
					hello.DiscordId = reader.ReadUInt64();
					hello.DiscordName = CleanName(reader.ReadString());
					return true;
				}
				catch (IOException)
				{
					return false;
				}
				catch (FormatException)
				{
					return false;
				}
			}

			private static string CleanName(string? name)
			{
				var cleaned = new StringBuilder();
				foreach (char c in name ?? string.Empty)
				{
					if (!char.IsControl(c) && c != '<' && c != '>')
						cleaned.Append(c);
					if (cleaned.Length >= 48)
						break;
				}
				return cleaned.ToString().Trim();
			}

			private static void WriteList(BinaryWriter writer, List<string> values)
			{
				int count = Math.Min(values.Count, MaxDlcEntries);
				writer.Write(count);
				for (int i = 0; i < count; i++)
					writer.Write(values[i] ?? string.Empty);
			}

			private static bool TryReadList(BinaryReader reader, List<string> target)
			{
				int count = reader.ReadInt32();
				if (count < 0 || count > MaxDlcEntries)
					return false;
				for (int i = 0; i < count; i++)
					target.Add(reader.ReadString());
				return true;
			}
		}
	}

	public sealed class ManageInfoFrame
	{
		public string ServerName = string.Empty;
		public string Colony = string.Empty;
		public int Cycle;
		public int Players;
		public int MaxPlayers;
		public bool HasPassword;
		public bool NeedsJoinPassword;

		public byte[] ToBytes() => RelayProtocol.Build(RelayFrameType.ManageInfo, w =>
		{
			w.Write(ServerName);
			w.Write(Colony);
			w.Write(Cycle);
			w.Write(Players);
			w.Write(MaxPlayers);
			w.Write(HasPassword);
			w.Write(NeedsJoinPassword);
		});

		public static bool TryParse(byte[] frame, out ManageInfoFrame info)
		{
			info = new ManageInfoFrame();
			try
			{
				using var reader = RelayProtocol.ReadBody(frame);
				info.ServerName = RelayProtocol.Plain(reader.ReadString());
				info.Colony = RelayProtocol.Plain(reader.ReadString());
				info.Cycle = reader.ReadInt32();
				info.Players = reader.ReadInt32();
				info.MaxPlayers = reader.ReadInt32();
				info.HasPassword = reader.ReadBoolean();
				info.NeedsJoinPassword = reader.ReadBoolean();
				return true;
			}
			catch (Exception ex) when (ex is IOException || ex is FormatException)
			{
				return false;
			}
		}
	}

	public enum RelayRejectCode
	{
		Other = 0,
		ServerFull = 1,
		HostLoading = 2,
		EnableSpacedOut = 3,
		NeedsSpacedOut = 4,
		DisableSpacedOut = 5,
		MissingDlc = 6,
		DlcPolicy = 7,
		Mods = 8,
		Kicked = 9,
		Restored = 10,
		ServerStopped = 11,
		Version = 12,
		Banned = 13,
		NotWhitelisted = 14,
		NeedsDiscord = 15,
		JoinPassword = 16,
		JoinLocked = 17,
		Restarting = 18,
	}

	public enum RelayFrameType : byte
	{
		MasterAssigned = 1,
		HostReady = 2,
		PeerJoined = 3,
		PeerLeft = 4,
		FromPeer = 5,
		ToPeer = 6,
		KickPeer = 7,
		SaveRequest = 8,
		SaveBegin = 9,
		SaveData = 10,
		HostAborted = 11,
		SaveStored = 12,
		HostLost = 13,
		HostChanged = 14,
		HandOver = 15,
		HandedOver = 16,
		ColonyMods = 17,
		ModsReply = 18,
		AdminHello = 19,
		AdminChallenge = 20,
		AdminLogin = 21,
		AdminResult = 22,
		AdminRequest = 23,
		AdminReply = 24,
		SaveNow = 25,
		ServerInfo = 26,
		DeliverSave = 27,
		DeliverFailed = 28,
		PlayersBack = 29,
		ReloadRequired = 30,
		HostCrashed = 31,
		ManageInfo = 33,
		HostSettings = 34,
		JoinChallenge = 35,
		JoinProof = 36,
		RestartWarning = 37,
		UploadTest = 38,
		ModRequest = 39,
		ModData = 40,

		// Asks for the colony's mod list without joining, answered with ColonyMods
		ModList = 41,
	}

	public enum RelaySaveKind : byte
	{
		Colony = 0,
		FromHost = 1,
		ForTakeover = 2,
		Upload = 3,
		Download = 4,
		Mods = 5,
	}

	public sealed class RelaySaveAssembler
	{
		private readonly int _maxBytes;
		private byte[]? _buffer;
		private bool[] _parts = Array.Empty<bool>();
		private string _name = string.Empty;
		private bool _begun;
		private int _received;
		private int _done;

		public RelaySaveAssembler(int maxBytes)
		{
			_maxBytes = maxBytes;
		}

		public bool InProgress => _buffer != null;
		public int Id { get; private set; }
		public RelaySaveKind Kind { get; private set; }
		public System.DateTime LastProgressUtc { get; private set; }

		public void Reset()
		{
			_buffer = null;
			_parts = Array.Empty<bool>();
			_name = string.Empty;
			_begun = false;
			_received = 0;
		}

		public bool Accept(byte[] frame, out string name, out byte[] data)
		{
			name = string.Empty;
			data = Array.Empty<byte>();

			try
			{
				RelayFrameType type = RelayProtocol.TypeOf(frame);
				if (type != RelayFrameType.SaveBegin && type != RelayFrameType.SaveData)
					return false;

				using var reader = RelayProtocol.ReadBody(frame);
				int id = reader.ReadInt32();
				int size = reader.ReadInt32();
				if (id <= _done || id < Id || size <= 0 || size > _maxBytes)
					return false;

				if (id != Id || _buffer == null)
				{
					Reset();
					Id = id;
					_buffer = new byte[size];
					_parts = new bool[(size + RelayProtocol.SaveChunkBytes - 1) / RelayProtocol.SaveChunkBytes];
				}
				else if (_buffer.Length != size)
				{
					return false;
				}

				if (type == RelayFrameType.SaveBegin)
				{
					Kind = (RelaySaveKind)reader.ReadByte();
					_name = RelayProtocol.SanitizeColonyName(reader.ReadString());
					_begun = true;
				}
				else
				{
					int offset = reader.ReadInt32();
					int length = (int)(reader.BaseStream.Length - reader.BaseStream.Position);
					int part = offset / RelayProtocol.SaveChunkBytes;
					if (offset < 0 || offset % RelayProtocol.SaveChunkBytes != 0 || part >= _parts.Length || _parts[part]
						|| length != Math.Min(RelayProtocol.SaveChunkBytes, size - offset))
						return false;

					reader.Read(_buffer, offset, length);
					_parts[part] = true;
					_received += length;
				}

				LastProgressUtc = System.DateTime.UtcNow;
				if (!_begun || _received < size)
					return false;

				name = _name;
				data = _buffer;
				_done = id;
				Reset();
				return true;
			}
			catch (IOException)
			{
				return false;
			}
			catch (FormatException)
			{
				return false;
			}
		}
	}
}
