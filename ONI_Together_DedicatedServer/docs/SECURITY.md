# Security

## Trust boundaries
- Only clients with handshake key `ONI_TOGETHER`, a matching relay hello and a free lobby slot are accepted. The server trusts the **master** (the first to connect) with the simulation and the stored colony: **whoever connects first while no master is present can replace the stored save** (backups are kept). There is no live host migration.
- User-controlled paths are sandboxed. `SaveStore` writes only inside saves dir; atomic temp+move; backups. `ResolveSaveFilePath` confines; external absolute save reads require `ONI_ALLOW_EXTERNAL_SAVE_PATHS=true`. `PathSandbox` rejects `..`, rooted escapes, control chars, unsafe filenames.
- Config saved atomically. `Sanitize()` clamps ports/tick/rate/size, caps string lengths, strips control chars, de-dupes/cleans DLC ids, removes required∩forbidden.
- Save loading caps `MaxSaveBytes`; no execution of save content.

## Network hardening
- Handshake key + max lobby. Optional `ONI_DISCOVERY_TOKEN`. `ONI_DISCOVERY_ENABLED`.
- Packet size caps `ONI_MAX_PACKET_SIZE` / `MaxMessageSize` and a connection payload cap. Per-peer rate limit (`ONI_RATE_LIMIT_MESSAGES_PER_SECOND`): excess unreliable packets are dropped; a reliable flood or an oversized packet disconnects the peer, because silently dropping reliable game traffic would desync.
- Malformed packets caught; no crash. Console line length capped; CLI arg length capped. No command injection (no shell invocation). No secrets logged. `VerbosePacketLogging` logs type/size not payload.
- SIGINT/SIGTERM graceful; `--non-interactive` for containers. `reloadconfig` re-reads live config without restarting transport or dropping players; `Ip`/`Port`/`Transport` require manual restart; not a security boundary.

## DLC ownership (Klei requirement)
- `DlcCheckMode` Off/Declared/Required; `ONI_REQUIRED_DLC_IDS`, `ONI_FORBIDDEN_DLC_IDS`, `ONI_SERVER_ACTIVE_DLC_IDS`, `ONI_REQUIRE_DLC_DECLARATION`, `ONI_DLC_CHECK_MODE`.
- `DeclaredDlcOwnershipVerifier` enforces **client-declared** owned/active DLC + server match. **This cannot cryptographically verify Klei/Steam ownership.** Combine with existing ONI client-side ownership + `SaveHelper.SavegameDlcListValid` + `GameStateRequestPacket.ActiveDlcIds`. True ownership needs Klei/Steam integration (blocked).
- Existing client-side DLC-mismatch checks help but server must still enforce.
- Always: the server reads the stored colony's DLC list from the save header and refuses players whose declared DLC cannot load it, before they can take the host slot. The declaration can be faked; the game's own check on each player's copy is what enforces ownership. The server never runs or ships DLC content.

## Admin access
- Off unless a password is set. Stored is only a key derived with PBKDF2-SHA256 (100,000 rounds) and a random salt.
- The password is never sent: the server sends a challenge, the game answers with an HMAC. Every request carries an HMAC and a counter, so it cannot be forged, changed or repeated. Contents are not encrypted. Someone who records a login can try passwords offline, so use a long one.
- Five wrong passwords from one address lock it for five minutes. A new connection needs a new login.
- Settings are limited to a fixed list and checked; only backups from the list can be restored. Paths, address, port and the password cannot be changed in the game.

## Whitelist and banlist
- Both work with Discord user ids, off by default. The mod takes the id from Discord Rich Presence. With Rich Presence turned off or Discord closed there is none, and while the whitelist is on or someone is banned such a player is refused.
- The id is declared by the player's game and travels unencrypted. A changed mod can fake it, and a second Discord account gets around a ban. The server's admins see the Discord names and ids of connected players. The name is only shown, the id decides.
- Whitelist changes apply to new connections, also to reconnects after loading. A ban disconnects at once. Managing the server without joining is not limited by the lists.

## Join password
- Off by default, at least 4 characters. Stored is only a salt and a derived key, and the password is never sent: the server sends a challenge, the game answers with an HMAC. Nothing of the colony is sent before that.
- Five wrong passwords from one address lock it for five minutes. Behind a proxy that is not in `TrustedProxies` that hits everyone.
- Setting it in the game sends the derived key, not the password. Admin requests are not encrypted, so someone who reads along there can join. Set it on the console or with `ONI_JOIN_PASSWORD` if that matters.
- Whoever connects first takes the host slot for up to 20 seconds while the password is checked.

## Mods
- The server sends no mod files. Missing mods come from the Steam Workshop after the player agreed. Mod lists are declared by the player's game and can be faked.

## Container
Non-root `app`, no root, no package manager runtime, `/data` volume, `--health-check`. No secrets in image.

## Not a full security audit
No auth of individual clients beyond key + optional DLC; no TLS (LiteNetLib relay; not introducing without protocol support); no protection against a malicious master (master runs sim). Do not expose to untrusted networks without firewall.
