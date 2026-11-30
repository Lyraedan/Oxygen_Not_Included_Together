# Docker

Built and run on Ubuntu, x64 and arm64, with a test client: upload, load, new container, join, last save on `docker stop`, another port, a folder instead of a volume. Not tried yet: ZimaOS, and a real game as the player.

The server needs neither the game nor Steam in the container. It only needs one UDP port.

## Start

From the repository root (Docker 23 or newer, for BuildKit):

```sh
echo 'ONI_ADMIN_PASSWORD=choose-at-least-8-characters' > ONI_Together_DedicatedServer/.env
docker compose -f ONI_Together_DedicatedServer/docker-compose.yml up -d --build
```

Or without Compose:

```sh
docker build -f ONI_Together_DedicatedServer/Dockerfile -t oni-together-dedicated-server .
docker run -d --name oni-together-dedicated --restart unless-stopped --stop-timeout 20 \
  -p 7777:7777/udp -p 7777:7777/tcp -v oni-data:/data -e ONI_ADMIN_PASSWORD=choose-at-least-8-characters \
  oni-together-dedicated-server
```

Forward UDP 7777 in the router or firewall for players from outside. TCP 7777 is only for a reverse proxy, see [REVERSE_PROXY.md](REVERSE_PROXY.md); it does not have to be open to the internet.

## First colony

The container starts empty. In the game: *Multiplayer*, *Dedicated Servers*, add the address, log in with the admin password, *Saves*, *Upload a save*, then *Load*. The first player who joins hosts it.

Without the game:

```sh
docker cp MyColony.sav oni-together-dedicated:/data/saves/
docker restart oni-together-dedicated
```

## Settings

`.env` next to `docker-compose.yml`: `ONI_ADMIN_PASSWORD`, `ONI_PORT` (port on the host), `ONI_SERVER_NAME`, `ONI_MAX_PLAYERS`, `ONI_MOD_CHECK`, `ONI_LIVE_TAKEOVER`, `ONI_SAVE_FILE`, `ONI_LOG_LEVEL`. A value set there wins at every start. What is left empty is taken from `/data/config/multiplayer_settings.json`, so changes made in the game survive a restart. Every other `ONI_*` variable from the README works too.

`.env` holds the password in plain text. Keep it out of version control.

## Data, updates, stopping

- Everything is in the volume `oni-data` (`/data/config`, `/data/saves`). It survives updates and a new container.
- Update: `git pull`, then the same `up -d --build`.
- `docker stop` asks the host for a last save and then stops. `Save and stop` in the game ends the server too, but `restart: unless-stopped` starts it again.
- With a folder instead of a volume (`-v ./data:/data`), the folder must be writable for user id 1654: `sudo chown -R 1654:1654 data`.
- Health: the server writes `/data/config/heartbeat` every 5 seconds; the container is unhealthy if it is older than 30 seconds.
- Logs: `docker logs -f oni-together-dedicated`.
- The search on the local network does not cross the Docker bridge. Add the server by address.
