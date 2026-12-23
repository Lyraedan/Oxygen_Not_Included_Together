using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Shared.OxySync;

namespace ONI_Together.Networking.OxySync.Codecs.Reconciliation
{
	internal sealed class PresenceWorldManifestCodec : ICodec<PresenceWorldManifest>
	{
		public static readonly PresenceWorldManifestCodec Instance = new PresenceWorldManifestCodec();

		private const byte CurrentVersion = 1;

		public byte[] Encode(PresenceWorldManifest manifest)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
			writer.Write(CurrentVersion);
			writer.Write(manifest?.Revision ?? 0);
			var worlds = manifest?.Worlds ?? new List<PresenceWorldEntry>();
			worlds.Sort((a, b) => a.WorldId.CompareTo(b.WorldId));
			int count = Math.Min(worlds.Count, PresenceCodecFormat.MaxWorlds);
			writer.Write(count);
			for (int i = 0; i < count; i++)
			{
				writer.Write(worlds[i].WorldId);
				writer.Write(worlds[i].Hash);
			}
			return stream.ToArray();
		}

		public bool TryDecode(byte[] data, out PresenceWorldManifest manifest)
		{
			manifest = null;
			if (!PresenceCodecFormat.IsPlausible(data))
				return false;
			try
			{
				using var stream = new MemoryStream(data, false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);
				if (reader.ReadByte() != CurrentVersion)
					return false;
				int revision = reader.ReadInt32();
				int count = PresenceCodecFormat.ReadCount(reader, PresenceCodecFormat.MaxWorlds);
				if (revision < 0 || count < 0)
					return false;
				var result = new PresenceWorldManifest { Revision = revision };
				for (int i = 0; i < count; i++)
				{
					result.Worlds.Add(new PresenceWorldEntry
					{
						WorldId = reader.ReadInt32(),
						Hash = reader.ReadUInt64(),
					});
				}
				if (stream.Position != stream.Length)
					return false;
				manifest = result;
				return true;
			}
			catch (Exception)
			{
				manifest = null;
				return false;
			}
		}
	}
}
