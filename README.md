# Myria — MonoGame Client

Myria is an RPG built around character races and classes, jobs and skill
progression, monsters and quests, gathering and crafting, equipment and
loot, and social systems like guilds, parties, friends, and trading — the
full data model lives in the shared [`Myria.Lib`](https://github.com/MyriaGames/MyriaLib)
library and is consumed identically by all of Myria's clients. This
repository, **Myria.Mono**, is the MonoGame-based desktop client: a 3D,
navmesh-driven take on the game, currently in active early development.

## Current Status

Mono plays the real-time open-world version of Myria, offline and online:

- **Offline**: a local, single-player world with local character saves
  (`Data/saves/local-*.json`); the world simulation (Myria.Mono.Lib's
  `WorldSim`) runs in-process.
- **Online**: log in with a normal Myria account (the shared Auth server) and
  play on a **Mono realm** (`Myria.Server.MonoRealm`), which runs the same
  `WorldSim` for everyone in real time. Mono characters live on the Mono
  realm; only the account is shared with the WPF/Console realms.

Not released yet: Mono is built against Lib's `v0.3` and ships once v0.3 is on
`main` (installer and self-update are ready, see `Setup/` and `TODO.md` FG7).

## Features

- **3D open world** on a navigation mesh (`Content/world.json`, from
  Myria.Mono.Lib): free WASD movement and a mouse camera, terrain heights,
  minimap and world map, waypoint shrines with fast travel, day/night and
  weather (shared online), zone banners.
- **Real-time combat**: targeting, auto-attack, a skill hotbar with ranges,
  cooldowns, misses/dodges/crits, poison and stun; monsters wander, aggro,
  chase, shoot and respawn. Combat numbers float over whoever was hit.
- **Shared Myria content** (Myria.Lib): races, classes, skills, items and
  sets, the 17-slot equipment, upgrades, crafting, gathering with tools, NPC
  shops, quests with dialogue, jobs and levels.
- **Online, on the Mono realm**: other players in the world, chat, parties
  (with an optional loot master), ground loot owned by the side with the most
  damage, trading, player shops, friends/blocks, guilds with walkable guild
  halls.
- **Art and sound**: animated 3D characters, NPCs and monsters, trees and
  town buildings (KayKit, Quaternius), painted skill/item icons and monster
  portraits shared with Myria.Wpf, sound effects (Kenney) and music by place
  and fight; all free assets, listed in [`CREDITS.md`](CREDITS.md) and the
  in-game Credits screen. Which model, sound or track is used where is data:
  `Data/models/models.json`, `Data/audio/audio.json`.
- **UI**: an inventory like Myria.Wpf's (equipment figure, drag and drop,
  tooltips with stat comparison), quest log and tracker, NPC dialogue and
  service panels, settings (display, keybindings, language en/de, volume and
  music), offline-only mods.

## Architecture

Myria is split across several repositories under the
[MyriaGames](https://github.com/MyriaGames) organization:

- **[MyriaLib](https://github.com/MyriaGames/MyriaLib)** — shared,
  client-agnostic game logic: entities (characters, monsters, items,
  skills, quests, jobs...), services, and systems. Referenced directly as
  a project reference from this repo (`Myria.Lib.Core.csproj`).
- **[MyriaAuthServer](https://github.com/MyriaGames/MyriaAuthServer)** and
  **[MyriaServer](https://github.com/MyriaGames/MyriaServer)** — the
  backend auth and realm servers that multiplayer clients talk to.
- **[MyriaRPG](https://github.com/MyriaGames/MyriaRPG)** (WPF) and
  **[ConsoleWorldRPG](https://github.com/MyriaGames/ConsoleWorldRPG)**
  (console) — the two existing clients that are already fully wired up to
  the auth/realm servers and support live multiplayer today.
- **MyriaWorld** (this repository, `Myria.Mono`) — the MonoGame client.
- **[MyriaMonoLib](https://github.com/MyriaGames/MyriaMonoLib)** — the real-time
  world simulation shared by this client (offline) and the Mono realm.
- **MyriaMonoRealm** (`Myria.Server.MonoRealm`) — the Mono realm server
  (SignalR hub `/hubs/world`).

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download) (`net10.0` target
  framework, per `Myria.Mono.csproj`)
- MonoGame via NuGet — `MonoGame.Framework.DesktopGL` and
  `MonoGame.Content.Builder.Task`, both pinned to `3.8.*`
- A checked-out copy of [`Myria.Lib`](https://github.com/MyriaGames/MyriaLib)
  as a sibling directory (`../Myria.Lib/Myria.Lib.Core/Myria.Lib.Core.csproj`
  is referenced directly from `Myria.Mono.csproj`), **checked out on its
  `v0.3` branch**. Mono uses Lib APIs that only exist on `v0.3` (e.g.
  `ClassProfile.AttackRange`, `Skill.Range`, `Monster.RespawnSeconds`), so it
  will not compile against Lib's `main` until `v0.3` is merged there:

  ```bash
  git clone -b v0.3 https://github.com/MyriaGames/MyriaLib.git Myria.Lib
  ```

- A checked-out copy of [`MyriaMonoLib`](https://github.com/MyriaGames/MyriaMonoLib)
  as a sibling directory named **`Myria.Mono.Lib`**
  (`../Myria.Mono.Lib/Myria.Mono.Lib/Myria.Mono.Lib.csproj` is referenced from
  `Myria.Mono.csproj`). It holds the shared real-time world simulation (navmesh,
  monsters, combat, the `WorldSim` host) that Mono runs in-process offline and
  the Mono realm server ([`MyriaMonoRealm`](https://github.com/MyriaGames/MyriaMonoRealm))
  runs online. It references Lib the same way, so the folders sit side by side:

  ```bash
  git clone https://github.com/MyriaGames/MyriaMonoLib.git Myria.Mono.Lib
  ```

## Getting Started

```bash
# from the Myria.Mono directory
dotnet build
dotnet run
```

The project restores the MonoGame Content Builder automatically via the
`MonoGame.Content.Builder.Task` package reference, so a plain `dotnet
build`/`dotnet run` is sufficient — no separate MGCB install step is
required.

## Legal / Privacy

Mono uses the same account system as the WPF and console clients, so its
`Legal/` folder holds the same privacy and terms documents used across the
project — [`Legal/Impressum.md`](Legal/Impressum.md),
[`Legal/Datenschutzerklaerung.md`](Legal/Datenschutzerklaerung.md), and
[`Legal/Nutzungsbedingungen.md`](Legal/Nutzungsbedingungen.md). Third-party
assets and libraries: [`CREDITS.md`](CREDITS.md) (shipped with the game; some
skill icons are CC-BY and need the credit).

## License

MIT — see [`LICENSE`](LICENSE).

## Contributing

Myria is an active hobby project. `TODO.md` lists what's done and what's
open; `docs/` describes the server model and the play-test checklist.
