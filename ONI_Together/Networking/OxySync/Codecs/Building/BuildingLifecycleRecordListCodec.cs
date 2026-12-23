using System.Collections.Generic;
using Shared.OxySync;

namespace ONI_Together.Networking.OxySync.Codecs.Building
{
	internal sealed class BuildingLifecycleRecordListCodec : ICodec<List<BuildingLifecycleRecord>>
	{
		public static readonly BuildingLifecycleRecordListCodec Instance = new BuildingLifecycleRecordListCodec();

		public byte[] Encode(List<BuildingLifecycleRecord> records)
		{
			var snapshot = new BuildingLifecycleSnapshot { Records = records ?? new List<BuildingLifecycleRecord>() };
			return BuildingLifecycleSnapshotCodec.Instance.Encode(snapshot);
		}

		public bool TryDecode(byte[] data, out List<BuildingLifecycleRecord> records)
		{
			if (BuildingLifecycleSnapshotCodec.Instance.TryDecode(data, out var snapshot) && snapshot != null)
			{
				records = snapshot.Records ?? new List<BuildingLifecycleRecord>();
				return true;
			}
			records = null;
			return false;
		}
	}
}
