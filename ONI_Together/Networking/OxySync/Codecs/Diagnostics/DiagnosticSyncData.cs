using System.Collections.Generic;

namespace ONI_Together.Networking.OxySync.Codecs.Diagnostics
{
	internal sealed class DiagnosticSyncSnapshot
	{
		public List<DiagnosticSyncRecord> Records { get; set; } = new List<DiagnosticSyncRecord>();
		public List<DiagnosticTrackerSeries> Trackers { get; set; } = new List<DiagnosticTrackerSeries>();
	}

	internal sealed class DiagnosticSyncRecord
	{
		public int WorldId;
		public string DiagnosticId = string.Empty;
		public byte Opinion;
		public string Message = string.Empty;
		public string CurrentValueText = string.Empty;
		public string AverageValueText = string.Empty;
		public int ClickThroughNetId;
		public List<int> ClickThroughNetIds { get; set; } = new List<int>();
	}

	internal sealed class DiagnosticTrackerSeries
	{
		public int WorldId;
		public string TrackerType = string.Empty;
		public List<DiagnosticChartPoint> Points { get; set; } = new List<DiagnosticChartPoint>();
	}

	internal struct DiagnosticChartPoint
	{
		public float Time;
		public float Value;
	}
}
