# How the relay works

The server does **not** simulate the colony. One player's game does: the **master**. The server forwards packets and keeps the colony's save.

## Roles

| Peer | What it sees | Mod behaviour |
|---|---|---|
| First to connect (master) | Framed messages (`RelayProtocol`) | Hosts through `RelayHostTransport` |
| Everyone after | Ordinary mod packets | Unchanged: the relay looks like a direct LAN host with id 1 |

Players get the id `peer.Id + 2`, the same a direct host assigns and the same the mod derives from `RemoteId + 2`. Only the master link is framed (`Shared/Networking/Dedicated/RelayProtocol.cs`, compiled into both sides). The framing is not an `IPacket`, so it does not change the packet registry fingerprint.

The connect request is the key `ONI_TOGETHER` followed by an instance token, the relay protocol version, the active and owned DLC ids, the PC's performance score and the player's name. A direct LAN host reads only the key.

## Session flow

1. A player connects. The server reads the DLC list from its colony's save header and refuses a player whose declared DLC cannot load it (Spaced Out! must be on exactly for Spaced Out! colonies; content packs must be owned), with the reason shown in the game. The first accepted player is the master; the relay tells it whether it holds a colony.
2. The master downloads that colony, loads it (which drops the connection) and reconnects. The relay keeps the slot for that game instance while it loads (see "While the host loads"). Until it hosts, the master has no active client session: duplicants, critters and buildings set themselves up as client or host once, when a session becomes active, so a client session here would leave the whole world in client mode. A world that was not loaded from the server's colony (for example a client's world after a reconnect) is never hosted; the master loads the server's colony instead.
   If the master's game still refuses the colony (its own DLC check is the authoritative one), the mod tells the server in its disconnect message and the slot is free at once.
3. The master sends `HostReady`. Other players are refused until then.
4. Players join with the normal flow: state request, save from the master's live world, load, reconnect.
5. Every game save by the master (autosave, manual, or the one made for a joining player) is uploaded and replaces the server's `current.sav`.
6. When the master leaves or crashes, the fastest connected player takes over: it loads the stored colony and hosts. The server sends the same colony to everyone else at once, so they load it at the same time. The new host stays paused until they are back (at most 15 seconds); whoever is later loads the world from the new host. If the new host fails, the next player is tried. A leaving host saves to the server first, except with "quit without saving": then everyone continues from the newest save on the server, also with `LiveTakeover`. After a crash, progress since the last save is lost (at most five minutes of play with others connected, otherwise since the last game save).
7. When the last player leaves, the colony is saved; the next player to join hosts from it.
8. Every mod measures its PC (CPU, reduced for little memory or few threads) and sends the score. If a player at least 25% faster has been connected for 30 seconds, the host hands over and stays as a player. At most once every five minutes. `PreferFastestHost` / `ONI_PREFER_FASTEST_HOST=false` turns this off. A player with a high ping is ranked lower.

A host that shows the game's crash screen reports it at once; a host whose process is gone is noticed after `HostTimeoutSeconds`. If the host saved right before leaving or handing over, the others keep their world and only the new host loads (`KeepWorldOnTakeover`). Unless `LiveTakeover` is on, the new host reloads the world; it does not continue a client's own copy. If the server connection drops while hosting, the mod saves the colony on the master's machine.

The master stores the downloaded colony as `<name> (Dedicated)` so it does not overwrite that player's own save of the same colony.

## While the host loads

A game cannot stay connected while it loads a world. Its slot is reserved for it meanwhile. The loading game sends a short UDP message every 2 seconds; if the server hears nothing for 15 seconds, the slot is free. So a game that crashed or was closed while loading does not block the server.

## Live takeover (experimental, off by default)

With `LiveTakeover` / `ONI_LIVE_TAKEOVER=true` nobody reloads, not even the new host. It continues the copy of the world it already shows:

1. Duplicants get their brain, sensors and chores back and drop the work state they mirrored.
2. Critters have no chore table on a client. They are written to memory like in a save and created again, with the same NetId.
3. The old host turns into a client, the others keep playing.
4. When the others are back, the new host sends the NetIds of all items. Missing items are added, loose items the host does not know are removed.

