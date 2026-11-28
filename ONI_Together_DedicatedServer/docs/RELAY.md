# How the relay works

The server does **not** simulate the colony. One player's game does: the **master**. The server forwards packets and keeps the colony's save.

## Roles

| Peer | What it sees | Mod behaviour |
|---|---|---|
| First to connect (master) | Framed messages (`RelayProtocol`) | Hosts through `RelayHostTransport` |
| Everyone after | Ordinary mod packets | Unchanged: the relay looks like a direct LAN host with id 1 |

Players get the id `peer.Id + 2`, the same a direct host assigns and the same the mod derives from `RemoteId + 2`. Only the master link is framed (`Shared/Networking/Dedicated/RelayProtocol.cs`, compiled into both sides). The framing is not an `IPacket`, so it does not change the packet registry fingerprint.

The connect request is the key `ONI_TOGETHER` followed by an instance token, the relay protocol version, the active and owned DLC ids and the PC's performance score. A direct LAN host reads only the key.

## Session flow

1. A player connects. The server reads the DLC list from its colony's save header and refuses a player whose declared DLC cannot load it (Spaced Out! must be on exactly for Spaced Out! colonies; content packs must be owned), with the reason shown in the game. The first accepted player is the master; the relay tells it whether it holds a colony.
2. The master downloads that colony, loads it (which drops the connection) and reconnects. The relay keeps the slot for that game instance for 10 minutes. Until it hosts, the master has no active client session: duplicants, critters and buildings set themselves up as client or host once, when a session becomes active, so a client session here would leave the whole world in client mode. A world that was not loaded from the server's colony (for example a client's world after a reconnect) is never hosted; the master loads the server's colony instead.
   If the master's game still refuses the colony (its own DLC check is the authoritative one), the mod tells the server in its disconnect message and the slot is free at once.
3. The master sends `HostReady`. Other players are refused until then.
4. Players join with the normal flow: state request, save from the master's live world, load, reconnect.
5. Every game save by the master (autosave, manual, or the one made for a joining player) is uploaded and replaces the server's `current.sav`.
6. When the master leaves or crashes, the fastest connected player takes over: it loads the stored colony and hosts. Everyone else stays connected, waits, and then loads the world from the new host. If the new host fails, the next player is tried. A leaving host saves to the server first; after a crash, progress since the last save is lost (at most five minutes of play with others connected, otherwise since the last game save).
7. When the last player leaves, the colony is saved; the next player to join hosts from it.
8. Every mod measures its PC (CPU, reduced for little memory or few threads) and sends the score. If a player at least 25% faster has been connected for 30 seconds, the host hands over and stays as a player. At most once every five minutes. `PreferFastestHost` / `ONI_PREFER_FASTEST_HOST=false` turns this off. A player with a high ping is ranked lower.

A takeover reloads the world (about 10 to 25 seconds with a small colony); it does not continue a client's own copy. If the server connection drops while hosting, the mod saves the colony on the master's machine.

The master stores the downloaded colony as `<name> (Dedicated)` so it does not overwrite that player's own save of the same colony.

## First start

The server needs a colony. Put a `.sav` into the server's saves directory (without `--save` the newest one is used), or pass `--save "Colony Name"` to take it from the saves directory or from the game's own save folders. From then on the stored colony wins, also after a restart.

## Limits that disconnect

A reliable packet is never dropped silently, because the game would desync. A player who sends an oversized packet or floods reliable packets (more than ten seconds' worth of `RateLimitMessagesPerSecond` at once) is disconnected. Only unreliable packets are dropped by the rate limit. The master is not rate limited.

## Known limitations

- Tested with three instances on one PC (leave, crash, handover, last player). Not yet tested on separate PCs or over the internet.
- Loading another save while hosting through the relay ends the relay session; that world is then played alone, not hosted.
- No TCP save transfer behind the relay; joining uses the chunked UDP transfer.
- Refusals show their reason in the game. A mod from before the relay rework shows its generic "connection rejected" message.
- The master needs the LiteNetLib LAN transport.

## Testing with the real game

1. Build the mod and start the server with a colony as above.
2. Game 1: join by LAN with the server's address and port. It should download the colony, load it, and report "server started".
3. Game 2: join the same address. Check that dig and build orders from both sides show up.
4. Save in game 1; the server log should report the received colony.
5. Quit game 1; game 2 should take over, reload and host from the saved state.
