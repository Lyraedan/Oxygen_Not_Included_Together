using System;
using KSerialization;
using ONI_Together.Misc;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// Settings that exist once per colony: the disinfect limit from the germ overlay
	// and the row for new duplicants in the priorities screen.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class ColonySettingSyncer : NetworkBehaviour
	{
		private const float CheckInterval = 0.25f;
		// Time for the host to answer, or its old values would undo the change.
		private const float AnswerTime = 2f;
		private const float HeartbeatInterval = 5f;
		private const int MaxGerms = 1000000;
		private const int MaxPriority = 5;
		// disinfect on or off, then the limit as int, then one byte per errand type
		private const int HeaderSize = 5;

		private static readonly int SharedHash = nameof(_shared).GetHashCode();

		[SyncVar(SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _shared = Array.Empty<byte>();

		private byte[] _current = Array.Empty<byte>();
		private byte[] _known;
		private int _colony;
		private float _timer;
		private float _answerTimer;
		private float _heartbeatTimer;

		public override void OnSpawn()
		{
			NetId = nameof(ColonySettingSyncer).GetHashCode();
			base.OnSpawn();
			InterestGroup = -1;
		}

		private void Update()
		{
			bool ready = inSession && Game.Instance != null && Game.Instance.isSpawned && SaveGame.Instance != null && Immigration.Instance != null;
			int colony = ready ? SaveGame.Instance.GetInstanceID() : 0;
			if (colony != _colony)
			{
				// Another colony was loaded, it has its own settings.
				_colony = colony;
				_shared = Array.Empty<byte>();
				_known = null;
				_answerTimer = 0f;
			}
			if (!ready)
				return;
			_timer += Time.unscaledDeltaTime;
			if (_timer < CheckInterval)
				return;
			_answerTimer -= _timer;
			_heartbeatTimer += _timer;
			_timer = 0f;

			using var _ = Profiler.Scope();
			Read();
			if (isServer)
				UpdateHost();
			else
				UpdateClient();
		}

		private void UpdateHost()
		{
			if (!Utils.ByteArraysEqual(_shared, _current))
				_shared = (byte[])_current.Clone();
			// For players who were loading when it changed.
			if (_heartbeatTimer < HeartbeatInterval)
				return;
			_heartbeatTimer = 0f;
			MarkSyncVarAsDirty(SharedHash);
		}

		private void UpdateClient()
		{
			_known ??= (byte[])_current.Clone();
			if (!Utils.ByteArraysEqual(_known, _current))
			{
				_known = (byte[])_current.Clone();
				_answerTimer = AnswerTime;
				CallCommand(nameof(CmdSet), _known);
			}
			else if (_answerTimer <= 0f && IsValid(_shared) && !Utils.ByteArraysEqual(_shared, _current))
			{
				Apply(_shared);
				_known = (byte[])_shared.Clone();
			}
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdSet(byte[] settings)
		{
			using var _ = Profiler.Scope();
			if (isServer && _colony != 0 && IsValid(settings))
				Apply(settings);
		}

		private void Read()
		{
			var groups = Db.Get().ChoreGroups.resources;
			if (_current.Length != HeaderSize + groups.Count)
				_current = new byte[HeaderSize + groups.Count];
			int germs = SaveGame.Instance.minGermCountForDisinfect;
			_current[0] = (byte)(SaveGame.Instance.enableAutoDisinfect ? 1 : 0);
			for (int i = 0; i < 4; i++)
				_current[1 + i] = (byte)(germs >> (8 * i));
			for (int i = 0; i < groups.Count; i++)
				_current[HeaderSize + i] = (byte)Immigration.Instance.GetPersonalPriority(groups[i]);
		}

		internal static bool IsValid(byte[] settings, int groupCount)
		{
			if (settings == null || settings.Length != HeaderSize + groupCount || GetGerms(settings) < 0 || GetGerms(settings) > MaxGerms)
				return false;
			for (int i = HeaderSize; i < settings.Length; i++)
				if (settings[i] > MaxPriority)
					return false;
			return true;
		}

		private static bool IsValid(byte[] settings) => IsValid(settings, Db.Get().ChoreGroups.resources.Count);

		private static int GetGerms(byte[] settings)
		{
			return settings[1] | settings[2] << 8 | settings[3] << 16 | settings[4] << 24;
		}

		private static void Apply(byte[] settings)
		{
			SaveGame.Instance.enableAutoDisinfect = settings[0] != 0;
			SaveGame.Instance.minGermCountForDisinfect = GetGerms(settings);
			var groups = Db.Get().ChoreGroups.resources;
			for (int i = 0; i < groups.Count; i++)
				Immigration.Instance.SetPersonalPriority(groups[i], settings[HeaderSize + i]);
			RefreshScreens();
		}

		private static void RefreshScreens()
		{
			var jobs = ManagementMenu.Instance != null ? ManagementMenu.Instance.jobsScreen : null;
			if (jobs != null && jobs.isActiveAndEnabled)
				jobs.MarkRowsDirty();

			// Reads the values once when it opens and never again, so it needs a kick.
			var diagram = FindFirstObjectByType<DisinfectThresholdDiagram>();
			if (diagram == null || Utils.IsEditingInputField())
				return;
			int germs = SaveGame.Instance.minGermCountForDisinfect;
			diagram.slider.value = germs / DisinfectThresholdDiagram.SLIDER_CONVERSION;
			diagram.inputField.SetDisplayValue(germs.ToString());
			diagram.toggle.isOn = SaveGame.Instance.enableAutoDisinfect;
			diagram.disabledImage.gameObject.SetActive(!SaveGame.Instance.enableAutoDisinfect);
		}
	}
}
