[README](README.md) · [License (Mod)](../LICENSE.md) · [License (Dedicated Server)](LICENSE.md)

# ONI Together Dedicated Server

A small standalone server that players join instead of joining each other. It keeps the colony, decides which player hosts it, and keeps the session going when that player leaves or crashes.

## Does the server need the game installed?

**No.** The server needs no game files, no Steam and no DLC. It does **not** simulate the colony: one connected player's game does (the **master**). So the colony only runs while at least one player is connected, and every player needs the game and the mod.

## What it does

- **Joining:** players join through the LAN screen with the server's IP and port. The first one downloads the server's colony and hosts it, the others join as in a normal LAN game.
- **Host takeover:** when the master leaves or crashes, another connected player takes over from the stored colony and everyone else reloads into it.
- **Fastest PC hosts:** every mod measures its PC. A clearly faster player who joins later takes over hosting.
- **Colony storage:** every save made by the master is stored on the server, written atomically, with rotated backups. The last player to leave saves, the next one to join continues there.
- **DLC match:** players whose game cannot load the colony are refused with the reason, before they can take the host slot.
- **Mod match:** the server remembers the colony's mods and tells every player before the world loads. The game offers to enable what is installed and lists what is missing. It never subscribes to Workshop mods. Only players with all mods can host.
- **ONI Together API:** packets of mods that use the API pass through the server unchanged.
- **Managing it in the game:** main menu, *Multiplayer*, *Dedicated Servers*: add servers, join, and with the admin password upload saves from the PC or the cloud, load, download and delete them, settings, players, host, mods, stop. The same window is in the pause menu.
- **Reverse proxy:** works behind an HTTP proxy such as Nginx Proxy Manager, see [docs/REVERSE_PROXY.md](docs/REVERSE_PROXY.md).
- **Dead colony:** when all duplicants are dead, the last save with living ones is kept in the stored colonies.
- **Path detection:** data folder, newest save, colonies in the game's save folders and Steam libraries are found automatically.

Details: [docs/RELAY.md](docs/RELAY.md)

## Quick start

