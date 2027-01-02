using KSerialization;
using ONI_Together.Networking.Orders;
using ONI_Together.Networking.Packets.Tools.Dig;
using ONI_Together.Networking.Packets.Tools.Mop;
using System.IO;
using System.Text;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class PlanningOrderTests
	{
		[UnitTest(name: "Planning order owner survives KSerialization round-trip", category: "Sync")]
		public static UnitTestResult OwnerSerializationRoundTrip()
		{
			ulong ownerId = 76561198000000001UL;
			Color ownerColor = new Color(0.25f, 0.5f, 0.75f, 1f);

			GameObject sourceObject = new GameObject("PlanningOrderOwnerTest");
			GameObject copyObject = new GameObject("PlanningOrderOwnerCopyTest");
			try
			{
				var source = sourceObject.AddComponent<PlanningOrderOwner>();
				source.SetOwner(ownerId, ownerColor);

				byte[] bytes;
				using (var stream = new MemoryStream())
				{
					using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
						Serializer.Serialize(source, writer);
					bytes = stream.ToArray();
				}

				var copy = copyObject.AddComponent<PlanningOrderOwner>();
				if (!Deserializer.Deserialize(copy, new FastReader(bytes)))
					return UnitTestResult.Fail("PlanningOrderOwner failed to deserialize");
				if (!copy.HasOwner || copy.OwnerId != ownerId)
					return UnitTestResult.Fail("Planning order owner id was not preserved");
				if (!copy.TryResolveColor(out Color resolved) || resolved != ownerColor)
					return UnitTestResult.Fail("Planning order saved color was not preserved");
			}
			finally
			{
				Object.DestroyImmediate(sourceObject);
				Object.DestroyImmediate(copyObject);
			}

			return UnitTestResult.Pass("Planning order owner serialization round-trips");
		}

		[UnitTest(name: "Planning order without owner falls back to no tint", category: "Sync")]
		public static UnitTestResult UnownedOrderHasNoColor()
		{
			GameObject go = new GameObject("PlanningOrderOwnerUnownedTest");
			try
			{
				var owner = go.AddComponent<PlanningOrderOwner>();
				if (owner.HasOwner)
					return UnitTestResult.Fail("New planning order should not have an owner");
				if (owner.TryResolveColor(out _))
					return UnitTestResult.Fail("Unowned planning order should not resolve a tint color");
			}
			finally
			{
				Object.DestroyImmediate(go);
			}

			return UnitTestResult.Pass("Unowned planning order uses no tint");
		}

		[UnitTest(name: "Diggable packet round-trips planning owner", category: "Sync")]
		public static UnitTestResult DiggablePacketOwnerRoundTrip()
		{
			ulong ownerId = 76561198000000002UL;
			Color ownerColor = new Color(0.9f, 0.2f, 0.1f, 1f);
			var original = new DiggablePacket(1234, 3)
			{
				HasOwner = true,
				OwnerId = ownerId,
				OwnerColor = ownerColor,
			};

			byte[] bytes;
			using (var stream = new MemoryStream())
			{
				using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
					original.Serialize(writer);
				bytes = stream.ToArray();
			}

			var copy = new DiggablePacket();
			copy.Deserialize(new BinaryReader(new MemoryStream(bytes), Encoding.UTF8));
			if (!copy.HasOwner || copy.OwnerId != ownerId || copy.OwnerColor != ownerColor)
				return UnitTestResult.Fail("Diggable packet planning owner did not round-trip");

			return UnitTestResult.Pass("Diggable packet round-trips planning owner");
		}

		[UnitTest(name: "Mop packet round-trips planning owner", category: "Sync")]
		public static UnitTestResult MopPacketOwnerRoundTrip()
		{
			ulong ownerId = 76561198000000003UL;
			Color ownerColor = new Color(0.2f, 0.8f, 0.3f, 1f);
			var original = new MopToolPacket
			{
				cell = 42,
				distFromOrigin = 2,
				HasOwner = true,
				OwnerId = ownerId,
				OwnerColor = ownerColor,
			};

			byte[] bytes;
			using (var stream = new MemoryStream())
			{
				using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
					original.Serialize(writer);
				bytes = stream.ToArray();
			}

			var copy = new MopToolPacket();
			copy.Deserialize(new BinaryReader(new MemoryStream(bytes), Encoding.UTF8));
			if (!copy.HasOwner || copy.OwnerId != ownerId || copy.OwnerColor != ownerColor
				|| copy.cell != 42 || copy.distFromOrigin != 2)
				return UnitTestResult.Fail("Mop packet planning owner did not round-trip");

			return UnitTestResult.Pass("Mop packet round-trips planning owner");
		}
	}
}
