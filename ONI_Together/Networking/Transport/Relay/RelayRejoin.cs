using System;
using System.Collections;
using System.Globalization;
using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.UI;
using UnityEngine;

namespace ONI_Together.Networking.Transport.Relay
{
	// After "Synchronize and restart" the game joins the same server again on its own
	internal static class RelayRejoin
	{
		private const string Key = "ONI_Together.RelayRejoin";
		private const double ValidMinutes = 5;

		// The game may restart once more in its first seconds, when it installs an updated mod
		private const float MenuSeconds = 3f;

		internal static void Remember(string address, int port)
		{
			PlayerPrefs.SetString(Key, string.Join("|", System.DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture), port.ToString(CultureInfo.InvariantCulture), RelayJoin.Knows(address, port) ? "1" : "0", address));
			PlayerPrefs.Save();
		}

		private static IEnumerator Rejoin()
		{
			yield return new WaitForSecondsRealtime(MenuSeconds);

			string[] parts = PlayerPrefs.GetString(Key, string.Empty).Split(new[] { '|' }, 4);
			PlayerPrefs.DeleteKey(Key);
			PlayerPrefs.Save();
			if (parts.Length != 4 || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out long ticks) || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int port))
				yield break;
			if (Math.Abs(System.DateTime.UtcNow.Ticks - ticks) > TimeSpan.FromMinutes(ValidMinutes).Ticks || !Utils.IsInMenu() || MultiplayerSession.InActiveSession || GameClient.State == States.ClientState.Connecting)
				yield break;

			DebugConsole.Log($"[RelayRejoin] Joining {parts[3]}:{port} again after the restart.");
			if (parts[2] != "1" || !DedicatedServerScreen.AskPassword(parts[3], port))
				DedicatedServerScreen.Connect(parts[3], port);
		}

		[HarmonyPatch(typeof(MainMenu), nameof(MainMenu.OnSpawn))]
		private static class MainMenu_OnSpawn_Patch
		{
			private static void Postfix()
			{
				if (PlayerPrefs.HasKey(Key))
					CoroutineRunner.RunOne(Rejoin());
			}
		}
	}
}