1. Get or build the server (see [Build](#build)).
2. Put a colony (`.sav`) into the server's `saves` folder. If the game is installed on the same PC, `--save "Colony Name"` finds it there. Or set an admin password and upload the colony from the game (*Multiplayer*, *Dedicated Servers*).
3. Start it and open **UDP 7777** in the firewall. For players outside your network, forward UDP 7777 in the router.
4. In the game: *Multiplayer*, *Dedicated Servers*, add the server's IP and port `7777`, *Join*. The LAN screen works too.

With Docker:

```sh
echo 'ONI_ADMIN_PASSWORD=choose-at-least-8-characters' > ONI_Together_DedicatedServer/.env
docker compose -f ONI_Together_DedicatedServer/docker-compose.yml up -d --build
```

After the first start the server continues its own stored colony. All players need the same mod build, and the server must use the same relay protocol version.

| Platform | Guide | State |
|---|---|---|
| Windows | [docs/WINDOWS.md](docs/WINDOWS.md) | built and run |
| Linux x64 / arm64 | [docs/LINUX.md](docs/LINUX.md) | built and run on Ubuntu (package and systemd), with a test client |
| Docker x64 / arm64 | [docs/DOCKER.md](docs/DOCKER.md) | built and run on Ubuntu, with a test client; not tried on ZimaOS |
| macOS | [docs/MACOS.md](docs/MACOS.md) | scripts only |

More: [setup](docs/SETUP.md), [security](docs/SECURITY.md)

## Updates

On every start the server asks GitHub for the latest ONI Together release. If it is newer, the server downloads its build for this platform, checks the SHA-256 sum and replaces its own program. Started by one of the launchers or systemd, it restarts at once; started directly, the new version runs from the next start. Your data is not touched.

Nothing is updated when `AutoUpdate` is off, in Docker (pull the new image instead), for builds you made yourself, or when the server may not write to its own folder (like the systemd package in `/opt`). Then the log says so.

## Where data is stored

The first match wins:

1. `--config-dir` and `--save-dir`
2. `ONI_SERVER_CONFIG_DIR`, then `ONI_DATA_DIR` (saves: `ONI_SERVER_SAVE_DIR`)
3. Linux: systemd's `STATE_DIRECTORY`
4. a `data` folder next to the program that contains `saves/` or `multiplayer_settings.json`
5. the user's application data folder, `ONI_Together_DedicatedServer` (Windows: `%AppData%`, Linux: `~/.config`, macOS: `~/Library/Application Support`)

Do not put the `data` folder inside the mod folder, mod updates replace it.

What is in it:

```
data/
├── multiplayer_settings.json   all settings, also the admin and join password (only as derived keys)
├── heartbeat                   touched while the server runs, for health checks
├── logs/server.log             only with LogToFile
├── mods/                       mods the owner uploaded: <id>.zip and mods.json (which are offered)
└── saves/
    ├── current.sav             the colony
    ├── current.json            its real name and the mods it uses
    ├── library/                saves you keep: uploaded, or kept before another colony was loaded
    └── backups/                every automatic backup
        ├── current.1.sav …     the last saves, newest is 1 (SaveBackupCount)
        ├── timed-*.sav         every BackupIntervalMinutes, kept BackupKeepDays
        └── before-mods-*.sav   the save before the host changed the mods
```

Older servers had `saves/scheduled/`, `saves/before-mod-change/`, `current.colony` and `current.mods.json`. They are moved into this layout on start.

## Command line

| Option | Meaning |
|---|---|
| `--config-dir <path>` (`--data-dir`) | Config and data directory |
| `--save-dir <path>` | Saves directory |
| `--save <name or file>` | First colony (default: newest in the saves directory) |
| `--ip <address>`, `--port <n>` | Default `0.0.0.0`, UDP `7777` |
| `--max-players <n>` | Default 4, at most 16 |
| `--tick-rate <hz>` | Poll rate while nobody is connected, 10-240 (default 60) |
| `--server-name <name>` (`--name`) | Name shown in LAN discovery |
| `--non-interactive` (`--headless`) | No console input |
| `--verbose` | Log relayed packets |
| `--health-check` | Exit 0 if a server using the same data directory is running, otherwise 1 |
| `--version`, `--help` | |

Console commands: `help`, `status`, `players`, `mods`, `adminpassword`, `joinpassword`, `save`, `saves`, `backup`, `reloadconfig`, `whatis`, `quit`.

## Settings

Stored in `multiplayer_settings.json`, created on the first start. The most useful ones can also be set by environment variable:

| Setting | Variable | Default |
|---|---|---|
| `Port` | `ONI_PORT` | 7777 |
| `WhitelistEnabled`, `Whitelist`, `Banlist` (Discord id: name) | managed in the game | off, empty |
| `HardSyncInterval` (cycles, 0 = off), `PauseOnDisconnect`, `GameTickRate` (20, 30, 60, 90, 120, 128): used by whoever hosts, instead of their own lobby settings | managed in the game | 0, false, 60 |
| Join password | `ONI_JOIN_PASSWORD`, `joinpassword` in the console | off |
| `BackupIntervalMinutes` (0 = off), `BackupKeepDays` | managed in the game | 0, 7 |
| `RestartTimes` (local time, for example `["04:00"]`) | managed in the game | none |
| `MaxLobbySize` (at most 16) | `ONI_MAX_PLAYERS` | 4 |
| `SaveFile` | `ONI_SAVE_FILE` | newest save |
| `HostTimeoutSeconds` (a host whose process is gone) | `ONI_HOST_TIMEOUT_SECONDS` | 3 |
| `TimeoutSeconds` (other players) | `ONI_TIMEOUT_SECONDS` | 10 |
| `KeepWorldOnTakeover` | `ONI_KEEP_WORLD_ON_TAKEOVER` | true |
| `WebSocketEnabled` (TCP, for reverse proxies) | `ONI_WEBSOCKET_ENABLED` | true |
| `TrustedProxies` (IPs whose `X-Forwarded-For` counts) | `ONI_TRUSTED_PROXIES` | none |
| `PreferFastestHost` | `ONI_PREFER_FASTEST_HOST` | true |
| `AutoUpdate` | `ONI_AUTO_UPDATE` | true |
| `ModCheck` (`Off`, `Warn`, `Strict`) | `ONI_MOD_CHECK` | Warn |
| `IgnoredMods` (static or Workshop ids) | `ONI_IGNORED_MODS` | none |
| `RequiredMods` (static or Workshop ids every player needs, also in `Warn`) | `ONI_REQUIRED_MODS` | none |
| admin password, stored only as a derived key | `ONI_ADMIN_PASSWORD` | none (off) |
| `SaveBackupCount` | `ONI_SAVE_BACKUP_COUNT` | 5 |
| `RateLimitMessagesPerSecond` | `ONI_RATE_LIMIT_MESSAGES_PER_SECOND` | 600 |
| `DiscoveryEnabled` | `ONI_DISCOVERY_ENABLED` | true |
| `LogToFile`, `LogLevel` | `ONI_LOG_TO_FILE`, `ONI_LOG_LEVEL` | false, Info |

## Build

```sh
dotnet build ONI_Together_DedicatedServer/ONI_Together_DedicatedServer.csproj -c Release
dotnet test ONI_Together_DedicatedServer.Tests/ONI_Together_DedicatedServer.Tests.csproj -c Release
```

Self-contained packages, from the `ONI_Together_DedicatedServer` folder (no .NET needed on the target):

```sh
pwsh ./scripts/publish-windows.ps1
sh ./scripts/publish-linux.sh Release ./artifacts/linux-x64 linux-x64
bash ./scripts/publish-macos.command osx-arm64 Release
```

`publish-windows.ps1` empties its output folder first. Keep server data somewhere else.

## Limitations

- A takeover reloads the world and leaves the game paused. If the host saved and left or handed over, only the new host loads (about 4 to 6 seconds with a small colony) and everyone else keeps their world. After a crash everyone loads at the same time.
- After a crash, progress since the last stored save is lost. While others are connected and the game runs, the master saves every five minutes, which causes a short hitch.
- Real games were tested with up to three instances on one Windows PC, not on separate PCs or over the internet. On Linux and in Docker the server was tested with a test client that speaks the protocol, not with a running game.
- No encryption and no player authentication. Whoever joins first while nobody hosts can replace the stored colony (backups are kept), so only let people you trust reach the port.
- DLC ownership is declared by the player's game. The game's own check is what enforces it.
- The server cannot load mods itself. Players can download mods the owner uploaded. Only upload mods whose author allows that, see the [license](LICENSE.md).
- Server-side simulation is not part of this yet, see [TODO.md](../TODO.md).
