using System.Collections.Generic;
using System.IO;
using KSerialization;
using ONI_Together.Misc;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// The colors of a pixel pack. Which ones light up comes from the automation signal.
	[SkipSaveFileSerialization]
	public class PixelPackSyncer : NetworkBehaviour
	{
		private const int PixelCount = 4;
		// Active and standby color with three floats each
		private const int BlobSize = PixelCount * 2 * 3 * sizeof(float);

		[MyCmpGet]
		private PixelPack _pack;

		[SyncVar(Hook = nameof(OnColorsReceived), SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _colors;

		// What the host has, or was asked to use
		private byte[] _known;

		public override void OnSpawn()
		{
			base.OnSpawn();
			SyncInterval = 0.1f;
			_known = _colors = Encode(_pack.colorSettings);
		}

		// The game calls UpdateColors after every change, but also for every automation signal.
		internal void OnColorsUpdated()
		{
			using var _ = Profiler.Scope();
			byte[] current = Encode(_pack.colorSettings);
			if (Utils.ByteArraysEqual(current, _known))
				return;
			_known = current;

			if (MultiplayerSession.InActiveSession && MultiplayerSession.IsClient)
				CallCommand(nameof(CmdSetColors), current);
			else
				_colors = current;
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdSetColors(byte[] colors)
		{
			if (isServer && Apply(colors))
				_colors = colors;
		}

		private void OnColorsReceived(byte[] oldValue, byte[] newValue)
		{
			if (!isServer)
				Apply(newValue);
		}

		private bool Apply(byte[] colors)
		{
			using var _ = Profiler.Scope();
			if (!TryDecode(colors, out var settings))
				return false;

			_known = colors;
			if (Utils.ByteArraysEqual(Encode(_pack.colorSettings), colors))
				return true;
			_pack.colorSettings = settings;
			_pack.UpdateColors();

			var details = DetailsScreen.Instance;
			if (details != null && details.target == gameObject && details.gameObject.activeInHierarchy && !Utils.IsEditingInputField())
				details.Refresh(gameObject);
			return true;
		}

		// Exact floats, because the side screen looks its color buttons up by color.
		internal static byte[] Encode(List<PixelPack.ColorPair> settings)
		{
			using var stream = new MemoryStream(BlobSize);
			using var writer = new BinaryWriter(stream);
			foreach (var pair in settings)
			{
				Write(writer, pair.activeColor);
				Write(writer, pair.standbyColor);
			}
			return stream.ToArray();
		}

		internal static bool TryDecode(byte[] blob, out List<PixelPack.ColorPair> settings)
		{
			settings = null;
			if (blob == null || blob.Length != BlobSize)
				return false;
			using var reader = new BinaryReader(new MemoryStream(blob));
			settings = new List<PixelPack.ColorPair>(PixelCount);
			for (int i = 0; i < PixelCount; i++)
				settings.Add(new PixelPack.ColorPair { activeColor = Read(reader), standbyColor = Read(reader) });
			return true;
		}

		private static void Write(BinaryWriter writer, Color color)
		{
			writer.Write(color.r);
			writer.Write(color.g);
			writer.Write(color.b);
		}

		private static Color Read(BinaryReader reader) => new Color(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
	}
}
