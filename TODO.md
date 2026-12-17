# Dedicated Server TODO (`ONI_Together_DedicatedServer`)

> **Owner:** Malionaro
> **Coordination:** ItsLuke invited a PR for feedback and code review, and has handed control of the dedicated-server feature to Malionaro. Keep ItsLuke updated as progress is made.
> **Branch:** `dedicated-server-complete`, PR #277 against upstream `0.9`
> **Current implementation:** .NET 8 standalone LiteNetLib relay/listening server. It is not yet an independent, headless ONI simulation.
> **Scope:** We are currently focusing **only** on the dedicated server. Normal (non-dedicated) multiplayer work is owned/prioritized by ItsLuke and stays isolated from this effort.
> **Source of truth for notes:** Discord thread with ItsLuke (maintainer notes, re-shared 2026) + verified state of this repo. Facts below marked "verified" were checked against the code, built, tested, and run.

---

## Status summary (2026-12-17)

**Verified:**
- `dotnet test ONI_Together_DedicatedServer.Tests` → **247 passed / 0 failed** on Windows, also on Linux x64/arm64 (GitHub Actions). Includes the real relay over loopback UDP with stand-in peers.
- Mod and server build with 0 errors on top of upstream `0.9`.
- **In the game, up to three instances on one PC:** join, host takeover (hand over, leave, crash, killed game, faster player), last player saves for the next, mod match and mods from the server, API packets, admin window, whitelist/banlist, join password, reverse proxy tunnel, scheduled restart and backup. Details and numbers: PR #277, "Testing".
- Linux and Docker on Ubuntu x64/arm64 with a test client, also behind nginx with TLS.
- **Self-update** on Windows: v0.9.0 updated itself to v0.9.1 from a local fake release, a wrong checksum was refused.

**Done since the last update of this file:**
- Self-update on start from upstream GitHub releases (`SelfUpdate.cs`, `AutoUpdate` / `ONI_AUTO_UPDATE`), exit code 75 restarts it.
- Release workflow `.github/workflows/dedicated-server-release.yml`: builds Windows x64, Linux x64/arm64, macOS x64/arm64 for every published release and attaches them with SHA-256 sums.
- Mod download loop fixed: a Workshop mod without its own `staticID` (GasOverlay) was called `<id>.Steam.Local` as a server copy and was downloaded again after every restart. The copy now keeps the original `staticID`.

**Not done / open:**
- Separate PCs and real internet play; large colonies.
- macOS: not built or run; Luke tests on his Mac.
- The release workflow has not run yet (needs the PR merged and a release). Self-update is only tested on Windows.
- The mod download loop fix is not tested in the game yet (Luke, Mac, GasOverlay).
- A new host has to reload the world; the game stays paused after a takeover. Progress since the last stored save is lost after a crash.
- No player authentication, direct UDP is not encrypted. DLC ownership is declared, not Klei-verified.
- No server-side simulation (see "Final milestone").

---

## Review of the first implementation (Gemini, 2026-11-27) — fixed 2026-11-28

- Relay could not host with the current mod; master migration moved authority into a non-authoritative world; limits silently dropped reliable packets. → Relay rework (`docs/RELAY.md`).
- `Sanitize()` clamped 0 up to the minimum: `RateLimitMessagesPerSecond=0` became 1/s, `Port=0` became 1. → Too low now falls back to the default.
- `.bat`/`.sh`/`.command` launchers put config and saves into `data/` next to the app, i.e. inside the mod folder when shipped with the mod. → Launchers no longer override the per-user default.
- `.dockerignore` sat next to the Dockerfile while the build context is the repo root, so Docker ignored it and copied Windows `bin/`/`obj/`. → `Dockerfile.dockerignore`. The image also needs `Shared/Networking/Dedicated/` now.
- `--health-check` always printed `ok`. → Checks a heartbeat the running server writes.
- `SaveFile.FromFile` ignored `MaxSaveBytes`; headless scaffold passed `-nolog` next to `-logFile`; save messages bypassed the log file; `ResolveSaveFilePath` could fall back to an unchecked path. → Fixed.
- Added: `status` shows the host state; unchanged saves no longer rotate backups away.
- Still untested: macOS, ZimaOS.

## Direction agreed with ItsLuke

