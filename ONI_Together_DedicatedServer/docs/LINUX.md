# Linux

Built and run on Ubuntu, x64 and arm64: the package, the start script and the systemd service, with a test client (upload, load, restart, join, last save on stop). Not tried yet: other distributions.

## Run
Unpack `linux-x64.tar.gz` (it carries the executable bits) and start `./ONI_Together_DedicatedServer.sh`. Nothing needs to be installed: .NET is included and ICU is not required. Open UDP 7777. Run it as a normal user, not root.

## Where data goes
The first match wins:
1. `--config-dir` / `--save-dir`
2. `ONI_SERVER_CONFIG_DIR`, then `ONI_DATA_DIR` (saves: `ONI_SERVER_SAVE_DIR`)
3. systemd's `STATE_DIRECTORY`
4. a `data` folder next to the program that contains `saves/` or `multiplayer_settings.json`
5. `$XDG_CONFIG_HOME` or `~/.config`, then `ONI_Together_DedicatedServer` (created when missing)

## First colony
Copy a `.sav` into the `saves` folder and start the server; the newest one is used. `--save "Colony Name"` also finds a colony in the game's own save folders.

## systemd
```sh
sudo mkdir -p /opt/oni-server && sudo tar -xzf linux-x64.tar.gz -C /opt/oni-server
sudo cp /opt/oni-server/oni-dedicated-server.service /etc/systemd/system/
sudo systemctl enable --now oni-dedicated-server
```
Data is kept in `/var/lib/oni-server`. The unit runs under a throwaway user, no account is needed.

## Backups and restarts
Scheduled backups are in `saves/backups` as `timed-*.sav`, they are only made if the colony changed. A scheduled restart warns the players, asks the host for a last save and ends the server with exit code 75. The start script, systemd (`Restart=on-failure`) and Docker (`restart: unless-stopped`) start it again. Started without any of them it stays off.

## Build
`sh scripts/publish-linux.sh Release <out-dir> linux-x64|linux-arm64`.
