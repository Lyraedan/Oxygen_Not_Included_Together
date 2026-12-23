using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Shared.OxySync;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Codecs.Diagnostics
{
	internal sealed class DiagnosticSyncCodec : ICodec<DiagnosticSyncSnapshot>
	{
		public static readonly DiagnosticSyncCodec Instance = new DiagnosticSyncCodec();

		private const byte CurrentVersion = 1;
		private const int MaxBlobBytes = 4 * 1024 * 1024;
		private const int MaxRecords = 4096;
		private const int MaxTrackers = 512;
		private const int MaxClickTargets = 64;
		private const int MaxChartPoints = 128;

		public byte[] Encode(DiagnosticSyncSnapshot snapshot)
		{
			using var _ = Profiler.Scope();
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			writer.Write(CurrentVersion);

			var records = snapshot?.Records ?? new List<DiagnosticSyncRecord>();
			int recordCount = Math.Min(records.Count, MaxRecords);
			writer.Write(recordCount);
			for (int i = 0; i < recordCount; i++)
				WriteRecord(writer, records[i]);

			var trackers = snapshot?.Trackers ?? new List<DiagnosticTrackerSeries>();
			int trackerCount = Math.Min(trackers.Count, MaxTrackers);
			writer.Write(trackerCount);
			for (int i = 0; i < trackerCount; i++)
				WriteTracker(writer, trackers[i]);

			return stream.ToArray();
		}

		public bool TryDecode(byte[] data, out DiagnosticSyncSnapshot snapshot)
		{
			using var _ = Profiler.Scope();
			snapshot = null;
			if (data == null || data.Length == 0 || data.Length > MaxBlobBytes)
				return false;

			try
			{
				using var stream = new MemoryStream(data, false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);

				if (reader.ReadByte() != CurrentVersion)
					return false;

				int recordCount = ReadCount(reader, MaxRecords);
				if (recordCount < 0)
					return false;

				var result = new DiagnosticSyncSnapshot
				{
					Records = new List<DiagnosticSyncRecord>(recordCount),
				};
				for (int i = 0; i < recordCount; i++)
				{
					if (!TryReadRecord(reader, out var record))
						return false;
					result.Records.Add(record);
				}

				int trackerCount = ReadCount(reader, MaxTrackers);
				if (trackerCount < 0)
					return false;

				result.Trackers = new List<DiagnosticTrackerSeries>(trackerCount);
				for (int i = 0; i < trackerCount; i++)
				{
					if (!TryReadTracker(reader, out var tracker))
						return false;
					result.Trackers.Add(tracker);
				}

				if (stream.Position != stream.Length)
					return false;

				snapshot = result;
				return true;
			}
			catch (Exception)
			{
				snapshot = null;
				return false;
			}
		}

		private static void WriteRecord(BinaryWriter writer, DiagnosticSyncRecord record)
		{
			record ??= new DiagnosticSyncRecord();
			writer.Write(record.WorldId);
			writer.Write(record.DiagnosticId ?? string.Empty);
			writer.Write(record.Opinion);
			writer.Write(record.Message ?? string.Empty);
			writer.Write(record.CurrentValueText ?? string.Empty);
			writer.Write(record.AverageValueText ?? string.Empty);
			writer.Write(record.ClickThroughNetId);

			var targets = record.ClickThroughNetIds ?? new List<int>();
			int targetCount = Math.Min(targets.Count, MaxClickTargets);
			writer.Write(targetCount);
			for (int i = 0; i < targetCount; i++)
				writer.Write(targets[i]);
		}

		private static bool TryReadRecord(BinaryReader reader, out DiagnosticSyncRecord record)
		{
			record = null;

			int worldId = reader.ReadInt32();
			string diagnosticId = reader.ReadString();
			byte opinion = reader.ReadByte();
			if (opinion > (byte)ColonyDiagnostic.DiagnosticResult.Opinion.Good)
				return false;

			string message = reader.ReadString();
			string currentValueText = reader.ReadString();
			string averageValueText = reader.ReadString();
			int clickThroughNetId = reader.ReadInt32();

			int targetCount = ReadCount(reader, MaxClickTargets);
			if (targetCount < 0)
				return false;
			var targets = new List<int>(targetCount);
			for (int i = 0; i < targetCount; i++)
				targets.Add(reader.ReadInt32());

			record = new DiagnosticSyncRecord
			{
				WorldId = worldId,
				DiagnosticId = diagnosticId ?? string.Empty,
				Opinion = opinion,
				Message = message ?? string.Empty,
				CurrentValueText = currentValueText ?? string.Empty,
				AverageValueText = averageValueText ?? string.Empty,
				ClickThroughNetId = clickThroughNetId,
				ClickThroughNetIds = targets,
			};
			return true;
		}

		private static void WriteTracker(BinaryWriter writer, DiagnosticTrackerSeries series)
		{
			series ??= new DiagnosticTrackerSeries();
			writer.Write(series.WorldId);
			writer.Write(series.TrackerType ?? string.Empty);

			var points = series.Points ?? new List<DiagnosticChartPoint>();
			int pointCount = Math.Min(points.Count, MaxChartPoints);
			writer.Write(pointCount);
			for (int i = 0; i < pointCount; i++)
			{
				writer.Write(points[i].Time);
				writer.Write(points[i].Value);
			}
		}

		private static bool TryReadTracker(BinaryReader reader, out DiagnosticTrackerSeries series)
		{
			series = null;

			int worldId = reader.ReadInt32();
			string trackerType = reader.ReadString();

			int pointCount = ReadCount(reader, MaxChartPoints);
			if (pointCount < 0)
				return false;

			var points = new List<DiagnosticChartPoint>(pointCount);
			for (int i = 0; i < pointCount; i++)
			{
				float time = reader.ReadSingle();
				float value = reader.ReadSingle();
				if (float.IsNaN(time) || float.IsInfinity(time)
					|| float.IsNaN(value) || float.IsInfinity(value))
					return false;
				points.Add(new DiagnosticChartPoint { Time = time, Value = value });
			}

			series = new DiagnosticTrackerSeries
			{
				WorldId = worldId,
				TrackerType = trackerType ?? string.Empty,
				Points = points,
			};
			return true;
		}

		private static int ReadCount(BinaryReader reader, int max)
		{
			int count = reader.ReadInt32();
			if (count < 0 || count > max)
				return -1;
			return count;
		}
	}
}
