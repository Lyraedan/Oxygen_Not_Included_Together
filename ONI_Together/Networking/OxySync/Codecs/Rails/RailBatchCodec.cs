using System.Collections.Generic;
using System.IO;
using System.Text;
using Shared.OxySync;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Codecs.Rails
{
	internal sealed class RailBatchCodec : ICodec<RailBatch>
	{
		public static readonly RailBatchCodec Instance = new RailBatchCodec();

		private const byte Version = 1;
		private const byte FlagReset = 1;
		private const byte FlagLast = 2;
		private const byte MaxDirection = 4;
		private const byte HasItem = 0x80;
		private const int HeaderBytes = 6;
		private const int ItemBytes = 25;
		private const int MaxCellBytes = 10;
		private const int MaxBlobBytes = 64 * 1024;

		public byte[] Encode(RailBatch batch)
		{
			using var _ = Profiler.Scope();
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			writer.Write(Version);
			writer.Write((byte)((batch.Reset ? FlagReset : 0) | (batch.IsLast ? FlagLast : 0)));
			writer.Write((ushort)batch.Items.Count);
			writer.Write((ushort)batch.Cells.Count);
			for (int i = 0; i < batch.Items.Count; i++)
			{
				var item = batch.Items[i];
				writer.Write(item.Id);
				writer.Write(item.PrefabHash);
				writer.Write(item.ElementId);
				writer.Write(item.Mass);
				writer.Write(item.Temperature);
				writer.Write(item.DiseaseIdx);
				writer.Write(item.DiseaseCount);
			}

			// store the distance to the last cell, that is mostly one byte
			int previous = 0;
			for (int i = 0; i < batch.Cells.Count; i++)
			{
				var cell = batch.Cells[i];
				WriteVarInt(writer, cell.Cell - previous);
				previous = cell.Cell;
				writer.Write((byte)(cell.Direction | (cell.ItemId != 0 ? HasItem : 0)));
				if (cell.ItemId != 0)
					writer.Write(cell.ItemId);
			}
			return stream.ToArray();
		}

		public bool TryDecode(byte[] blob, out RailBatch batch)
		{
			using var _ = Profiler.Scope();
			batch = null;
			if (blob == null || blob.Length < HeaderBytes || blob.Length > MaxBlobBytes)
				return false;

			try
			{
				using var stream = new MemoryStream(blob, false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);
				if (reader.ReadByte() != Version)
					return false;
				byte flags = reader.ReadByte();
				var result = new RailBatch
				{
					Reset = (flags & FlagReset) != 0,
					IsLast = (flags & FlagLast) != 0,
				};
				int itemCount = reader.ReadUInt16();
				int cellCount = reader.ReadUInt16();

				for (int i = 0; i < itemCount; i++)
				{
					var item = new RailItem
					{
						Id = reader.ReadInt32(),
						PrefabHash = reader.ReadInt32(),
						ElementId = reader.ReadInt32(),
						Mass = reader.ReadSingle(),
						Temperature = reader.ReadSingle(),
						DiseaseIdx = reader.ReadByte(),
						DiseaseCount = reader.ReadInt32(),
					};
					if (item.Id == 0 || !(item.Mass > 0f) || float.IsInfinity(item.Mass)
						|| !(item.Temperature > 0f) || float.IsInfinity(item.Temperature) || item.DiseaseCount < 0)
						return false;
					result.Items.Add(item);
				}

				int previous = 0;
				for (int i = 0; i < cellCount; i++)
				{
					int step = ReadVarInt(reader);
					if (step < 0 || (i > 0 && step == 0) || step > int.MaxValue - previous)
						return false;
					previous += step;
					byte state = reader.ReadByte();
					var cell = new RailCell { Cell = previous, Direction = (byte)(state & ~HasItem) };
					if (cell.Direction > MaxDirection)
						return false;
					if ((state & HasItem) != 0)
						cell.ItemId = reader.ReadInt32();
					result.Cells.Add(cell);
				}
				if (stream.Position != stream.Length)
					return false;

				batch = result;
				return true;
			}
			catch (EndOfStreamException)
			{
				return false;
			}
		}

		// items first, the cells refer to them
		public static List<RailBatch> Split(List<RailItem> items, List<RailCell> cells, bool reset, int maxBytes)
		{
			cells.Sort((a, b) => a.Cell.CompareTo(b.Cell));
			var parts = new List<RailBatch>();
			var part = new RailBatch { Reset = reset };
			int size = HeaderBytes;
			parts.Add(part);

			void Reserve(int bytes)
			{
				if (size + bytes > maxBytes)
				{
					part = new RailBatch();
					parts.Add(part);
					size = HeaderBytes;
				}
				size += bytes;
			}

			for (int i = 0; i < items.Count; i++)
			{
				Reserve(ItemBytes);
				part.Items.Add(items[i]);
			}
			for (int i = 0; i < cells.Count; i++)
			{
				int step = part.Cells.Count > 0 ? cells[i].Cell - cells[i - 1].Cell : int.MaxValue;
				int cost = VarIntBytes(step) + 1 + (cells[i].ItemId != 0 ? 4 : 0);
				// first cell of a new part, written in full
				if (size + cost > maxBytes)
					cost = MaxCellBytes;
				Reserve(cost);
				part.Cells.Add(cells[i]);
			}
			part.IsLast = true;
			return parts;
		}

		private static int VarIntBytes(int value)
		{
			int bytes = 1;
			while ((value >>= 7) != 0)
				bytes++;
			return bytes;
		}

		private static void WriteVarInt(BinaryWriter writer, int value)
		{
			while (value > 0x7F)
			{
				writer.Write((byte)(value | 0x80));
				value >>= 7;
			}
			writer.Write((byte)value);
		}

		private static int ReadVarInt(BinaryReader reader)
		{
			long value = 0;
			for (int shift = 0; shift < 35; shift += 7)
			{
				byte part = reader.ReadByte();
				value |= (long)(part & 0x7F) << shift;
				if ((part & 0x80) == 0)
					return value <= int.MaxValue ? (int)value : -1;
			}
			return -1;
		}
	}
}
