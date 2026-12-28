using System.Collections.Generic;

namespace ONI_Together.Networking.OxySync.Codecs.Animation
{
	internal sealed class AnimationQueueEntry
	{
		public int AnimHash;
		public byte Mode;
		public float Speed;
		public float TimeOffset;

		public AnimationQueueEntry Clone()
		{
			return new AnimationQueueEntry
			{
				AnimHash = AnimHash,
				Mode = Mode,
				Speed = Speed,
				TimeOffset = TimeOffset,
			};
		}
	}

	internal sealed class AnimationFileOverride
	{
		public string Name;
		public float Priority;
	}

	internal sealed class AnimationSymbolOverride
	{
		public int TargetSymbolHash;
		public string SourceKanim;
		public int SourceSymbolHash;
		public int Priority;
	}

	internal sealed class AnimationEffectState
	{
		public string EnableEvent;
		public string DisableEvent;
		public int ContextHash;
		public bool Enabled;

		public AnimationEffectState Clone()
		{
			return new AnimationEffectState
			{
				EnableEvent = EnableEvent,
				DisableEvent = DisableEvent,
				ContextHash = ContextHash,
				Enabled = Enabled,
			};
		}
	}

	internal sealed class AnimationSnapshotData
	{
		public int Revision;
		public double HostTime;

		public bool HasAnim;
		public int AnimHash;
		public byte Mode;
		public float BaseSpeed;
		public float PlaySpeedMultiplier = 1f;
		public float Elapsed;
		public bool Stopped;

		public readonly List<AnimationQueueEntry> Queue = new List<AnimationQueueEntry>();
		public readonly List<int> HiddenSymbols = new List<int>();
		public readonly List<AnimationFileOverride> OverrideFiles = new List<AnimationFileOverride>();
		public readonly List<AnimationSymbolOverride> SymbolOverrides = new List<AnimationSymbolOverride>();
		public readonly List<AnimationEffectState> Effects = new List<AnimationEffectState>();

		public AnimationSnapshotData Clone()
		{
			var copy = new AnimationSnapshotData
			{
				Revision = Revision,
				HostTime = HostTime,
				HasAnim = HasAnim,
				AnimHash = AnimHash,
				Mode = Mode,
				BaseSpeed = BaseSpeed,
				PlaySpeedMultiplier = PlaySpeedMultiplier,
				Elapsed = Elapsed,
				Stopped = Stopped,
			};
			for (int i = 0; i < Queue.Count; i++)
				copy.Queue.Add(Queue[i].Clone());
			copy.HiddenSymbols.AddRange(HiddenSymbols);
			for (int i = 0; i < OverrideFiles.Count; i++)
			{
				copy.OverrideFiles.Add(new AnimationFileOverride
				{
					Name = OverrideFiles[i].Name,
					Priority = OverrideFiles[i].Priority,
				});
			}
			for (int i = 0; i < SymbolOverrides.Count; i++)
			{
				copy.SymbolOverrides.Add(new AnimationSymbolOverride
				{
					TargetSymbolHash = SymbolOverrides[i].TargetSymbolHash,
					SourceKanim = SymbolOverrides[i].SourceKanim,
					SourceSymbolHash = SymbolOverrides[i].SourceSymbolHash,
					Priority = SymbolOverrides[i].Priority,
				});
			}
			for (int i = 0; i < Effects.Count; i++)
				copy.Effects.Add(Effects[i].Clone());
			return copy;
		}
	}
}
