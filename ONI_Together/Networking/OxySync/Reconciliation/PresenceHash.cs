using System;
using System.Collections.Generic;
using System.Text;

namespace ONI_Together.Networking.OxySync.Reconciliation
{
	internal struct ChunkPresenceHashBuilder
	{
		private const ulong FnvOffset = 14695981039346656037UL;
		private const ulong FnvPrime = 1099511628211UL;

		private ulong _hash;

		public static ChunkPresenceHashBuilder Create()
		{
			return new ChunkPresenceHashBuilder { _hash = FnvOffset };
		}

		public void AddByte(byte value)
		{
			_hash ^= value;
			_hash *= FnvPrime;
		}

		public void AddInt(int value)
		{
			unchecked
			{
				AddByte((byte)value);
				AddByte((byte)(value >> 8));
				AddByte((byte)(value >> 16));
				AddByte((byte)(value >> 24));
			}
		}

		public void AddFloat(float value)
		{
			if (float.IsNaN(value))
				value = 0f;
			var bytes = BitConverter.GetBytes(value);
			for (int i = 0; i < bytes.Length; i++)
				AddByte(bytes[i]);
		}

		public void AddString(string value)
		{
			if (value == null)
			{
				AddInt(-1);
				return;
			}
			AddInt(value.Length);
			var bytes = Encoding.UTF8.GetBytes(value);
			AddInt(bytes.Length);
			for (int i = 0; i < bytes.Length; i++)
				AddByte(bytes[i]);
		}

		public ulong Finish()
		{
			return ChunkPresenceHash.Mix(_hash);
		}
	}

	internal static class ChunkPresenceHash
	{
		public static ulong Mix(ulong value)
		{
			value ^= value >> 30;
			value *= 0xbf58476d1ce4e5b9UL;
			value ^= value >> 27;
			value *= 0x94d049bb133111ebUL;
			value ^= value >> 31;
			return value;
		}

		public static ulong HashChunkKey(ReconChunkKey key)
		{
			var builder = ChunkPresenceHashBuilder.Create();
			builder.AddInt(key.WorldId);
			builder.AddInt(key.ChunkX);
			builder.AddInt(key.ChunkY);
			return builder.Finish();
		}

		public static ulong HashRegionKey(ReconRegionKey key)
		{
			var builder = ChunkPresenceHashBuilder.Create();
			builder.AddInt(key.WorldId);
			builder.AddInt(key.RegionX);
			builder.AddInt(key.RegionY);
			return builder.Finish();
		}

		public static ulong CombineKeyed(IEnumerable<(ulong KeyHash, ulong ValueHash)> entries)
		{
			ulong xor = 0;
			ulong sum = 0;
			int count = 0;
			if (entries != null)
			{
				foreach (var entry in entries)
				{
					ulong mixed = Mix(entry.KeyHash ^ RotateLeft(entry.ValueHash, 23));
					xor ^= mixed;
					sum += entry.ValueHash;
					count++;
				}
			}

			if (count == 0)
				return 0;

			return Mix(xor ^ RotateLeft(sum, 17) ^ (ulong)count);
		}

		private static ulong RotateLeft(ulong value, int bits)
		{
			return (value << bits) | (value >> (64 - bits));
		}
	}
}