If the new host is still loading it answers `LiveFailed`, and everyone loads the stored colony as before. If the switch itself fails, it leaves and the next player takes over from the stored colony. Before every live takeover the server keeps a copy of the save.

A client's copy is not an exact copy of the host's world: a few items, fields and grid cells can differ. Whatever differs on the new host becomes the truth. That is why it is off by default.

## Managing without joining

The main menu (*Multiplayer*, *Dedicated Servers*) keeps a list of servers. The list asks every server with a connection that uses the key `ONI_RELAY_MANAGE` instead of the normal one. Such a connection is no player: it takes no slot, never hosts and only speaks the admin frames. The server answers with `ManageInfo` (name, colony, cycle, players) without a login; everything else needs the admin password. At most eight of them, three per address; without a login they end after 60 seconds.

- **Upload:** the request carries size and SHA-256 and is sealed like every admin request. The save follows as `SaveBegin`/`SaveData` and is only stored if size, hash and save header are right.
- **Download:** the sealed reply carries the SHA-256, the mod checks it before writing the file. It never overwrites a local save.
- **Stored colonies** are in `saves/library`, at most 100. Loading one disconnects everyone and first stores the last save of the colony played now there, so it is not lost to the backup rotation.
- Only files the server lists can be loaded, downloaded or deleted. The colony in play cannot be deleted.

## Mods

Right after connecting, the server sends `ColonyMods` and the player answers with its own active mods. Everything else it sends is held back until then. In the menu the mod compares both lists, leaves on a difference and asks: enable what is installed and restart, or join anyway. It never subscribes to Workshop mods.

| `ModCheck` | May join | May host |
|---|---|---|
| `Off` | everyone | everyone |
| `Warn` | everyone, after a question | players with all mods |
| `Strict` | exactly the same mods | exactly the same mods |

Mods match by Workshop id or static id. ONI Together itself and pure translations are left out. Versions are stored but not compared. If nobody connected may host, the remaining players are disconnected with the reason. The list is stored in `current.mods.json` and follows the host; when it changes, the previous save is kept in `saves/before-mod-change`. Without a list, the first host's game compares the mods stored in the save itself.

Packets of mods that use the ONI Together API are forwarded like any other. Joining anyway without such a mod fails at the packet check of the host.

## Save transfer

A save is split into 32 KB parts on eight channels, so the send window of one channel does not limit it, and parts may arrive in any order. For a joining player and a hard sync the host uploads its save once and the server sends it to the players. If no upload arrives within 10 seconds, the host sends the save itself.

Measured with 8 MB over a simulated connection without a bandwidth limit: 80 ms ping 11.1 s before, 1.0 s now; with 1% packet loss 21.7 s before, 2.9 s now.

## First start

The server needs a colony. Put a `.sav` into the server's saves directory (without `--save` the newest one is used), or pass `--save "Colony Name"` to take it from the saves directory or from the game's own save folders. From then on the stored colony wins, also after a restart.

## Limits that disconnect

A reliable packet is never dropped silently, because the game would desync. A player who sends an oversized packet or floods reliable packets (more than ten seconds' worth of `RateLimitMessagesPerSecond` at once) is disconnected. Only unreliable packets are dropped by the rate limit. The master is not rate limited.

## Known limitations

- Tested with three instances on one PC (leave, crash, handover, last player). Not yet tested on separate PCs or over the internet.
- Loading another save while hosting through the relay ends the relay session; that world is then played alone, not hosted.
- No TCP save transfer behind the relay.
- Refusals show their reason in the game. A mod from before the relay rework shows its generic "connection rejected" message.
- The master needs the LiteNetLib LAN transport.

## Testing with the real game

1. Build the mod and start the server with a colony as above.
2. Game 1: join by LAN with the server's address and port. It should download the colony, load it, and report "server started".
3. Game 2: join the same address. Check that dig and build orders from both sides show up.
4. Save in game 1; the server log should report the received colony.
5. Quit game 1; game 2 should take over, reload and host from the saved state.
