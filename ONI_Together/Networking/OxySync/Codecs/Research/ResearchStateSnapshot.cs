using System.Collections.Generic;

namespace ONI_Together.Networking.OxySync.Codecs.Research
{
	internal sealed class ResearchStateSnapshot
	{
		public string ActiveTechId = string.Empty;
		public List<string> QueueTechIds = new List<string>();
		public List<string> CompletedTechIds = new List<string>();
		public Dictionary<string, List<string>> UnlockedPoiTechIds = new Dictionary<string, List<string>>();
		public bool UseGlobalPointInventory;
	}
}
