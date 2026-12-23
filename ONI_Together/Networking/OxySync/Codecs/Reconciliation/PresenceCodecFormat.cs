using System.IO;

namespace ONI_Together.Networking.OxySync.Codecs.Reconciliation
{
	internal static class PresenceCodecFormat
	{
		internal const int MaxWorlds = 1024;
		internal const int MaxRegionsPerWorld = 4096;
		internal const int MaxChunksPerRegion = 4;
		internal const int MaxBlobBytes = 1024 * 1024;

		internal static bool IsPlausible(byte[] data)
		{
			return data != null && data.Length > 0 && data.Length <= MaxBlobBytes;
		}

		internal static int ReadCount(BinaryReader reader, int max)
		{
			int count = reader.ReadInt32();
			if (count < 0 || count > max)
				return -1;
			return count;
		}
	}
}
