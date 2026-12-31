![Logo](https://i.imgur.com/GCIbhpn.png)

[README](README.md) · [License (Mod)](LICENSE.md) · [License (Dedicated Server)](ONI_Together_DedicatedServer/LICENSE.md)

# ONI Together: An Oxygen Not Included Multiplayer Mod

> **Work in progress.** Not to be confused with [onimp/oni_multiplayer](https://github.com/onimp/oni_multiplayer).

A multiplayer mod for _Oxygen Not Included_ built around a host-authoritative simulation, **OxySync**, a modern networking framework, **OxyRecon**, a reconciliation engine, and a lobby system supporting Steam, LAN, and custom transports.

Join the [Discord](https://discord.gg/jpxveK6mmY)

Steam workshop: [You can find its workshop page here](https://steamcommunity.com/sharedfiles/filedetails/?id=3630759126)

---

## Demo

![Multiplayer Demo](https://i.ibb.co/G136FH2/download.jpg)

---

## Features

### Networking and architecture

- **Host-authoritative simulation** — the host owns game state; clients apply authoritative state and send commands for player actions.
- **OxySync** — a modern networking framework with `[SyncVar]`, `[Command]`, `[ClientRpc]`, `[TargetRpc]`, interest groups, network transforms, codecs, and state-machine synchronization.
- **OxyRecon** — a reconciliation engine that compares world, region, and chunk presence between host and clients, applies authoritative snapshots, skips unchanged or fogged chunks.
- **Lobby system** — host configuration, public/private lobbies, passwords, lobby browser, join by code, and Steam friends.
- **Transports** — built-in Steamworks and LiteNetLib support, plus a custom transport API for third-party mods.
- **Save transfer and synchronization** — hard sync, chunked save transfer, automatic TCP save transfer for supported transports, fallback transfer, and reconnect support.
- **In-game networking tools** — network overlay, connection indicators, packet tracking, profiling, and developer diagnostics.

### Gameplay synchronization

- **Duplicants** — positions, animation, chores and errands, priorities, skills, vitals, status items, effects, consumption, tool use, and move-to actions.
- **Critters and eggs** — spawn authority, removal, vitals, temperature, overcrowding, Minnow, and SweepBots.
- **Buildings and construction** — building lifecycle reconciliation, placement, utility building, deconstruction, cancellation, replacement, construction progress, orientation, facades, materials, priority, temperature, utility connections, storage, generators, batteries, reactors, and side-screen settings.
- **World interaction** — digging, falling objects, ground items, pickup, world damage, conduits, logic, and research.
- **Plants** — lifecycle presence, growth state, mutations, plot orders, and chunk-based reconciliation.
- **Colony systems** — research, notifications, schedules, assignments, immigration, and printing pod interactions.
- **Social and UI** — player cursors with viewport and tool visualizers, chat, ping markers, trails, and Discord/Steam rich presence.

### Developer tools and API

- **In-game unit tests** — open ONI’s dev tools and go to **Multiplayer → Unit Tests**.
- **OxySync and OxyRecon devtools** — inspect synced behaviours and reconciliation diagnostics.
- **Public API** — `ONI_Together_API` provides session info, custom packets, networked spawning, entity lookup, and custom transport registration for third-party mods. See [Wiki](https://github.com/Lyraedan/Oxygen_Not_Included_Together/wiki).

---

## Status

This mod is actively developed and still a work in progress. Many gameplay systems are implemented, but not every ONI system is fully covered yet, and bugs or desynchronization can still occur.

A public Trello board tracks what has been done and what is coming next: [ONI Together Trello](https://trello.com/b/kq7yVWyU/oxygen-not-included-together)

---

## Playing Multiplayer

Open the **Multiplayer** menu from the main menu to:

- **Host World** — configure lobby visibility, password, and lobby size.
- **Browse Lobbies** — find and join public lobbies.
- **Join by Code** — join a lobby using its code.
- **Join via Steam** — open the Steam friends list to invite or join friends.

The host runs the simulation; clients receive authoritative state and send commands for their actions.

---

## Found an issue?

Raise it on the issues page and make a bug report on the Discord.

Please include a video if you can — it makes reproducing issues much easier.

---

## Looking for Custom Transports?

You can find custom transports here: https://github.com/Lyraedan/ONI-Together-Transports

---

## Building from Source

1. **Install a current .NET SDK**  
   The solution targets `netstandard2.1` and uses current C# preview features. The current codebase builds with the .NET 9 SDK; older SDKs may fail to compile newer syntax.

2. **Clone the repository**

   ```bash
   git clone https://github.com/Lyraedan/Oxygen_Not_Included_Together.git
   ```

3. **Create your local build configuration**  
   Copy `Directory.Build.props.default` to `Directory.Build.props.user` and adjust the paths:

   ```xml
   <Project>
     <PropertyGroup>
       <GameLibsFolder>C:\Program Files (x86)\Steam\steamapps\common\OxygenNotIncluded\OxygenNotIncluded_Data\Managed</GameLibsFolder>
       <ModFolder>E:\Documents\Klei\OxygenNotIncluded\mods\dev</ModFolder>
     </PropertyGroup>
   </Project>
   ```

   - `GameLibsFolder` points to ONI’s `OxygenNotIncluded_Data/Managed` folder.
   - `ModFolder` points to your local ONI dev mods folder.

4. **Restore build tools**

   ```bash
   dotnet tool restore
   ```

5. **Build the solution**

   ```bash
   dotnet build ONI_Together.sln
   ```

   The first build generates `PublicisedAssembly/`. Do not edit or commit this folder.

6. **Linux note**  
   Linux users may need additional setup for the publiciser. See the [wiki instructions](https://github.com/Lyraedan/Oxygen_Not_Included_Together/wiki/Setting-up-publiciser-requirement-on-Linux).

---

## Dedicated server (experimental)

A standalone server that keeps the colony and lets another player take over when the host leaves. See [ONI_Together_DedicatedServer](ONI_Together_DedicatedServer/README.md).

---

## Debugging the Game

To attach a managed debugger (e.g. Visual Studio) directly to a running ONI instance:

### 1. Find the Unity version

Check your player log at `%APPDATA%\..\LocalLow\Klei\Oxygen Not Included\Player.log` — the first few lines will show the Unity version (e.g. `Unity 2022.3.62f2`).

### 2. Grab the development player binaries

Download that exact Unity version from [unity.com/releases](https://unity.com/releases/editor/archive) and navigate to:

```
Editor\Data\PlaybackEngines\windowsstandalonesupport\Variations\win64_development_mono\
```

Copy these three files to ONI's installation folder, renaming `WindowsPlayer.exe` → `OxygenNotIncluded.exe`, replacing the originals:

- `WindowsPlayer.exe` → `OxygenNotIncluded.exe`
- `UnityPlayer.dll`
- `WinPixEventRuntime.dll`

> **Backup the originals first!** Otherwise you'll need to verify game files via Steam to restore them.

### 3. Enable the debugger wait flag

Open `OxygenNotIncluded_Data\boot.config` in a text editor and append:

```
wait-for-managed-debugger=1
player-connection-debug=1
```

### 4. Attach Visual Studio

Launch the game via Steam — it will pause at a message box waiting for a debugger. Make sure you have [Visual Studio Tools for Unity](https://learn.microsoft.com/en-us/visualstudio/gamedev/unity/get-started/getting-started-with-visual-studio-tools-for-unity) installed, then in VS go to **Debug → Attach Unity Debugger** and select the game instance.

---

## Contributing

Contributions are welcome. If you have improvements, fixes, or new features, feel free to open a Pull Request.

Please make sure your changes are clear and well-documented where necessary.

Any contributor who makes a significant contribution will be credited on the ONI Together Workshop page as my way of showing appreciation and crediting them for their work.

> All contributors are independent developers.

## AI Notice

Some contributors use AI in their contributions. These models vary from ChatGPT, Gemini, etc.

> Personally I am not against the use of AI. I believe AI is a tool, not a solution. If you're a contributor who uses AI, that's fine — I will however personally review it.

AI is basically an intern who knows everything about everything, but without proper oversight, it'll take the most overcomplicated route imaginable when an obvious shortcut is sitting right there. You have to use it like a tool, not fall for that "make no mistakes" nonsense.

Whilst I am not against fully AI generated PR's, do note that I will be reviewing them personally. And I would at least request you manually code review what it makes yourself. That way we can communicate better and potentially find better ways of implementing features.

---

## License

This project has a custom license.
Please see [LICENSE.md](LICENSE.md).

Copyright (c) 2025 - 2026 Luke Rapkin
