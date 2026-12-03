using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Klei;
using ONI_Together.DebugTools;
using ONI_Together.Menus;
using ONI_Together.Misc;
using ONI_Together.Misc.World;
using ONI_Together.Networking.Transport.Lan;
using Shared.Helpers;
using Shared.Networking.Dedicated;
using Shared.Profiling;

using ModText = ONI_Together.STRINGS.UI.MP_OVERLAY.CLIENT.RELAY.MODS;

namespace ONI_Together.Networking.Transport.Relay
{
	public static class RelayModSync
	{
		private const ulong OwnWorkshopId = 3630759126;
		private const string OwnStaticId = "ONI_Together";

		// The Mod Updater is never turned on by a synchronization
		private const ulong ModUpdaterId = 2018291283;
		private const int MaxListed = 12;
		private const float MinDialogSeconds = 1f;

		private static readonly HashSet<string> Accepted = new();
		private static List<RelayMod> _active;
		private static ColonyModsFrame _colony;

		public static bool Checked => _colony != null;

		public static System.Action PendingSync { get; private set; }
		public static System.Action PendingJoin { get; private set; }

		internal static void Reset() => _colony = null;

		private static bool _skipGameQuestion;

		internal static void BeforeLoad() => _skipGameQuestion = _colony != null && _colony.Mode != ModCheckMode.Off;

		[HarmonyPatch(typeof(KMod.Manager), nameof(KMod.Manager.MatchFootprint))]
		private static class Manager_MatchFootprint_Patch
		{
			private static void Postfix(KMod.Manager __instance)
			{
				if (!_skipGameQuestion)
					return;

				_skipGameQuestion = false;
				__instance.events.RemoveAll(e => e.event_type is KMod.EventType.NotFound or KMod.EventType.OutOfOrder
					or KMod.EventType.ExpectedActive or KMod.EventType.ExpectedInactive or KMod.EventType.AvailableContentChanged);
			}
		}

		public static bool IsOwn(KMod.Mod mod) => mod.staticID == OwnStaticId || mod.label.id == OwnWorkshopId.ToString();

		public static List<RelayMod> ActiveMods()
		{
			return _active ??= Global.Instance.modManager.mods
				.Where(mod => mod.IsActive() && !IsOwn(mod) && !mod.HasOnlyTranslationContent())
				.Select(mod => new RelayMod
				{
					StaticId = mod.staticID ?? string.Empty,
					SteamId = WorkshopId(mod),
					Title = mod.label.title ?? string.Empty,
					Version = mod.packagedModInfo?.version ?? string.Empty,
				})
				.ToList();
		}

		private static ulong WorkshopId(KMod.Mod mod) =>
			mod.label.distribution_platform == KMod.Label.DistributionPlatform.Steam && ulong.TryParse(mod.label.id, out ulong id) ? id : 0;

		internal static ulong SteamIdOf(KMod.Mod mod) => WorkshopId(mod);

		internal static bool Is(KMod.Mod mod, RelayMod wanted) => wanted.Matches(new RelayMod { StaticId = mod.staticID ?? string.Empty, SteamId = WorkshopId(mod) });

		private static KMod.Mod Installed(RelayMod wanted)
		{
			return Global.Instance.modManager.mods
				.Where(mod => mod.status == KMod.Mod.Status.Installed && wanted.Matches(new RelayMod { StaticId = mod.staticID ?? string.Empty, SteamId = WorkshopId(mod) }))
				.OrderByDescending(mod => mod.IsActive())
				.FirstOrDefault();
		}

		private static string Key(IEnumerable<RelayMod> mods) =>
			$"{MultiplayerSession.ServerIp}:{MultiplayerSession.ServerPort}|{string.Join("|", mods.Select(m => m.StaticId).OrderBy(id => id, StringComparer.Ordinal))}";

		internal static void OnColonyMods(byte[] data)
		{
			using var _ = Profiler.Scope();

			if (!ColonyModsFrame.TryParse(data, out ColonyModsFrame colony))
			{
				DebugConsole.LogWarning("[RelayMods] Could not read the server's mod list.");
				return;
			}

			_colony = colony;
			if (colony.Mode != ModCheckMode.Off && colony.Known && Utils.IsInMenu())
			{
				RelayModDiff diff = RelayMods.Compare(colony.Mods, ActiveMods(), colony.Ignored, colony.Strict);
				bool allowed = colony.MustHost ? diff.MayHost(colony.Mode) : diff.MayJoin(colony.Mode);
				if (!diff.IsEmpty && (!allowed || !Accepted.Contains(Key(colony.Mods))))
				{
					Ask(diff, allowed, Key(colony.Mods));
					return;
				}
			}

			RelaySession.SendFrame(ModsReplyFrame.Build(ActiveMods()));
		}

