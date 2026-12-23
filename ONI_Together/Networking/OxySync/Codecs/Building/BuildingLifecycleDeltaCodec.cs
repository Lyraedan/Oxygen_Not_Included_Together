using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Shared.OxySync;

namespace ONI_Together.Networking.OxySync.Codecs.Building
{
	internal sealed class BuildingLifecycleDeltaCodec : ICodec<BuildingLifecycleDelta>
	{
		public static readonly BuildingLifecycleDeltaCodec Instance = new BuildingLifecycleDeltaCodec();

		private const byte CurrentVersion = 1;

		public byte[] Encode(BuildingLifecycleDelta delta)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			writer.Write(CurrentVersion);
			writer.Write(delta?.Revision ?? 0);

			var ops = delta?.Ops ?? new List<BuildingLifecycleOp>();
			int count = Math.Min(ops.Count, BuildingLifecycleFieldFormat.MaxEntryCount);
			writer.Write(count);
			for (int i = 0; i < count; i++)
				BuildingLifecycleFieldFormat.WriteOp(writer, ops[i]);

			return stream.ToArray();
		}

		public bool TryDecode(byte[] data, out BuildingLifecycleDelta delta)
		{
			delta = null;
			if (!BuildingLifecycleFieldFormat.IsPlausibleBlob(data))
				return false;

			try
			{
				using var stream = new MemoryStream(data, false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);

				if (reader.ReadByte() != CurrentVersion)
					return false;

				int revision = reader.ReadInt32();
				if (revision < 0)
					return false;

				int count = BuildingLifecycleFieldFormat.ReadCount(reader, BuildingLifecycleFieldFormat.MaxEntryCount);
				if (count < 0)
					return false;

				var result = new BuildingLifecycleDelta { Revision = revision };
				for (int i = 0; i < count; i++)
				{
					if (!BuildingLifecycleFieldFormat.TryReadOp(reader, out var op))
						return false;
					result.Ops.Add(op);
				}

				if (stream.Position != stream.Length)
					return false;

				delta = result;
				return true;
			}
			catch (Exception)
			{
				delta = null;
				return false;
			}
		}
	}
}
