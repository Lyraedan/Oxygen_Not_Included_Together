using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using KSerialization;
using ONI_Together.DebugTools;
using Shared.Intervals;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// The daily report. A client asks for the day it is looking at, nothing is sent otherwise.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[SyncPriority(0)]
	public class ReportSyncer : NetworkBehaviour, IIntervalTickable
	{
		private const float RefreshInterval = 5f;

		internal sealed class Line
		{
			public int Type;
			public string Context;
			public float Total, Positive, Negative;
			public List<ReportManager.ReportEntry.Note> Notes = new List<ReportManager.ReportEntry.Note>();
			public List<Line> Children = new List<Line>();
		}

		private int _requestedDay = -1;

		public override void OnSpawn()
		{
			NetId = nameof(ReportSyncer).GetHashCode();
			base.OnSpawn();
		}

		// Makes Update ask again while the window is open.
		[Every(RefreshInterval)]
		private void RefreshOnInterval()
		{
			_requestedDay = -1;
		}

		private void Update()
		{
			if (!inSession || isServer)
				return;
			var screen = ReportScreen.Instance;
			if (screen == null || !screen.gameObject.activeInHierarchy || screen.currentReport == null)
			{
				_requestedDay = -1;
				return;
			}
			if (screen.currentReport.day == _requestedDay)
				return;
			_requestedDay = screen.currentReport.day;
			CallCommand(nameof(CmdRequestReport), MultiplayerSession.LocalUserID, _requestedDay);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestReport(ulong player, int day)
		{
			using var _ = Profiler.Scope();
			var report = isServer && ReportManager.Instance != null ? ReportManager.Instance.FindReport(day) : null;
			if (report == null)
				return;
			var lines = new List<Line>();
			foreach (var entry in report.reportEntries)
				lines.Add(Read(entry));
			CallTargetRpc(player, nameof(TargetReceiveReport), day, Encode(lines));
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetReceiveReport(int day, byte[] blob)
		{
			using var _ = Profiler.Scope();
			var report = ReportManager.Instance != null ? ReportManager.Instance.FindReport(day) : null;
			if (report == null)
				return;
			if (!TryDecode(blob, out var lines))
			{
				DebugConsole.LogWarning($"[ReportSyncer] Could not read the report of cycle {day}");
				return;
			}
			foreach (var line in lines)
				Write(report.GetEntry((ReportManager.ReportType)line.Type), line);
		}

		private static Line Read(ReportManager.ReportEntry entry)
		{
			var line = new Line
			{
				Type = (int)entry.reportType,
				Context = entry.context ?? "",
				Total = entry.accumulate,
				Positive = entry.accPositive,
				Negative = entry.accNegative,
			};
			entry.CollectNotes(line.Notes);
			for (int i = 0; i < entry.contextEntries.Count; i++)
				line.Children.Add(Read(entry.contextEntries[i]));
			return line;
		}

		private static void Write(ReportManager.ReportEntry entry, Line line)
		{
			var notes = ReportManager.Instance.noteStorage;
			entry.accumulate = line.Total;
			entry.accPositive = line.Positive;
			entry.accNegative = line.Negative;
			// Replace what was counted here.
			notes.noteEntries.entries.Remove(entry.noteStorageId);
			for (int i = 0; i < entry.contextEntries.Count; i++)
				notes.noteEntries.entries.Remove(entry.contextEntries[i].noteStorageId);
			entry.contextEntries.Clear();
			foreach (var note in line.Notes)
				notes.Add(entry.noteStorageId, note.value, note.note);
			foreach (var child in line.Children)
			{
				var context = new ReportManager.ReportEntry(entry.reportType, notes.GetNewNoteId(), child.Context, is_child: true);
				entry.contextEntries.Add(context);
				Write(context, child);
			}
		}

		internal static byte[] Encode(List<Line> lines)
		{
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(new DeflateStream(stream, CompressionMode.Compress)))
				WriteLines(writer, lines);
			return stream.ToArray();
		}

		internal static bool TryDecode(byte[] blob, out List<Line> lines)
		{
			lines = null;
			if (blob == null)
				return false;
			try
			{
				using var reader = new BinaryReader(new DeflateStream(new MemoryStream(blob), CompressionMode.Decompress));
				lines = ReadLines(reader);
				return true;
			}
			catch (System.Exception ex) when (ex is IOException || ex is InvalidDataException)
			{
				return false;
			}
		}

		private static void WriteLines(BinaryWriter writer, List<Line> lines)
		{
			writer.Write(lines.Count);
			foreach (var line in lines)
			{
				writer.Write(line.Type);
				writer.Write(line.Context);
				writer.Write(line.Total);
				writer.Write(line.Positive);
				writer.Write(line.Negative);
				writer.Write(line.Notes.Count);
				foreach (var note in line.Notes)
				{
					writer.Write(note.value);
					writer.Write(note.note ?? "");
				}
				WriteLines(writer, line.Children);
			}
		}

		private static List<Line> ReadLines(BinaryReader reader)
		{
			int count = reader.ReadInt32();
			var lines = new List<Line>();
			for (int i = 0; i < count; i++)
			{
				var line = new Line
				{
					Type = reader.ReadInt32(),
					Context = reader.ReadString(),
					Total = reader.ReadSingle(),
					Positive = reader.ReadSingle(),
					Negative = reader.ReadSingle(),
				};
				int notes = reader.ReadInt32();
				for (int j = 0; j < notes; j++)
					line.Notes.Add(new ReportManager.ReportEntry.Note(reader.ReadSingle(), reader.ReadString()));
				line.Children = ReadLines(reader);
				lines.Add(line);
			}
			return lines;
		}
	}
}
