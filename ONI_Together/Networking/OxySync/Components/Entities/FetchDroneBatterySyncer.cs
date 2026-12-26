using KSerialization;

namespace ONI_Together.Networking.OxySync.Components
{
	[SkipSaveFileSerialization]
	public class FetchDroneBatterySyncer : RobotStorageSyncer
	{
		protected override Storage ResolveStorage()
		{
			foreach (var storage in GetComponents<Storage>())
			{
				if (storage.storageID == GameTags.ChargedPortableBattery)
					return storage;
			}
			return null;
		}

		protected override void OnStorageRebuilt()
		{
			var smi = gameObject.GetSMI<RobotElectroBankMonitor.Instance>();
			if (smi == null)
				return;
			// the old one is only destroyed at the end of the frame
			smi.electrobank = null;
			smi.ElectroBankStorageChange();
		}
	}
}
