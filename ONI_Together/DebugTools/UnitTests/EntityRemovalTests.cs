using System.IO;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.World;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class EntityRemovalTests
	{
		[UnitTest(name: "EntityRemovalPacket: serialization roundtrip", category: "Networking")]
		public static UnitTestResult PacketRoundtrip()
		{
			var original = new EntityRemovalPacket { NetId = 123456789 };
			using var ms = new MemoryStream();
			using var writer = new BinaryWriter(ms);
			original.Serialize(writer);
			ms.Position = 0;
			using var reader = new BinaryReader(ms);
			var copy = new EntityRemovalPacket();
			copy.Deserialize(reader);
			if (copy.NetId != original.NetId)
				return UnitTestResult.Fail($"NetId mismatch: {copy.NetId} != {original.NetId}");
			return UnitTestResult.Pass("EntityRemovalPacket roundtrip OK");
		}

		[UnitTest(name: "EntityRemovalPacket: sends immediately", category: "Networking")]
		public static UnitTestResult SendsImmediately()
		{
			if (typeof(Shared.Interfaces.Networking.IBulkablePacket).IsAssignableFrom(typeof(EntityRemovalPacket)))
				return UnitTestResult.Fail("EntityRemovalPacket should not depend on bulk flushing");

			return UnitTestResult.Pass("EntityRemovalPacket dispatches immediately");
		}

		[UnitTest(name: "EntityRemovalPacket: ignores missing entity on client", category: "Networking")]
		public static UnitTestResult IgnoresMissingEntity()
		{
			bool oldIsHost = MultiplayerSession.IsHost;
			try
			{
				MultiplayerSession.IsHost = false;
				new EntityRemovalPacket { NetId = -1 }.OnDispatched();
				return UnitTestResult.Pass("Missing entity removal is ignored without throwing");
			}
			finally
			{
				MultiplayerSession.IsHost = oldIsHost;
			}
		}
	}
}