		internal static bool MayLoad(byte[] save)
		{
			using var _ = Profiler.Scope();

			if (_colony == null || _colony.Mode == ModCheckMode.Off || _colony.Known || !Utils.IsInMenu())
				return true;

			List<RelayMod> saved = ReadSavedMods(save);
			RelayModDiff diff = RelayMods.Compare(saved, ActiveMods(), _colony.Ignored, _colony.Strict);
			diff.Extra.Clear();
			if (diff.IsEmpty || Accepted.Contains(Key(saved)))
				return true;

			LiteNetLibClient.ServerPeer?.Disconnect(RelayProtocol.Signal(RelayFrameType.HostAborted));
			Ask(diff, true, Key(saved));
			return false;
		}

		private static List<RelayMod> ReadSavedMods(byte[] save)
		{
			var mods = new List<RelayMod>();
			try
			{
				IReader reader = new FastReader(save);
				SaveGame.GetHeader(reader, out SaveGame.Header header, "ONI Together");
				KSerialization.Manager.DeserializeDirectory(reader);
				if (header.IsCompressed)
				{
					var compressed = new byte[save.Length - reader.Position];
					Array.Copy(save, reader.Position, compressed, 0, compressed.Length);
					reader = new FastReader(SaveLoader.DecompressContents(compressed));
				}

				if (reader.ReadKleiString() != "world")
					return mods;

				var root = new SaveFileRoot();
				new KSerialization.Deserializer(reader).Deserialize(root);
				foreach (KMod.Label label in root.active_mods ?? new List<KMod.Label>())
				{
					bool steam = label.distribution_platform == KMod.Label.DistributionPlatform.Steam;
					ulong.TryParse(steam ? label.id : string.Empty, out ulong steamId);
					KMod.Mod known = Global.Instance.modManager.mods.FirstOrDefault(mod => mod.label.Match(label));
					if (steamId == OwnWorkshopId || (known != null && (IsOwn(known) || known.HasOnlyTranslationContent())))
						continue;
					mods.Add(new RelayMod { StaticId = known?.staticID ?? label.defaultStaticID, SteamId = steamId, Title = label.title ?? label.id });
				}
			}
			catch (Exception ex)
			{
				DebugConsole.LogWarning($"[RelayMods] Could not read the mods of the save: {ex.Message}");
				mods.Clear();
			}
			return mods.Where(mod => !IsOldDevBuild(mod)).ToList();
		}

		private static bool IsOldDevBuild(RelayMod mod) => mod.StaticId.StartsWith(OwnStaticId + "_dev", StringComparison.Ordinal);

		private static string List(IEnumerable<RelayMod> mods)
		{
			List<string> titles = mods.Select(mod => "• " + mod.Title).ToList();
			string text = string.Join("\n", titles.Take(MaxListed));
			return titles.Count > MaxListed ? text + "\n" + string.Format(ModText.MORE, titles.Count - MaxListed) : text;
		}

		private static void Ask(RelayModDiff diff, bool mayJoinAnyway, string key) =>
			Ask(diff, mayJoinAnyway, key, MultiplayerSession.ServerIp, MultiplayerSession.ServerPort);

