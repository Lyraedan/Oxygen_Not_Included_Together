using System;
using System.IO;
using System.Text;
using Shared.OxySync;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Codecs.Animation
{
	internal sealed class AnimationSnapshotCodec : ICodec<AnimationSnapshotData>
	{
		public static readonly AnimationSnapshotCodec Instance = new AnimationSnapshotCodec();

		private const byte Version = 1;
		private const int MaxQueueEntries = 128;
		private const int MaxHiddenSymbols = 512;
		private const int MaxOverrideFiles = 64;
		private const int MaxSymbolOverrides = 128;
		private const int MaxEffects = 32;
		private const int MaxBlobBytes = 64 * 1024;
		private const int MaxStringLength = 512;

		public byte[] Encode(AnimationSnapshotData value)
		{
			using var _ = Profiler.Scope();
			if (value == null)
				return Array.Empty<byte>();

			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

			writer.Write(Version);
			writer.Write(value.Revision);
			writer.Write(value.HostTime);
			writer.Write(value.HasAnim);
			if (value.HasAnim)
			{
				writer.Write(value.AnimHash);
				writer.Write(value.Mode);
				writer.Write(value.BaseSpeed);
				writer.Write(value.PlaySpeedMultiplier);
				writer.Write(value.Elapsed);
				writer.Write(value.Stopped);
			}

			writer.Write((ushort)Math.Min(value.Queue.Count, MaxQueueEntries));
			for (int i = 0; i < value.Queue.Count && i < MaxQueueEntries; i++)
			{
				var entry = value.Queue[i];
				writer.Write(entry.AnimHash);
				writer.Write(entry.Mode);
				writer.Write(entry.Speed);
				writer.Write(entry.TimeOffset);
			}

			writer.Write((ushort)Math.Min(value.HiddenSymbols.Count, MaxHiddenSymbols));
			for (int i = 0; i < value.HiddenSymbols.Count && i < MaxHiddenSymbols; i++)
				writer.Write(value.HiddenSymbols[i]);

			writer.Write((ushort)Math.Min(value.OverrideFiles.Count, MaxOverrideFiles));
			for (int i = 0; i < value.OverrideFiles.Count && i < MaxOverrideFiles; i++)
			{
				var file = value.OverrideFiles[i];
				writer.Write(file.Name ?? string.Empty);
				writer.Write(file.Priority);
			}

			writer.Write((ushort)Math.Min(value.SymbolOverrides.Count, MaxSymbolOverrides));
			for (int i = 0; i < value.SymbolOverrides.Count && i < MaxSymbolOverrides; i++)
			{
				var symbol = value.SymbolOverrides[i];
				writer.Write(symbol.TargetSymbolHash);
				writer.Write(symbol.SourceKanim ?? string.Empty);
				writer.Write(symbol.SourceSymbolHash);
				writer.Write(symbol.Priority);
			}

			writer.Write((ushort)Math.Min(value.Effects.Count, MaxEffects));
			for (int i = 0; i < value.Effects.Count && i < MaxEffects; i++)
			{
				var effect = value.Effects[i];
				writer.Write(effect.EnableEvent ?? string.Empty);
				writer.Write(effect.DisableEvent ?? string.Empty);
				writer.Write(effect.ContextHash);
				writer.Write(effect.Enabled);
			}

			byte[] blob = stream.ToArray();
			return blob.Length <= MaxBlobBytes ? blob : Array.Empty<byte>();
		}

		public bool TryDecode(byte[] data, out AnimationSnapshotData value)
		{
			using var _ = Profiler.Scope();
			value = null;
			if (data == null || data.Length < 5 || data.Length > MaxBlobBytes)
				return false;

			try
			{
				using var stream = new MemoryStream(data, false);
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);
				if (reader.ReadByte() != Version)
					return false;

				var snapshot = new AnimationSnapshotData
				{
					Revision = reader.ReadInt32(),
					HostTime = reader.ReadDouble(),
					HasAnim = reader.ReadBoolean(),
				};
				if (double.IsNaN(snapshot.HostTime) || double.IsInfinity(snapshot.HostTime))
					return false;

				if (snapshot.HasAnim)
				{
					snapshot.AnimHash = reader.ReadInt32();
					snapshot.Mode = reader.ReadByte();
					snapshot.BaseSpeed = reader.ReadSingle();
					snapshot.PlaySpeedMultiplier = reader.ReadSingle();
					snapshot.Elapsed = reader.ReadSingle();
					snapshot.Stopped = reader.ReadBoolean();
					if (!IsFinite(snapshot.BaseSpeed) || !IsFinite(snapshot.PlaySpeedMultiplier) || !IsFinite(snapshot.Elapsed))
						return false;
					if (snapshot.Mode > (byte)KAnim.PlayMode.Paused)
						return false;
					if (snapshot.BaseSpeed < 0f || snapshot.PlaySpeedMultiplier < 0f)
						return false;
				}

				int queueCount = reader.ReadUInt16();
				if (queueCount > MaxQueueEntries)
					return false;
				for (int i = 0; i < queueCount; i++)
				{
					var entry = new AnimationQueueEntry
					{
						AnimHash = reader.ReadInt32(),
						Mode = reader.ReadByte(),
						Speed = reader.ReadSingle(),
						TimeOffset = reader.ReadSingle(),
					};
					if (entry.Mode > (byte)KAnim.PlayMode.Paused
						|| !IsFinite(entry.Speed) || !IsFinite(entry.TimeOffset)
						|| entry.Speed < 0f)
						return false;
					snapshot.Queue.Add(entry);
				}

				int hiddenCount = reader.ReadUInt16();
				if (hiddenCount > MaxHiddenSymbols)
					return false;
				for (int i = 0; i < hiddenCount; i++)
					snapshot.HiddenSymbols.Add(reader.ReadInt32());

				int overrideCount = reader.ReadUInt16();
				if (overrideCount > MaxOverrideFiles)
					return false;
				for (int i = 0; i < overrideCount; i++)
				{
					string name = ReadBoundedString(reader);
					if (name == null)
						return false;
					float priority = reader.ReadSingle();
					if (!IsFinite(priority))
						return false;
					snapshot.OverrideFiles.Add(new AnimationFileOverride
					{
						Name = name,
						Priority = priority,
					});
				}

				int symbolCount = reader.ReadUInt16();
				if (symbolCount > MaxSymbolOverrides)
					return false;
				for (int i = 0; i < symbolCount; i++)
				{
					int targetHash = reader.ReadInt32();
					string sourceKanim = ReadBoundedString(reader);
					if (sourceKanim == null)
						return false;
					int sourceHash = reader.ReadInt32();
					int priority = reader.ReadInt32();
					snapshot.SymbolOverrides.Add(new AnimationSymbolOverride
					{
						TargetSymbolHash = targetHash,
						SourceKanim = sourceKanim,
						SourceSymbolHash = sourceHash,
						Priority = priority,
					});
				}

				int effectCount = reader.ReadUInt16();
				if (effectCount > MaxEffects)
					return false;
				for (int i = 0; i < effectCount; i++)
				{
					string enableEvent = ReadBoundedString(reader);
					string disableEvent = ReadBoundedString(reader);
					if (enableEvent == null || disableEvent == null)
						return false;
					snapshot.Effects.Add(new AnimationEffectState
					{
						EnableEvent = enableEvent,
						DisableEvent = disableEvent,
						ContextHash = reader.ReadInt32(),
						Enabled = reader.ReadBoolean(),
					});
				}

				if (stream.Position != stream.Length)
					return false;

				value = snapshot;
				return true;
			}
			catch (Exception)
			{
				value = null;
				return false;
			}
		}

		private static bool IsFinite(float value)
		{
			return !float.IsNaN(value) && !float.IsInfinity(value);
		}

		private static string ReadBoundedString(BinaryReader reader)
		{
			string value;
			try
			{
				value = reader.ReadString();
			}
			catch (IOException)
			{
				return null;
			}
			return value != null && value.Length <= MaxStringLength ? value : null;
		}
	}
}