- ItsLuke is prioritizing seamless normal multiplayer; Malionaro is taking the dedicated-server feature forward, with full control ("do what you need to do", re-writes allowed, ItsLuke won't touch it).
- Work in this order: **Windows → Linux → Docker/ZimaOS → macOS**. macOS last; ItsLuke offered to build/test the macOS version and can test all three platforms.
- **Shipping:** short term the dedicated server app is shipped next to the mods DLL; long-term prefer separate downloadable server applications from **GitHub Releases** (`.exe`, `.app`; ItsLuke will host downloads) so mod updates cannot remove the app. The earlier launcher-script idea remains useful: `.bat`, `.sh`, `.command`. Standalone `.NET 8`; does not require building inside the mod.
- Keep configuration and save data outside the mod installation directory, because **mod updates nuke the mod directory**. Add any server-specific config there too. (Implemented.)
- Docker support accounts for **ZimaOS**: persistent storage + configurable networking. (Dockerfile/compose provided; not tested here.)
- **PR + review:** PR #277 against upstream `0.9`; progress updates on Discord.
- Keep dedicated-server work isolated. **Writing the setup guide is harder than implementation.** (`docs/SETUP.md`.)

---

## 1. Current implementation (verified)

- [x] Replace Riptide with LiteNetLib 1.3.1.
- [x] Configurable startup options + environment overrides.
- [x] Persistent paths outside mod directory.
- [x] Non-interactive, graceful shutdown, configurable tick rate (10-240).
- [x] Runtime smoke test + clean build.
- [x] Save persistence: server-owned atomic `current.sav`, rotated backups, autosave, manual `save`/`backup`, `SaveFile.SaveToFile`.
- [x] `MaxMessagesPerPoll` limit removed: it dropped reliable game packets (the config field is unused).
- [x] `MaxPacketSize`, `MaxMessageSize`, `RateLimitMessagesPerSecond`, `MaxSaveBytes`.
- [x] `--health-check`, `--version`, `PauseWhenEmpty`, `ONI_PAUSE_WHEN_EMPTY`, `ONI_NON_INTERACTIVE`, `ONI_MAX_MESSAGES_PER_POLL`, `ONI_MAX_PACKET_SIZE`, `ONI_MAX_MESSAGE_SIZE`, `ONI_RATE_LIMIT_MESSAGES_PER_SECOND`, `ONI_SAVE_AUTOSAVE_SECONDS`, `ONI_SAVE_BACKUP_COUNT`, `ONI_MAX_SAVE_BYTES`, `ONI_ALLOW_EXTERNAL_SAVE_PATHS`, `ONI_DISCOVERY_*`, `ONI_DLC_*`, `ONI_LOG_*`.
- [x] Self-contained builds for every release by the release workflow (not run yet), and self-update.
- [ ] **Not headless/server-authoritative.** Relay; the master client simulates; the session ends when it leaves.
- [ ] **No DLC Klei ownership verification.**
- [x] Mod match, API packets through the relay, in-game admin (not yet on separate PCs).
- [x] `LogToFile`/`LogLevel` + `ServerLogger` sink (key events + transport; console commands/save not fully file-routed).
- [x] `PauseWhenEmpty`: no packet processing while empty; persist server-owned state; resume on join. **No ONI sim to pause.** Integration test `PauseWhenEmptyIntegrationTests` proves `saves/current.sav`, no relay while empty, resume relay on join.

Relay model: the first client is the **master** and hosts; the relay gives joining players the ids a direct host would and frames only the master link (`Shared/Networking/Dedicated/RelayProtocol.cs`). UDP **7777**. No live master migration. Config `multiplayer_settings.json`; `MaxPacketSize=262144`; `RateLimitMessagesPerSecond=600`.

---

## 2. Known gaps / correctness notes

- [x] Host takeover: on leave, crash and to a faster player; last player saves for the next. See `docs/RELAY.md`.
- [x] Relay tested with three real game instances on one PC.
- [ ] Test on separate PCs and over the internet.
- [x] `reloadconfig` preserves players/master; no transport restart. (`Ip`/`Port`/`Transport` need manual restart.)
- [x] `PauseWhenEmpty` applied to relay packet processing; **not applied to any ONI simulation** (none).
- [x] `ServerLogger` structured console+file sink; transport routed; console commands/save not fully file-routed.
- [ ] No TLS; no per-client auth beyond key + DLC.
- [ ] No ONI version check; DLC checks are declared, not Klei-verified.
- [ ] `MaxMessageSize` == `MaxPacketSize` cap; LiteNetLib has own MTU limits.
- [ ] mac/Linux default paths: covered by tests, need a run on the real systems.
- [ ] LAN discovery optional token added; still not fully authenticated.

---

## 3. Platform roadmap

### Phase 1 — Windows
- [x] Self-contained `win-x64` `.exe` (`PublishSingleFile`, `--self-contained`).
- [x] `.bat` launcher.
- [x] Config/save paths survive app replacement (outside app; verified logic; not update-tested).
- [x] Windows setup guide (`docs/WINDOWS.md`, `docs/SETUP.md`).
- [x] PR #277 opened.
- [x] Send ItsLuke a progress update.
- [x] Release workflow and self-update. (runs with the first release after the merge)

### Phase 2 — Linux
- [x] Self-contained `linux-x64` build.
- [x] `.sh` launcher.
- [x] permissions/ports/persistent paths + systemd docs.
- [x] Verify Linux artifact on Linux (Ubuntu x64/arm64, systemd).

### Phase 3 — Docker / ZimaOS
- [x] Multi-stage `Dockerfile`.
- [x] `docker-compose.yml` persistent volumes + UDP.
- [x] Env vars.
- [x] Health check.
- [x] ZimaOS docs.
- [x] Build/run Docker (Ubuntu x64/arm64).

### Phase 4 — macOS
- [x] `.command`, `.app` script, publish script.
- [ ] Build/test on Mac; ItsLuke tests. (not here)

---

## 4. Release and collaboration
- [x] Release workflow `.github/workflows/dedicated-server-release.yml` (on published releases).
- [ ] First release with server builds. (after the merge)
- [x] PR #277 open against upstream `0.9`.
- [x] Progress updates.
- [x] Setup guide.

---

## 5. DLC ownership & compatibility
- [x] `DlcCheckMode` + `DeclaredDlcOwnershipVerifier`.
- [x] `RequiredDlcIds`, `ForbiddenDlcIds`, `ServerActiveDlcIds`, `RequireDlcDeclaration`.
- [x] DLC match + forbidden/required; sanitize overlap.
- [x] Backwards-compatible optional handshake DLC block.
- [x] Existing client-side checks referenced (`SaveHelper.SavegameDlcListValid`, `GameStateRequestPacket.ActiveDlcIds`, `STRINGS...DLCSYNC`) in docs.
- [ ] **Cryptographic Klei/Steam ownership verification.** (blocked; Klei requirement; needs game/Steam)
- [x] Colony DLC match: server reads `dlcIds` from the save header (`ONI/SaveHeader.cs`) and applies the mod's load rule (`Security/ColonyDlcCheck.cs`); refusals carry a reason the mod shows; a host whose game refuses the colony frees the slot (`HostAborted`). Cannot be turned off.
- [ ] Confirm `requiredDlcIds`/`forbiddenDlcIds` interplay in production.
- [ ] Server can't infer ownership without game. (noted)

---

## 6. Modding & ONI_Together API
- [x] Mods of the colony are stored, compared and synchronized (`docs/RELAY.md`). Loading mods on the server is not possible without the game.
- [x] ONI_Together API packets pass through the relay (tested in the game with a test mod).
- [x] Mods uploaded to the server can be downloaded by players; the copy keeps the mod's `staticID`, so it is not downloaded again and again.
- [ ] Download loop fix tested in the game (Mac, GasOverlay).
- [ ] Not prerequisite for base game. (deferred)

---

## Final milestone — Headless, server-authoritative ONI
> **NOT STARTED / BLOCKED.** Start after current server stable. Requires ONI runtime/game files + Klei + mod API. Currently impossible in this environment and not safely implementable offline. Honest status.

- [ ] Server holds save + world state. (partial: stores the host's latest game save; not an authoritative live state)
- [ ] Server-authoritative sim; no player master. (not; relay + player host)
- [ ] Clients send actions; authoritative state; render own. (not)
- [x] Nobody connected (relay): `PauseWhenEmpty` pauses packet processing + persists server-owned state. **Not authoritative ONI pause; no sim.**
- [ ] Remove the player master. (live migration removed; the first player still hosts)
- [ ] DLC re-eval no-game server. (noted)
- [ ] Modding/API re-eval. (deferred)

---

## Notes from maintainer discussion (condensed)
- Full control; rewrite; isolated.
- Shipping; config outside mod; mod updates nuke; env; order; Luke mac; ZimaOS; setup hard.
- Flawed master/slave; needs authoritative; can't swap.
- DLC ownership (Klei); client-side mismatch helps.
- Modding + API later; Luke API; base game first.