		private static void Ask(RelayModDiff diff, bool mayJoinAnyway, string key, string ip, int port)
		{
			List<KMod.Mod> toEnable = diff.Missing.Select(Installed).Where(mod => mod != null && WorkshopId(mod) != ModUpdaterId).ToList();
			List<RelayMod> unavailable = diff.Missing.Where(mod => Installed(mod) == null && mod.SteamId != ModUpdaterId).ToList();
			List<string> offered = _colony?.Offered ?? new List<string>();
			List<RelayMod> fromHost = unavailable.Where(mod => offered.Contains(mod.StaticId)).ToList();
			List<RelayMod> workshop = unavailable.Where(mod => !fromHost.Contains(mod) && mod.SteamId != 0 && SteamManager.Initialized).ToList();
			List<RelayMod> manual = unavailable.Except(fromHost).Except(workshop).ToList();

			string text = ModText.TEXT;
			if (toEnable.Count > 0)
				text += "\n\n" + string.Format(ModText.ENABLE, List(diff.Missing.Where(mod => toEnable.Any(m => Is(m, mod)))));
			if (workshop.Count > 0)
				text += "\n\n" + string.Format(ModText.WORKSHOP, List(workshop));
			if (fromHost.Count > 0)
				text += "\n\n" + string.Format(ModText.FROM_SERVER, List(fromHost));
			if (manual.Count > 0)
				text += "\n\n" + string.Format(ModText.UNAVAILABLE, List(manual));
			if (diff.Extra.Count > 0)
				text += "\n\n" + string.Format(ModText.DISABLE, List(diff.Extra));

			DebugConsole.Log($"[RelayMods] Mods differ: {diff.Missing.Count} missing, {diff.Extra.Count} additional; may join anyway: {mayJoinAnyway}. Missing: {string.Join(", ", diff.Missing.Select(mod => mod.Title))}. Additional: {string.Join(", ", diff.Extra.Select(mod => mod.Title))}");

			MP_TimerAbort();
			GameClient.Disconnect();
			GameClient.SetState(States.ClientState.Disconnected);
			MultiplayerSession.InActiveSession = false;
			MultiplayerSession.Clear();
			MultiplayerOverlay.Close();

			bool canSync = toEnable.Count + diff.Extra.Count + workshop.Count + fromHost.Count > 0;
			PendingSync = canSync ? () => Sync(diff, toEnable, workshop, fromHost, ip, port) : null;
			PendingJoin = mayJoinAnyway ? () => { Accepted.Add(key); GameClient.ConnectToHost(ip: ip, port: port); } : null;

			float shown = UnityEngine.Time.unscaledTime;
			System.Action cancel = () =>
			{
				if (UnityEngine.Time.unscaledTime - shown < MinDialogSeconds)
				{
					Ask(diff, mayJoinAnyway, key, ip, port);
					return;
				}
				DebugConsole.Log("[RelayMods] Cancelled.");
				PendingSync = PendingJoin = null;
			};
			if (canSync)
				DialogUtil.CreateConfirmDialogFrontend(ModText.TITLE, text, workshop.Count + fromHost.Count > 0 ? ModText.DOWNLOAD : ModText.SYNC, () => PendingSync?.Invoke(), ModText.CANCEL, cancel,
					mayJoinAnyway ? (string)ModText.JOIN_ANYWAY : null, mayJoinAnyway ? () => PendingJoin?.Invoke() : null);
			else if (mayJoinAnyway)
				DialogUtil.CreateConfirmDialogFrontend(ModText.TITLE, text, ModText.JOIN_ANYWAY, () => PendingJoin?.Invoke(), ModText.CANCEL, cancel);
			else
				DialogUtil.CreateConfirmDialogFrontend(ModText.TITLE, text, ModText.CANCEL, cancel);
		}

		private static void MP_TimerAbort() => global::Shared.MP_Timer.Instance.Abort();

		private static void Sync(RelayModDiff diff, List<KMod.Mod> toEnable, List<RelayMod> workshop, List<RelayMod> fromHost, string ip, int port)
		{
			if (fromHost.Count == 0)
			{
				Sync(diff, toEnable, workshop, fromHost, ip, port, null);
				return;
			}

			DialogUtil.CreateConfirmDialogFrontend(ModText.DOWNLOAD_TITLE, string.Format(ModText.DOWNLOAD_WARNING, List(fromHost)), ModText.DOWNLOAD_YES,
				() => CoroutineRunner.RunOne(RelayModShare.Fetch(ip, port, fromHost.Select(mod => mod.StaticId).ToList(),
					error => Sync(diff, toEnable, workshop, fromHost, ip, port, error))),
				ModText.CANCEL, () => PendingSync = PendingJoin = null);
		}

		private static void Sync(RelayModDiff diff, List<KMod.Mod> toEnable, List<RelayMod> workshop, List<RelayMod> fromHost, string ip, int port, string error)
		{
			using var _ = Profiler.Scope();

			if (error != null)
			{
				DebugConsole.LogWarning($"[RelayMods] {error}");
				DialogUtil.CreateConfirmDialogFrontend(ModText.DOWNLOAD_TITLE, error);
				return;
			}

			DebugConsole.Log("[RelayMods] Synchronizing the mods.");
			foreach (RelayMod mod in workshop)
				global::Steamworks.SteamUGC.SubscribeItem(new global::Steamworks.PublishedFileId_t(mod.SteamId));
			if (workshop.Count + fromHost.Count > 0)
				RelayModShare.EnableAfterRestart(workshop.Concat(fromHost));
			KMod.Manager manager = Global.Instance.modManager;
			foreach (KMod.Mod mod in toEnable)
				mod.SetEnabledForActiveDlc(true);
			foreach (RelayMod extra in diff.Extra)
				foreach (KMod.Mod mod in manager.mods.Where(mod => mod.IsEnabledForActiveDlc() && !IsOwn(mod) && extra.Matches(new RelayMod { StaticId = mod.staticID ?? string.Empty, SteamId = WorkshopId(mod) })))
					mod.SetEnabledForActiveDlc(false);
			if (!manager.Save())
			{
				DialogUtil.CreateConfirmDialogFrontend(ModText.TITLE, ModText.SAVE_FAILED);
				return;
			}
			DebugConsole.Log($"[RelayMods] Saved the mod list to {KMod.Manager.GetDirectory()}");

			RelayRejoin.Remember(ip, port);
			App.instance.Restart();
		}
	}
}
