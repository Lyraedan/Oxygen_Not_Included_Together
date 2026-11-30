# Linux

Built and run on Ubuntu, x64 and arm64: the package, the start script, the systemd service and the AppImage, with a test client (upload, load, restart, join, last save on stop). Not tried yet: other distributions.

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

## Build
`sh scripts/publish-linux.sh Release <out-dir> linux-x64|linux-arm64`. `make-appimage.sh <publish-dir> [out]` needs `appimagetool` on Linux. Without FUSE start the AppImage with `APPIMAGE_EXTRACT_AND_RUN=1`.
