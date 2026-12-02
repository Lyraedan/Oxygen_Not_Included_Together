#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Shared.Networking.Dedicated
{
	public enum ModCheckMode : byte
	{
		Off = 0,
		Warn = 1,
		Strict = 2,
	}

	public sealed class RelayMod
	{
		public string StaticId = string.Empty;
		public ulong SteamId;
		public string Title = string.Empty;
		public string Version = string.Empty;

		public bool Matches(RelayMod other)
		{
			return (SteamId != 0 && SteamId == other.SteamId)
				|| (StaticId.Length > 0 && string.Equals(StaticId, other.StaticId, StringComparison.Ordinal));
		}
	}

	public sealed class RelayModDiff
	{
		public List<RelayMod> Missing = new List<RelayMod>();
		public List<RelayMod> Extra = new List<RelayMod>();

		public bool IsEmpty => Missing.Count == 0 && Extra.Count == 0;

		public bool MayJoin(ModCheckMode mode) => mode != ModCheckMode.Strict || IsEmpty;

		public bool MayHost(ModCheckMode mode) => mode == ModCheckMode.Off || (Missing.Count == 0 && MayJoin(mode));
	}

	public static class RelayMods
	{
		public const int MaxMods = 1024;
		private const int MaxText = 256;

		public static RelayModDiff Compare(IReadOnlyCollection<RelayMod> required, IReadOnlyCollection<RelayMod> actual, IReadOnlyCollection<string> ignored)
		{
			bool Counts(RelayMod mod) => !ignored.Contains(mod.StaticId) && !(mod.SteamId != 0 && ignored.Contains(mod.SteamId.ToString()));

			return new RelayModDiff
			{
				Missing = required.Where(r => Counts(r) && !actual.Any(r.Matches)).ToList(),
				Extra = actual.Where(a => Counts(a) && !required.Any(a.Matches)).ToList(),
			};
		}

		internal static string Cut(string? text)
		{
			text ??= string.Empty;
			return text.Length <= MaxText ? text : text.Substring(0, MaxText);
		}

		internal static void Write(BinaryWriter writer, IReadOnlyCollection<RelayMod> mods)
		{
			writer.Write(Math.Min(mods.Count, MaxMods));
			foreach (RelayMod mod in mods.Take(MaxMods))
			{
				writer.Write(Cut(mod.StaticId));
				writer.Write(mod.SteamId);
				writer.Write(Cut(mod.Title));
				writer.Write(Cut(mod.Version));
			}
		}

		internal static List<RelayMod> Read(BinaryReader reader)
		{
			int count = reader.ReadInt32();
			if (count < 0 || count > MaxMods)
				throw new IOException("Invalid mod count.");

			var mods = new List<RelayMod>();
			for (int i = 0; i < count; i++)
			{
				mods.Add(new RelayMod
				{
					StaticId = Cut(reader.ReadString()),
					SteamId = reader.ReadUInt64(),
					Title = Cut(reader.ReadString()),
					Version = Cut(reader.ReadString()),
				});
			}
			return mods;
		}
	}

	public sealed class ColonyModsFrame
	{
		public ModCheckMode Mode;
		public bool MustHost;
		public bool Known;
		public List<string> Ignored = new List<string>();
		public List<RelayMod> Mods = new List<RelayMod>();

		// Mods a player who lacks them can download from the server
		public List<string> Offered = new List<string>();

		public byte[] ToBytes()
		{
			return RelayProtocol.Build(RelayFrameType.ColonyMods, w =>
			{
				w.Write((byte)Mode);
				w.Write(MustHost);
				w.Write(Known);
				w.Write(Math.Min(Ignored.Count, RelayMods.MaxMods));
				foreach (string id in Ignored.Take(RelayMods.MaxMods))
					w.Write(RelayMods.Cut(id));
				RelayMods.Write(w, Mods);
				w.Write(Math.Min(Offered.Count, RelayMods.MaxMods));
				foreach (string id in Offered.Take(RelayMods.MaxMods))
					w.Write(RelayMods.Cut(id));
			});
		}

		public static bool TryParse(byte[] data, out ColonyModsFrame frame)
		{
			frame = new ColonyModsFrame();
			try
			{
				using var reader = RelayProtocol.ReadBody(data);
				frame.Mode = (ModCheckMode)reader.ReadByte();
				frame.MustHost = reader.ReadBoolean();
				frame.Known = reader.ReadBoolean();
				int count = reader.ReadInt32();
				if (count < 0 || count > RelayMods.MaxMods)
					return false;
				for (int i = 0; i < count; i++)
					frame.Ignored.Add(reader.ReadString());
				frame.Mods = RelayMods.Read(reader);
				int offered = reader.ReadInt32();
				if (offered < 0 || offered > RelayMods.MaxMods)
					return false;
				for (int i = 0; i < offered; i++)
					frame.Offered.Add(reader.ReadString());
				return true;
			}
			catch (Exception ex) when (ex is IOException || ex is FormatException || ex is ArgumentException)
			{
				return false;
			}
		}
	}

	public static class ModsReplyFrame
	{
		public static byte[] Build(IReadOnlyCollection<RelayMod> mods) => RelayProtocol.Build(RelayFrameType.ModsReply, w => RelayMods.Write(w, mods));

		public static bool TryParse(byte[] data, out List<RelayMod> mods)
		{
			mods = new List<RelayMod>();
			try
			{
				using var reader = RelayProtocol.ReadBody(data);
				mods = RelayMods.Read(reader);
				return true;
			}
			catch (Exception ex) when (ex is IOException || ex is FormatException || ex is ArgumentException)
			{
				return false;
			}
		}
	}
}
