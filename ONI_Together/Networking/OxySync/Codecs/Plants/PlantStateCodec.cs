using System;
using System.IO;
using System.Text;
using Shared.OxySync;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Codecs.Plants
{
	internal sealed class PlantStateCodec : ICodec<PlantStateData>
	{
		public static readonly PlantStateCodec Instance = new PlantStateCodec();

		private const byte Version = 1;
		private const int MaxStateFlags = 0x3F;

		private const byte FlagWilting = 1 << 0;
		private const byte FlagHarvestWhenReady = 1 << 1;
		private const byte FlagMarkedForHarvest = 1 << 2;
		private const byte FlagCanBeHarvested = 1 << 3;
		private const byte FlagMarkedForUproot = 1 << 4;

		public byte[] Encode(PlantStateData state)
		{
			using var _ = Profiler.Scope();
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			writer.Write(Version);
			WriteFields(writer, state);
			return stream.ToArray();
		}

		public bool TryDecode(byte[] blob, out PlantStateData state)
		{
			using var _ = Profiler.Scope();
			state = default;
			if (blob == null || blob.Length < 5)
				return false;

			try
			{
				using var stream = new MemoryStream(blob, false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);
				if (reader.ReadByte() != Version)
					return false;

				return TryReadFields(reader, out state);
			}
			catch (Exception)
			{
				state = default;
				return false;
			}
		}

		internal static void WriteFields(BinaryWriter writer, PlantStateData state)
		{
			writer.Write(state.Maturity);
			writer.Write(state.OldAge);
			byte flags = 0;
			if (state.IsWilting) flags |= FlagWilting;
			if (state.HarvestWhenReady) flags |= FlagHarvestWhenReady;
			if (state.MarkedForHarvest) flags |= FlagMarkedForHarvest;
			if (state.CanBeHarvested) flags |= FlagCanBeHarvested;
			if (state.IsMarkedForUproot) flags |= FlagMarkedForUproot;
			writer.Write(flags);
		}

		internal static bool TryReadFields(BinaryReader reader, out PlantStateData state)
		{
			state = default;
			state.Maturity = reader.ReadSingle();
			state.OldAge = reader.ReadSingle();
			byte flags = reader.ReadByte();
			if ((flags & ~MaxStateFlags) != 0)
				return false;
			state.IsWilting = (flags & FlagWilting) != 0;
			state.HarvestWhenReady = (flags & FlagHarvestWhenReady) != 0;
			state.MarkedForHarvest = (flags & FlagMarkedForHarvest) != 0;
			state.CanBeHarvested = (flags & FlagCanBeHarvested) != 0;
			state.IsMarkedForUproot = (flags & FlagMarkedForUproot) != 0;
			if (float.IsNaN(state.Maturity) || float.IsInfinity(state.Maturity)
				|| float.IsNaN(state.OldAge) || float.IsInfinity(state.OldAge))
				return false;
			state.Maturity = Math.Max(0f, Math.Min(1f, state.Maturity));
			state.OldAge = Math.Max(0f, Math.Min(1f, state.OldAge));
			return true;
		}
	}
}
