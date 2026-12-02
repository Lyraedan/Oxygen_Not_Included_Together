using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using Newtonsoft.Json;
using ONI_Together.DebugTools;
using ONI_Together.Menus;
using ONI_Together.Misc;
using Shared.Networking.Dedicated;
using UnityEngine;

using ModText = ONI_Together.STRINGS.UI.MP_OVERLAY.CLIENT.RELAY.MODS;

namespace ONI_Together.Networking.Transport.Relay
{
	// Mods that are not in the Workshop: the host's game sends their files through the server to a player who asked for them
	internal static class RelayModShare
	{
		internal const int MaxZipBytes = 64 * 1024 * 1024;
		private const long MaxUnpackedBytes = 256L * 1024 * 1024;
		private const int MaxEntries = 10000;
		private const float FetchSeconds = 300f;
		private const string PendingKey = "ONI_Together.EnableMods";
		private const double PendingMinutes = 15;

		private static int _sent;

		// The local, active mods of this game with these ids, never ONI Together itself and never Workshop mods
		internal static async void SendToPeer(byte[] frame)
		{
			if (!RelayProtocol.TryReadModRequest(frame, out ulong peerId, out List<string> ids))
				return;

			var folders = Global.Instance.modManager.mods
				.Where(mod => mod.IsActive() && !RelayModSync.IsOwn(mod) && mod.label.distribution_platform != KMod.Label.DistributionPlatform.Steam
					&& ids.Contains(mod.staticID) && IsSafeName(mod.staticID) && Directory.Exists(mod.label.install_path))
				.GroupBy(mod => mod.staticID)
				.ToDictionary(group => group.Key, group => group.First().label.install_path);

			byte[] zip = null;
			try
			{
				zip = folders.Count == 0 ? null : await Task.Run(() => Pack(folders));
			}
			catch (Exception ex)
			{
				DebugConsole.LogWarning($"[RelayMods] Could not pack the mods: {ex.Message}");
			}

			if (zip == null || zip.Length > MaxZipBytes)
			{
				RelaySession.SendFrame(RelayProtocol.PeerData(RelayFrameType.ModData, peerId, Array.Empty<byte>()));
				return;
			}

			DebugConsole.Log($"[RelayMods] Sending {string.Join(", ", folders.Keys)} ({Utils.FormatBytes(zip.Length)}) to a player who lacks them.");
			int index = 0;
			foreach (byte[] part in RelayProtocol.SaveFrames("mods", zip, ++_sent, RelaySaveKind.Mods))
				RelaySession.SendFrame(RelayProtocol.PeerData(RelayFrameType.ModData, peerId, part), RelayProtocol.SaveChannel(index++));
		}

