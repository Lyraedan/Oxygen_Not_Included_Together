using System.Collections.Generic;

namespace ONI_Together.Networking.OxySync.Codecs.Research
{
	internal sealed class ResearchProgressSnapshot
	{
		public Dictionary<string, float> GlobalPoints = new Dictionary<string, float>();
		public List<ResearchTechProgress> TechProgress = new List<ResearchTechProgress>();
	}
}
