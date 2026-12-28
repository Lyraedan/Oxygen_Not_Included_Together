using System.Collections.Generic;

namespace ONI_Together.Networking.OxySync
{
	/// <summary>
	/// Per-field monotonic revisions for one OxySync behaviour. The host allocates a new
	/// revision for every update it sends; the client accepts only revisions newer than the
	/// last one it applied. Revisions are per behaviour and field, not wall-clock timestamps,
	/// so updates arriving out of order on different channels cannot restore older values.
	/// </summary>
	internal sealed class SyncRevisionTracker
	{
		private readonly Dictionary<int, uint> _next = new Dictionary<int, uint>();
		private readonly Dictionary<int, uint> _applied = new Dictionary<int, uint>();

		public uint Allocate(int fieldHash)
		{
			_next.TryGetValue(fieldHash, out uint current);
			if (current == uint.MaxValue)
				current = 0;
			current++;
			_next[fieldHash] = current;
			return current;
		}

		/// <summary>
		/// Tests whether an incoming revision should be applied and records it when accepted.
		/// Revision 0 means the sender did not stamp the update (legacy/test path) and is accepted.
		/// </summary>
		public bool TryAccept(int fieldHash, uint revision)
		{
			if (revision == 0)
				return true;

			if (_applied.TryGetValue(fieldHash, out uint applied) && revision <= applied)
				return false;

			_applied[fieldHash] = revision;
			return true;
		}

		public bool TryGetApplied(int fieldHash, out uint revision) => _applied.TryGetValue(fieldHash, out revision);

		public void Reset()
		{
			_next.Clear();
			_applied.Clear();
		}
	}
}