		private static byte[] Pack(Dictionary<string, string> folders)
		{
			using var memory = new MemoryStream();
			using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, true))
			{
				foreach (var (id, folder) in folders.Select(f => (f.Key, f.Value)))
				{
					string root = Path.GetFullPath(folder);
					foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
					{
						string relative = file.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace('\\', '/');
						archive.CreateEntryFromFile(file, id + "/" + relative, System.IO.Compression.CompressionLevel.Optimal);
					}
				}
			}
			return memory.ToArray();
		}

		private static bool IsSafeName(string id) =>
			!string.IsNullOrEmpty(id) && id != "." && id != ".." && id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

		// Asks the server's host for the files, unpacks them into mods/local. Calls done with null or an error text.
		internal static IEnumerator Fetch(string address, int port, List<string> ids, System.Action<string> done)
		{
			ids = ids.Where(IsSafeName).ToList();
			MultiplayerOverlay.Show(ModText.DOWNLOADING);
			var connection = new RelayManageConnection();
			byte[] zip = null;
			bool answered = false;
			connection.ModsReceived = data => (zip, answered) = (data, true);
			connection.Connect(address, port);

			float deadline = Time.unscaledTime + FetchSeconds;
			bool asked = false;
			while (!answered && !connection.Failed && Time.unscaledTime < deadline)
			{
				connection.Poll();
				if (!asked && connection.Info != null)
				{
					asked = true;
					connection.RequestMods(ids);
				}
				yield return null;
			}
			connection.Close();

			if (zip == null)
			{
				MultiplayerOverlay.Close();
				done(answered ? ModText.NOT_SENT : ModText.DOWNLOAD_FAILED);
				yield break;
			}

			Task<string> unpack = Task.Run(() => Unpack(zip, ids));
			while (!unpack.IsCompleted)
				yield return null;
			MultiplayerOverlay.Close();
			done(unpack.IsFaulted ? unpack.Exception?.GetBaseException().Message : unpack.Result);
		}

		private static string Unpack(byte[] zip, List<string> ids)
		{
			string local = Path.GetFullPath(Path.Combine(KMod.Manager.GetDirectory(), "local"));
			using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
			if (archive.Entries.Count > MaxEntries || archive.Entries.Sum(entry => entry.Length) > MaxUnpackedBytes)
				return ModText.DOWNLOAD_FAILED;

			var unpacked = new List<string>();
			foreach (string id in ids)
			{
				string target = Path.Combine(local, id);
				string part = target + ".part";
				var entries = archive.Entries.Where(entry => entry.FullName.Replace('\\', '/').StartsWith(id + "/", StringComparison.Ordinal) && entry.Name.Length > 0).ToList();
				if (entries.Count == 0 || Directory.Exists(target))
					continue;

				if (Directory.Exists(part))
					Directory.Delete(part, true);
				string root = Path.GetFullPath(part) + Path.DirectorySeparatorChar;
				foreach (ZipArchiveEntry entry in entries)
				{
					string file = Path.GetFullPath(Path.Combine(part, entry.FullName.Replace('\\', '/').Substring(id.Length + 1)));
					if (!file.StartsWith(root, StringComparison.OrdinalIgnoreCase))
						throw new InvalidDataException("A file of the mod points outside of its folder.");
					Directory.CreateDirectory(Path.GetDirectoryName(file));
					entry.ExtractToFile(file, false);
				}
				Directory.Move(part, target);
				unpacked.Add(id);
			}
			DebugConsole.Log($"[RelayMods] Installed from the host: {string.Join(", ", unpacked)}");
			return null;
		}

		// New mods are only known to the game after a restart, so they are enabled at the next start
		internal static void EnableAfterRestart(IEnumerable<RelayMod> mods)
		{
			PlayerPrefs.SetString(PendingKey, JsonConvert.SerializeObject(new Pending { Ticks = System.DateTime.UtcNow.Ticks, Mods = mods.ToList() }));
			PlayerPrefs.Save();
		}

		private sealed class Pending
		{
			public long Ticks;
			public List<RelayMod> Mods = new();
		}

		[HarmonyPatch(typeof(MainMenu), nameof(MainMenu.OnSpawn))]
		private static class MainMenu_OnSpawn_Patch
		{
			private static void Postfix()
			{
				if (!PlayerPrefs.HasKey(PendingKey))
					return;

				Pending pending = null;
				try { pending = JsonConvert.DeserializeObject<Pending>(PlayerPrefs.GetString(PendingKey)); }
				catch (JsonException) { }
				if (pending == null || Math.Abs(System.DateTime.UtcNow.Ticks - pending.Ticks) > TimeSpan.FromMinutes(PendingMinutes).Ticks)
				{
					PlayerPrefs.DeleteKey(PendingKey);
					PlayerPrefs.Save();
					return;
				}

				KMod.Manager manager = Global.Instance.modManager;
				var found = pending.Mods.Select(wanted => (wanted, mod: manager.mods.FirstOrDefault(mod => mod.status == KMod.Mod.Status.Installed && RelayModSync.Is(mod, wanted)))).ToList();
				var enable = found.Where(f => f.mod != null && !f.mod.IsEnabledForActiveDlc()).Select(f => f.mod).ToList();
				pending.Mods = found.Where(f => f.mod == null).Select(f => f.wanted).ToList();
				if (pending.Mods.Count == 0)
					PlayerPrefs.DeleteKey(PendingKey);
				else
					PlayerPrefs.SetString(PendingKey, JsonConvert.SerializeObject(pending));
				PlayerPrefs.Save();

				if (enable.Count == 0)
					return;
				foreach (KMod.Mod mod in enable)
					mod.SetEnabledForActiveDlc(true);
				DebugConsole.Log($"[RelayMods] Enabling the new mods: {string.Join(", ", enable.Select(mod => mod.title))}");
				if (manager.Save())
					App.instance.Restart();
			}
		}
	}
}
