using System;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Orders
{
	internal static class PlanningOrderPresenceHash
	{
		private const ulong FnvOffset = 14695981039346656037UL;
		private const ulong FnvPrime = 1099511628211UL;

		public static ulong HashRecord(PlanningOrderRecord record)
		{
			if (record == null)
				return 0;

			ulong hash = FnvOffset;
			HashInt(ref hash, record.WorldId);
			HashInt(ref hash, record.TargetNetId);
			HashInt(ref hash, record.TargetNetId == 0 ? record.Cell : 0);
			HashByte(ref hash, (byte)record.Kind);
			HashInt(ref hash, record.Flags);
			HashByte(ref hash, record.HasPriority ? (byte)1 : (byte)0);
			HashInt(ref hash, record.PriorityClass);
			HashInt(ref hash, record.PriorityValue);
			HashByte(ref hash, record.HasOwner ? (byte)1 : (byte)0);
			HashULong(ref hash, record.OwnerId);
			HashFloat(ref hash, record.OwnerColor.r);
			HashFloat(ref hash, record.OwnerColor.g);
			HashFloat(ref hash, record.OwnerColor.b);
			HashFloat(ref hash, record.OwnerColor.a);
			return Mix(hash);
		}

		public static ulong HashKey(PlanningOrderKey key)
		{
			ulong hash = FnvOffset;
			HashInt(ref hash, key.WorldId);
			HashInt(ref hash, key.TargetNetId);
			HashInt(ref hash, key.Cell);
			HashByte(ref hash, key.Kind);
			return Mix(hash);
		}

		public static ulong Mix(ulong value)
		{
			value ^= value >> 30;
			value *= 0xbf58476d1ce4e5b9UL;
			value ^= value >> 27;
			value *= 0x94d049bb133111ebUL;
			value ^= value >> 31;
			return value;
		}

		private static void HashByte(ref ulong hash, byte value)
		{
			hash ^= value;
			hash *= FnvPrime;
		}

		private static void HashInt(ref ulong hash, int value)
		{
			unchecked
			{
				HashByte(ref hash, (byte)value);
				HashByte(ref hash, (byte)(value >> 8));
				HashByte(ref hash, (byte)(value >> 16));
				HashByte(ref hash, (byte)(value >> 24));
			}
		}

		private static void HashULong(ref ulong hash, ulong value)
		{
			HashInt(ref hash, unchecked((int)(uint)value));
			HashInt(ref hash, unchecked((int)(uint)(value >> 32)));
		}

		private static void HashFloat(ref ulong hash, float value)
		{
			if (float.IsNaN(value) || float.IsInfinity(value))
				value = 0f;
			var bytes = BitConverter.GetBytes(value);
			for (int i = 0; i < bytes.Length; i++)
				HashByte(ref hash, bytes[i]);
		}
	}

	internal static class PlanningOrderComparer
	{
		public static bool RecordsEqual(PlanningOrderRecord left, PlanningOrderRecord right, bool ignoreCell = false)
		{
			if (ReferenceEquals(left, right))
				return true;
			if (left == null || right == null)
				return false;
			if (left.WorldId != right.WorldId
				|| left.TargetNetId != right.TargetNetId
				|| left.Kind != right.Kind
				|| left.Flags != right.Flags
				|| left.HasPriority != right.HasPriority
				|| left.PriorityClass != right.PriorityClass
				|| left.PriorityValue != right.PriorityValue
				|| left.HasOwner != right.HasOwner
				|| left.OwnerId != right.OwnerId)
				return false;
			if (!ignoreCell && left.Cell != right.Cell)
				return false;
			const float epsilon = 0.0001f;
			return Mathf.Abs(left.OwnerColor.r - right.OwnerColor.r) <= epsilon
				&& Mathf.Abs(left.OwnerColor.g - right.OwnerColor.g) <= epsilon
				&& Mathf.Abs(left.OwnerColor.b - right.OwnerColor.b) <= epsilon
				&& Mathf.Abs(left.OwnerColor.a - right.OwnerColor.a) <= epsilon;
		}

		public static PlanningOrderRecord Clone(PlanningOrderRecord record)
		{
			if (record == null)
				return null;
			return new PlanningOrderRecord
			{
				WorldId = record.WorldId,
				TargetNetId = record.TargetNetId,
				Cell = record.Cell,
				Kind = record.Kind,
				Version = record.Version,
				Flags = record.Flags,
				HasPriority = record.HasPriority,
				PriorityClass = record.PriorityClass,
				PriorityValue = record.PriorityValue,
				HasOwner = record.HasOwner,
				OwnerId = record.OwnerId,
				OwnerColor = record.OwnerColor,
			};
		}
	}
}
