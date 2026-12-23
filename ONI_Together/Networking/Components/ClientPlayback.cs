using System;
using System.Collections.Generic;
using ONI_Together.DebugTools;
using Shared.OxySync;
using UnityEngine;

namespace ONI_Together.Networking.Components
{
	// A client shows positions a little later than the host made them, so it can glide between them.
	// What the host did at the same moment, like an animation or a door opening, waits here for that delay,
	// so it does not run ahead of the duplicant it belongs to.
	public class ClientPlayback : MonoBehaviour
	{
		private struct Entry
		{
			public double At;
			public long Order;
			public System.Action Run;
		}

		// A wrong clock must not let the list grow without end
		private const int MaxPending = 4096;

		private static readonly List<Entry> Pending = new();
		private static readonly Dictionary<int, double> LastAt = new();
		private static long _order;

		// hostTimestamp: the host's time of the event; clock: the transform it belongs to, null for objects without one (doors)
		public static void Run(int key, long hostTimestamp, NetworkTransform clock, System.Action action)
		{
			double now = NetworkTransform.NowMs;
			double at = clock != null ? clock.LocalPlayTimeMs(hostTimestamp) : NetworkTransform.SharedPlayTimeMs(hostTimestamp);

			// The clock estimate moves a little, an object's events still keep their order
			if (LastAt.TryGetValue(key, out double last) && at < last)
				at = last;
			LastAt[key] = at;

			Pending.Add(new Entry { At = at, Order = _order++, Run = action });
			RunDue(Pending.Count > MaxPending ? double.MaxValue : now);
		}

		public static void Clear()
		{
			Pending.Clear();
			LastAt.Clear();
		}

		private void Update()
		{
			if (Pending.Count > 0)
				RunDue(NetworkTransform.NowMs);
			else if (LastAt.Count > 1024)
				LastAt.Clear();
		}

		private static void RunDue(double now)
		{
			Pending.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : a.Order.CompareTo(b.Order));
			int due = 0;
			while (due < Pending.Count && Pending[due].At <= now)
				due++;
			if (due == 0)
				return;

			var run = Pending.GetRange(0, due);
			Pending.RemoveRange(0, due);
			foreach (var entry in run)
			{
				try
				{
					entry.Run();
				}
				catch (Exception ex)
				{
					DebugConsole.LogWarning($"[ClientPlayback] {ex.Message}");
				}
			}
		}
	}
}
