using ONI_Together.Misc;
using Shared.Profiling;
using System.IO;
using UnityEngine;

namespace ONI_Together.Networking.Packets.Tools.Mop
{
	public class MopToolPacket : DragToolPacket
	{
		public bool HasOwner { get; set; }
		public ulong OwnerId { get; set; }
		public Color OwnerColor { get; set; } = Color.white;

		public static bool HadTargetBefore { get; private set; }
		public static bool HasIncomingOwner { get; private set; }
		public static ulong IncomingOwnerId { get; private set; }
		public static Color IncomingOwnerColor { get; private set; } = Color.white;

		public MopToolPacket()
		{
			using var _ = Profiler.Scope();

			ToolInstance = MopTool.Instance;
			ToolMode     = DragToolMode.OnDragTool;
		}

		public override void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();

			base.Serialize(writer);
			writer.Write(HasOwner);
			writer.Write(OwnerId);
			writer.Write(OwnerColor);
		}

		public override void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();

			base.Deserialize(reader);
			HasOwner = reader.ReadBoolean();
			OwnerId = reader.ReadUInt64();
			OwnerColor = reader.ReadColor();
		}

		public override void OnDispatched()
		{
			using var _ = Profiler.Scope();

			HadTargetBefore = Grid.IsValidCell(cell) && Grid.Objects[cell, 8] != null;
			HasIncomingOwner = HasOwner;
			IncomingOwnerId = OwnerId;
			IncomingOwnerColor = OwnerColor;
			try
			{
				base.OnDispatched();
			}
			finally
			{
				HadTargetBefore = false;
				HasIncomingOwner = false;
				IncomingOwnerId = 0;
				IncomingOwnerColor = Color.white;
			}
		}
	}
}
