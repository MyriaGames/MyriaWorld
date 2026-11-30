# Mono online play: server model options

Status: **decided: option A on a separate Mono realm** (2026-11-26). The plan is in [Plan for option A](#plan-for-option-a) at the end; everything above it is the original analysis.

**Decided by the owner (2026-11-26):**
- **Mono gets its own realm server.** Only the Auth server (login) is shared with WPF/Console, and Mono characters live only on Mono realms. That settles the "same realm or Mono realms" question below, and with it option C (sharing the turn-based realm).
- **Mono targets v0.3, not v0.2 parity.** It reads Lib v0.3's game data directly (no more copies).

- **Option A: the Mono realm runs the world.** The owner wants players fighting the same monster together from the start, which B can't do without a later rework. B (the original recommendation below) is rejected.

## The problem

Mono can log in and pick a realm (SV1–SV3), but it can't play there. The realm server only accepts progress that it computed itself:

- Since security review A06 F1, `POST /api/characters` only creates a character (name, race, class) and applies two one-time choices. Everything else in the request is ignored ("progress only comes from play", `CharactersController.cs:227-280`).
- Play happens over the SignalR `GameHub`. The client sends intents (`StartCombat(roomId)`, `CharacterAttack()`, `Gather(roomId)`, `QuestAction(id)`), and the server works out the result with Myria.Lib.Core logic. The other economy fixes (A06 F3–F14) follow the same rule: check again on the server, then pay atomically or not at all.

Mono's gameplay doesn't fit that model:

| | Realm server today | Mono today |
|---|---|---|
| Space | Room id only (`CharacterPresenceService`) | Continuous XZ position on a navmesh. Each face has a Lib `RoomId` (face ≈ room) |
| Monsters | Cloned per encounter from a template. No position, no lifetime. Rooms only keep a population count | Persistent per-face `WorldMonster`s with position, aggro/leash AI, respawn timers |
| Combat | Turn-based `CombatEncounter`. The enemy's turn runs inside the player's call | Real time: 1.5 s auto-attack, cooldowns of max(1.5 s, Lib cooldown × 1.5 s), 1.8 s monster swings, range checks, AoE radius 8, Lib effects ticking every 1.5 s |
| Damage math | Lib (`CombatEncounter`) | Lib's rules in real time (since 2026-11-27): `CombatSystem` hit/dodge with Instinct, damage, block, crits, skill damage and heals, and Lib's data-driven skill effects (`EffectFactory`/`EffectProcessor`), one Lib turn = 1.5 s. Before that: local formulas in `WorldScreen` (`RollMiss`, `TryApplyStatus`) |
| Timing | Request-driven. The only background tick is the 10-minute world tick | 60 Hz frame loop, with all timers integrated per frame |
| Rewards | Computed on the server | Computed on the client (`OnMonsterKilled` → `GainXp`, `LootGenerator`) |

Non-combat actions are the easy part. Gathering, crafting, upgrading, NPC shops, quests, equip and class/job changes are all room-based on both sides, and the hub methods for them already exist. Mono already knows the current `RoomId` from the face it is on. The real decision is about **combat and the world monsters**.

## Options

### A: Server runs the world (authoritative real-time simulation)

The server runs a fixed tick per zone (about 10–20 Hz). It owns monster positions, AI, HP and respawns, plus player positions. The client sends movement input and attack/skill intents. It renders the result with local prediction for its own movement and interpolation for everything else (NA2).

- **Needs:**
  - Move `NavMesh`, `MonsterSpawner`, the `WorldMonster` AI and the combat formulas out of Mono into an XNA-free shared library the server can run.
  - A tick-loop hosted service per zone on the realm server.
  - Position sync and interest management (NA1, NA3).
  - A Mono-specific hub surface.
- **Pros:** cheat-proof by construction. Other players see and fight the *same* monsters, so MP1 (other players in the world) and MP4 (group combat) come naturally. This is how a real action MMO works.
- **Cons:** by far the largest. The server needs CPU per active zone. Attacks feel the round-trip latency unless you add predicted hit effects. It's a new kind of server code: the realm has no real-time loop today.
- **Effort:** XL (client refactor L, server L–XL, netcode M).

### B: Client simulates, server decides outcomes (hybrid, request-driven)

The client keeps moving, animating and running monster AI locally for feel. Every outcome is decided on the server, per player:

- **Engaging:** the client calls `EngageMonster(roomId, spawnSlot)`. The server checks that the player's room matches, picks or clones the monster from the room's encounter list (as `StartCombat` does today), and tracks its HP.
- **Attacking and skills:** the client sends `Attack(targetId)` / `CastSkill(skillId, targetId)`. The server enforces wall-clock cooldowns (auto-attack interval, global cooldown) and mana, does coarse range and room checks, and computes damage with *Lib* formulas. Mono's local formulas move into Lib.
- **Monster hits:** worked out by the server from elapsed time ("catch-up" on the next call, or a timeout). Not attacking doesn't pause the monster.
- **Kills:** the server grants XP, loot and quest progress, and returns them.
- **Movement:** stays client-authoritative, with sanity checks: maximum speed between position reports, face/portal adjacency, room access requirements.

- **Needs:** a real-time variant of `CombatEncounter` on the server, a handful of hub methods, the formulas moved into Lib, and a client-side "action backend" split (see Prerequisite).
- **Pros:** fits the server's existing request-driven design, so no tick loop is needed. Progress is server-computed, which satisfies A06. It's a natural stepping stone to A: the encounter state just becomes shared later.
- **Cons:**
  - Each player fights their own copies of the monsters, so two players don't see the same monster's HP until a later upgrade to A.
  - Position lies are bounded but possible: speed hacks are capped by the checks, and kiting can be faked.
  - Server-timed monster damage needs careful design so it feels fair at higher latency.
- **Effort:** L (client refactor M–L, server M).

### C: Map Mono onto the existing turn-based hub

Mono paces the existing `StartCombat(roomId)` + `CharacterAttack()` / `CharacterCastSkill()` calls on its own timer and plays the results back as real-time animation.

- **Needs:** client work only. Zero server work, and characters stay shared with WPF/Console on the same realms.
- **Cons:**
  - The server picks the monster, not the one the player clicked.
  - One monster at a time.
  - The enemy only acts when the player acts.
  - Range, kiting, AoE and positioning become meaningless.

  Mono's distinguishing combat shrinks to presentation, and the world monsters become decoration.
- **Effort:** M. Cheap now, and a dead end for MP4.

### D: Online is social only

Mono progression stays offline and local. Online means login, presence, chat, and seeing other players move (NA1–NA3, MP1 without shared combat, MP2, MP8).

- **Pros:** cheapest, with no anti-cheat burden: offline saves don't matter to anyone else.
- **Cons:** no online progression, no trade/shops/guild economy for Mono characters.
- **Effort:** M (mostly netcode for showing positions).

## A decision that applies to every option: same realm or Mono realms?

With A or B, Mono's real-time combat produces XP and loot at different rates than turn-based combat. If one character can be played in both WPF and Mono, players will farm in whichever is easier, and balance becomes a two-front problem.

**Recommendation: separate Mono realms (SV6).** The infrastructure mostly exists already: each realm is its own server instance with its own database, and the Auth server serves the realm directory.

- Add a `Ruleset`/`Client` field to the realm directory entries, so each client lists only compatible realms. Mono's `RealmSelectScreen` would filter on it.
- Inside the realm server, the cleanest split is a separate hub (for example `/hubs/mono`) that reuses the shared services (sessions, presence, world state, NPC/quest/gather logic). Only the combat and position parts differ. The alternative, a flag inside `GameHub` (3,600 lines), would make that class worse.

C is the only option that keeps characters shared. That is its one real advantage.

## Prerequisite for A, B or C: split simulation from `WorldScreen`

`WorldScreen.cs` is 3,477 lines and does input, simulation, combat formulas, reward grants, NPC/shop/craft UI hit-testing, saving and drawing, all through shared private fields. Every reward-granting point is listed below. Each one would have to become "ask the server" online while staying local offline:

| Change | Where today |
|---|---|
| Kill XP / quest kill progress / loot | `OnMonsterKilled` (`WorldScreen.cs:1123`) |
| Gathering | `HandleGather` (`:900`) |
| Craft / upgrade | `:2171`, `:2207` |
| NPC buy / sell | `:2331`, `:2366`, `:2375` |
| Quest accept / turn-in | `AcceptQuest` `:2264`, `TurnInQuest` `:2280` |
| Equip / unequip, class / job change | `TryEquip` `:3183`, `:2405`, `:2071` |

**Progress:**
- ✅ *Slice 1 (2026-11-26), non-combat actions:* gather, craft, upgrade, buy, sell, quest accept/turn-in, equip/unequip and class/job change now go through `Actions/IGameActions.cs`. `LocalGameActions` holds the logic and `ActionRunner` delivers results on the game thread. The server's reason codes and Lib's shared result types (`Models/Dto/GameActionResults.cs`) are used throughout.
- ⬜ *Slice 2, combat and vitals:* `OnMonsterKilled` (XP, quest kill progress, loot), damage formulas, mana spend, the heal skill, death and its XP penalty, respawn refills and mana regen. Depends on the option chosen above. Regen, death and respawn moved here from slice 3: they're part of the moment-to-moment HP/MP simulation that options A–D treat differently, not standalone actions.
- ✅ *Slice 3 (2026-11-26), healing at an NPC:* `IGameActions.HealAsync`. Now refused mid-fight, matching the server's A06 F8 rule; the old code healed anywhere, any time.

The proposed step: introduce an action backend interface (`IGameActions`: `Attack`, `CastSkill`, `Gather`, `Buy`, `Sell`, `Craft`, `AcceptQuest`, …) with `LocalGameActions` (today's code, moved out of `WorldScreen`) and later `RemoteGameActions` (hub calls). It is pure client refactoring, keeps offline play working, can be done and tested now, and doesn't depend on the server decision except for D.

## Bugs found during the survey (separate from this decision)

- ✅ *Fixed 2026-11-26:* **Mono, double XP on poison kills:** the poison tick called `_player.GainXp(...)` and then `OnMonsterKilled(m)`, which granted XP again.
- ✅ *Fixed 2026-11-26:* **Mono, dead ground-loot path:** nothing ever added to `_lootDrops`, and loot that didn't fit a full inventory silently vanished. Overflow loot now drops at the kill site and is picked up with Interact.
- ✅ *Fixed 2026-11-26:* **Mono, position wasn't restored on load:** the exact position is now saved in `world-{name}.json` (`World/SpawnLocator.cs`, falling back to the saved room, then the origin). Respawn now goes to the nearest discovered waypoint.
- ✅ *Fixed 2026-11-26:* **Mono, no autosave:** the game now autosaves every 60 s, after respawn, on leaving the world screen and on window close. Save failures are logged and shown instead of crashing.
- **Realm server, `JoinRoom` has no overworld adjacency check** (`GameHub.cs:557-614`). Only dungeon rooms check exits (`DungeonRun.CanMove`), so a client can move to any overworld room whose requirements it meets. This is the other agent's area (v0.3).
- **Realm server, solo combat wins aren't persisted immediately:** `RunCombatAction` doesn't save. Progress stays in memory until another save path runs (disconnect, heal, trade, …).

## Recommendation (superseded: option A was chosen, see the plan at the end)

**B on separate Mono realms, with the `IGameActions` refactor first.** It meets the server's anti-cheat rule without inventing a tick-loop server, reuses the existing hub services for everything except combat and position, and keeps an upgrade path to A when shared monsters are needed for MP4.

Suggested phasing:
1. **Client-only:** the `IGameActions` refactor plus the four Mono bugs above. Offline play keeps working throughout.
2. **SV4:** hub client (connect, `LoadCharacter`, presence), plus the non-combat actions through `RemoteGameActions`.
3. **Server:** Mono ruleset/realm flag, a `/hubs/mono` surface, real-time encounter service, and Mono's combat formulas moved into Lib.
4. **SV5:** online character roster (list / create / delete / play) on Mono realms.
5. **NA1–NA3 + MP1:** position sync and other players in the world.
6. **Later:** move encounter state to shared, server-ticked monsters (option A) if and when group combat (MP4) needs it.

## Questions for the owner (answered 2026-11-26)

1. Should a character be playable in **both** WPF/Console and Mono? **No:** Mono gets its own realm; only Auth is shared.
2. Is **shared-world combat** needed soon? **Yes, from the start:** option A.
3. How much **position/speed cheating** is tolerable? Moot under A: the server owns positions.
4. Who does the server work? Open, see the plan below.

## Plan for option A

### Shape

```
            Auth server (shared, unchanged: login + JWT, realm directory)
                 │ JWT
   ┌─────────────┴──────────────┐
   │                            │
Mono client ◄── SignalR ──► Mono realm server (new)
 render, input,                 ├─ tick loop per zone (~20 Hz): movement, monster AI,
 prediction, interpolation      │  combat, respawns, vitals
   │                            ├─ characters + persistence (own DB)
   └── offline: same sim,       └─ non-combat actions (shop/craft/quests) via Lib
       in-process host
            both use: Myria.Mono.Lib (shared, XNA-free simulation) + Myria.Lib (game data and rules)
```

- **One simulation, two hosts.** The real-time world (navmesh, spawn zones, monster AI, combat formulas, HP/MP rules) moves out of `WorldScreen` into a shared library, **Myria.Mono.Lib** (first called Myria.World), with no MonoGame or graphics dependency (`System.Numerics` instead of XNA math). The Mono realm server runs it authoritatively. Offline play runs the *same* code in-process, so the client always talks to a simulation host: in-process offline, remote online. Offline and online can't drift apart, and the `IGameActions` seam from slices 1 and 3 becomes this host interface.
- **Mono realm server:** a new ASP.NET Core project, not an extension of `GameHub`, whose turn-based, request-driven model doesn't fit. It validates the Auth server's JWTs with the shared signing key, as every realm does. It has its own database for Mono characters and uses Lib for data and rules (classes, items, quests, crafting, gathering).
- **Netcode:** the client sends input (movement direction plus sequence number, target, skill use). The server sends state snapshots for nearby entities at 10–20 Hz. The client predicts its own movement and reconciles with the server, and interpolates everything else (NA2). Interest management by room/face groups (NA3). SignalR first, since the infrastructure exists; the transport is kept behind an interface so it can change later (NA1).
- **Auth realm directory:** add a client/ruleset field so Mono lists only Mono realms and WPF/Console only theirs (small Auth change).

### Phases

| # | Phase | Where | Result |
|---|---|---|---|
| P0 | Extract the simulation into **Myria.Mono.Lib**; offline Mono runs through an in-process host. Covers the remaining refactor (slice 2: combat, kill rewards, HP/MP) | client + new shared lib | Same game offline, but the world logic is server-ready and unit-testable |
| P1 | Mono realm skeleton: JWT auth, character list/create/delete/load (SV5 on the Mono realm); Auth realm directory gets a client field | new server, Auth | Log in, pick a Mono realm, manage characters |
| P2 | Server tick loop running Myria.Mono.Lib: authoritative movement, monsters, combat for one player; client prediction and interpolation | server + client | Play online alone; the server decides everything |
| P3 | Several players in one zone: see each other (MP1), **fight the same monsters**, interest management (NA1–NA3), group rules (XP/loot sharing, tagging) | server + client | The goal: fighting together |
| P4 | Non-combat actions online (shop, craft, quests, gather) through the host interface; chat, parties (MP2–MP3) | server + client | Feature-complete online loop |

P0 is client-side work that's useful even if server work starts later: it's the prerequisite for everything else, and it keeps offline play working.

**P0 status (2026-11-26): done in code, not yet play-tested.** `Myria.Mono.Lib` (named `Myria.World` until 2026-11-27; its own repo next to Myria.Lib, project at `../Myria.Mono.Lib/Myria.Mono.Lib/`, no MonoGame dependency) now holds:

| Part | Contents |
|---|---|
| `Navigation/` | `NavMesh`, `NavFace`, `NavMeshLoader`, `SpawnLocator` |
| `Spawning/` | `MonsterSpawner` (returns plain `MonsterSpawn`s), `SpawnAreas` (deterministic per-kind areas of a face) |
| `Monsters/` | `SimMonster` (behaviour with a list of `AiTarget`s: nearest target, stays on it, leash, respawn) |
| `Combat/` | `CombatRules` (Lib's fight rules in real time: reach, time, and calls into Lib's `CombatSystem`/effects), `KillRewards` (XP, quest progress via Lib, loot) |
| `Simulation/` | `WorldSim` (players, monsters per face, movement with access checks, auto-attack, skills, Lib effects (stun, silence, poison, buffs, lifesteal ...), dodges, death, mana regen, cooldowns), `SimPlayer`, `SimEvent`s |

`WorldScreen` sends intents to an in-process `WorldSim` and turns its events into text, sound and effects. Behaviour changes made on the way: the death XP penalty is applied once even when several monsters land killing blows in the same tick, and a kill makes every other player attacking that monster drop it as their target.

**For P2, one deliberate offline behaviour that can't carry over:** the client only ticks the sim while no menu, dialog or inventory is open and the player is alive, so the world pauses like before. On the realm the world can't pause for one player, **User decision (2026-11-28): only single player ever pauses, and only in menus. Multiplayer never pauses:** on the realm, menus, dialogs and the inventory don't stop the world or protect the player (monsters keep attacking), and a dead player's world goes on (the sim already ignores dead players as targets). The offline client keeps pausing its in-process sim while a menu is open.

**P1 status (2026-11-28): done.** `Myria.Server.MonoRealm` (own repo, checked out as `../Myria.Server.MonoRealm/`) is an ASP.NET Core server with its own SQLite database:

| Part | Contents |
|---|---|
| Auth | The Auth server's JWTs (shared key, no call back), session revocation after password changes, account and character bans |
| Characters | `GET/POST /api/characters`, `GET/DELETE /api/characters/{name}`. The client sends only name, race and class; the realm builds the character with `Myria.Mono.Lib`'s `CharacterCreation`, the same code the offline creation screen now uses. Stored whole as Lib-format JSON (`CharacterJson` → Lib's `CharacterService.Serialize/DeserializeCharacter`, MONO-007) |
| Operator API | Same routes and shapes as the classic realm, because Auth calls them on every configured realm (delete, rename, revoke) and the admin site uses the rest |
| Auth directory | Auth v0.3 lists a realm only to Mono when its entry has `"Client": "mono"`; Mono asks for `/api/realms?client=mono` (MONO-006) |

Client side (2026-11-28): joining a Mono realm opens `OnlineCharacterSelectScreen` (list, create through the realm, delete). Playing online is P2.

**P2 status (2026-11-28): done in code, not yet play-tested.** Shared: the navmesh moved into Myria.Mono.Lib (`Data/world.json`, copied to every referencing project as `Content/world.json`, `WorldData.LoadNavMesh`), the world clock (`WorldClock`; night decides plains spawns, so online it's the realm's), stable monster ids (`SimMonster.Id`, `WorldSim.FindMonster`), and the game protocol (`Net/WorldProtocol.cs`: hub `/hubs/world`, intents, `WorldSnapshot`, flattened `NetEvent`s, kick reasons; `WorldMessages` builds them from the sim). Realm: `World/WorldHost` ticks one `WorldSim` at 20 Hz (never pauses), snapshots of the player's face at 10 Hz, events as they happen, the character JSON again after kills/deaths, saves every 60 s and on leaving (position in new `PosX`/`PosZ` columns); `World/WorldHub` takes the intents; one character per account in the world; status, online list, kick, bans, revocation, rename and delete now act on the live world. Waypoints are the realm's (user decision 2026-11-28): the shared `Waypoints` list and the sim decide discovery (entering a city, using a shrine), fast travel (`TravelTo`: at a shrine, to a discovered one) and respawn (`RespawnAtNearestWaypoint`); the realm stores discoveries (`DiscoveredWaypoints` column) and sends them in every snapshot. Client: `WorldScreen` plays through `IWorldHost`: `LocalWorldHost` (offline, in-process `WorldSim`, pauses in menus) or `RemoteWorldHost` (SignalR; never pauses), which feeds `Net/WorldReplica` (own movement predicted with the shared `Movement` rule and softly corrected, monsters interpolated, realm events turned back into sim events, the realm's character copied into the client's via `CharacterSync`). Play on the online character list goes through `LoadingScreen.Online` (`RealmWorldConnection`). Not online yet (P4): NPC services, gathering, equipping, ground loot (the realm keeps nothing that didn't fit), and the map's visited faces.

**P3 status (2026-11-28): done in code, not yet play-tested.** Several players in one world, open-world rules (parties are MP3, P4). Threat: each `SimMonster` keeps Lib's aggro per player (`Threat`; +1 a basic attack, +1 + the skill's `AggroModifier` a skill, +0.5 a poison tick, from `CombatRules`) and goes for the most threat within its leash, keeping its target on ties; with no threat in reach the current target, else the nearest; an idle monster attacked from range turns on the attacker; it forgets the fight when nobody is left in reach. Self/heal skills draw threat from the monsters already fighting the caster. A player leaving the world or respawning is forgotten by every monster, without calming monsters fighting others (before, a respawn deaggroed everything). Kill credit, Lib's group rule adapted: everyone with threat on the monster who stands on its face gets the full XP and quest credit and their own loot roll (Lib gives a party's loot to one member to hand out; strangers can't); fallen ones get the quest credit only (`KillRewards.GrantQuestCredit`); each gets its own `MonsterKilledEvent`. Interest management: snapshots carry the monsters on the player's face (as before) and the other players within `WorldMessages.PlayerInterestRadius` (80) as `OtherPlayerState` (name, class, level, position, HP, target). Client: `WorldReplica.OtherPlayers` (`RemotePlayer`, smoothed like monsters), `IWorldHost.OtherPlayers` (empty offline), drawn in `WorldScreen` as the player figure in green with name, level and HP bar. Not yet: other players' hits as floating text or swing animations, party rules, chat.

**P4 slice 1 status (2026-11-28): non-combat actions online, done in code, not yet play-tested.** The action rules moved from the client's `LocalGameActions` into Myria.Mono.Lib as `Actions/CharacterActions` (synchronous; `GameActionResult` and `ItemRef` moved with it), so offline and the realm run one set of rules. Offline: `LocalGameActions` wraps it (interaction range from WorldScreen). Online: `RemoteGameActions` calls the realm's hub methods (`WorldHubNames.Gather/Craft/Upgrade/Buy/Sell/AcceptQuest/TurnInQuest/Equip/Unequip/ChangeClass/SetActiveJob/Heal`); the realm's `WorldHost.Act` runs `CharacterActions` on its character under the world lock and answers `ActionReply<T>` (the Lib result plus the changed character's JSON on success, saved within 5 s); `RemoteWorldHost.ActAsync` copies that character in on the game thread before the result is handled. The realm's answers to the rules' questions: room = the player's face's, in combat = a monster aggroed on the player (`WorldSim.IsInCombat`), NPC here = `Navigation/NpcReach` (on or within 15 units of a face of a room the NPC lives in; the realm doesn't build the client's houses, so it can't check the 2.5-unit range). `OnlineUnavailableActions` and the screen's online gates are gone. Still to do in P4: chat, parties (MP2, MP3, party XP/loot master), ground loot online (items that don't fit are still lost online), the map's visited faces online.

**P4 slice 2 status (2026-11-28): chat and parties, done in code, not yet play-tested.** Chat (MP2): channels say (players within `PlayerInterestRadius`), party, global, whisper (`ChatChannels`; no guild channel, Mono has no guilds); 500 characters at most (the classic limit), control characters dropped, 5 messages per 5 s per player; realm notices are `system` lines with a code (`ChatCodes`) the client words in its own language. Parties (MP3): `Myria.Server.MonoRealm/World/Parties` (in memory, by player id; the classic PartyService's rules: up to 5, leader invites, invites expire after 60 s, accept/decline/leave/kick/hand over the lead, a party of one breaks up, leaving the world leaves the party); every snapshot carries the player's `PartyState` (leader; each member's class, level, HP, dead, near). Party rules in the sim (Lib's party fight, open-world version): kill credit also goes to the party members of anyone credited who stand on the monster's face, whether they hit it or not; AllAllies skills (heals, buffs, their Target effects) reach living party members within `AoeRadius` (SingleAlly stays on the caster until allies can be targeted). Loot stays one roll per player: a loot master needs trading (MP5) to be fair. Client: `UI/ChatOverlay` (bottom left, Enter opens/sends, Escape closes; the screen hides the keyboard from the game while typing), `Services/ChatCommands` (`/p /g /s /w /r /invite /accept /decline /leave /kick /leader /help`), party frames top left, an invite prompt with Accept/Decline, party members' name labels in blue. Still to do in P4: ground loot online, the map's visited faces online.

**P4 slice 3 status (2026-11-28): ground loot and the map online, done in code, not yet play-tested. P4 is done.** Ground loot moved from `WorldScreen` into the sim: items that don't fit a full inventory become a `GroundDrop` at the kill site, owned by the player whose roll it was (only they see and pick it up), at most `WorldSim.MaxDropsPerPlayer` (20) each, the oldest going first, gone when the player leaves the world. `WorldSim.PickUpLoot` (within `PickupRange`, 3 units; all-or-nothing per item, the rest stays) is the rule offline and online: `IWorldHost.LootSpots` / `PickUpLootAsync`, the realm's `PickUpLoot` hub method answering `ActionReply<PickupResult>`; snapshots carry the player's drops (`GroundDropState`). The map: `SimPlayer.VisitedFaces` records every face the player stands on; the realm stores them (new `VisitedFaces` column, migration `VisitedFaces`) and returns them in `EnterWorldResult.VisitedFaces`, which seed the client's world map online (offline keeps `WorldProgressService`). Left for later: the loot master (waits for trading, MP5).

### Open questions

1. ~~Where do the shared simulation and the Mono realm server live?~~ **Answered (2026-11-27):** two repos next to Myria.Lib. **Myria.Mono.Lib** (GitHub `MyriaMonoLib`) is the shared simulation library, used by the client and the server, the way Myria.Lib is shared. **Myria.Server.MonoRealm** (GitHub `MyriaMonoRealm`, local folder named like the classic realm's) holds only the realm server.
2. ~~Who builds the server?~~ **Answered:** the Mono session. The one Auth change (realm directory per client, so Mono lists only Mono realms) is v0.3 work for the v0.3 session (agent notes MONO-006); live v0.2 Auth stays unchanged.
3. Tick rate and snapshot rate. Proposal: 20 Hz simulation, 10–20 Hz snapshots, tuned in P2.

**MP5 status (2026-11-28): trading, done in code, not yet play-tested.** The classic realm's flow (propose, accept, offers, both ready, swap) on the Mono realm (`World/WorldHost.Trade`, in memory): `/trade name` within `WorldHost.TradeRange` (15 units; checked again at the swap), proposals expire after 60 s, one trade per player, leaving the world cancels it. Any offer change clears both ready marks; the swap runs under the world's lock, so nothing changes between "both ready" and the swap and a trade can't run twice; both characters are saved right after it. The rules are Mono.Lib's `Trading/TradeRules`: equipment is offered and moved as the piece itself (upgrade level and craft quality kept; the classic realm rebuilds traded items from their id and loses both), stackables by id and amount, at most 12 lines, coins 1:1, and at the swap everything is re-checked (still owned, coins on hand, purse capacity, room in the bags counting the slots the receiver's own outgoing pieces free). Client: `RemoteWorldHost.Trade`/`PendingTrade`, the trade window `UI/TradeOverlay` (click offers one, right-click the stack, click an own line takes it back, coin buttons, Ready, Cancel, Escape cancels), a trade prompt under the party prompt; realm notices as `ChatCodes.Trade*`. Next: the party loot master.

**Loot status (2026-11-29): done in code, not yet play-tested.** Replaces the per-player rolls of P3. In `WorldSim.Kill` the monster's loot is rolled once (`KillRewards.RollLoot`, own item copies) and becomes one `GroundDrop` at the kill site; nothing goes into bags directly. Owner: the side with the most damage (`SimMonster.DamageBy`, recorded for attacks, skills and poison ticks, reset on respawn and leash), a party's members added up, a tie going to the killer's side; damage by players no longer in the world doesn't count (`LootOwners`). A drop keeps its `PartyId` and `Owners` (that party's members in the world at the kill, or the one player). `CanLoot`: while the party exists only its current members among the owners may pick up, or only its loot master when one is set; once the party is gone, any owner. Strangers never; they don't get the drop in snapshots either. Drops vanish after `DropLifetime` (300 s), when nobody who may take them is left, or past `MaxDropsPerPlayer` (30, oldest first). XP and quest credit are unchanged (`KillCredit`: everyone with threat on the face, plus their party on the face; `KillReward` is now just XP and quests). `MonsterKilledEvent.Loot` lists what dropped for the player ("Dropped: ..."), or `LootMaster` names the party's loot master when it's theirs ("Loot dropped for X"). Loot master: the leader picks a member (`SetLootMaster`, `/lootmaster name`; alone: off, the default); `Parties.Party.LootMaster`, cleared when that member leaves; copied into the sim (`WorldSim.SetLootMaster`, `SimPlayer.LootMasterId`). Party frames mark it; `PartyState.LootMaster`.

**MP6 status (2026-11-29): player shops, done in code, not yet play-tested.** The classic realm's rules (`PlayerShopService` and the `GameHub` shop methods) as Mono.Lib `Trading/ShopRules` with a `PlayerShop` (room, stall position, `ShopLine`s of item and unit price): open in a city room only (`CanOpenIn`, `CityRegistry`), one per character; `Deposit` (equipment as its own line, the piece itself; stackables onto their line, which keeps its price; at most `MaxLines` 24), `Withdraw`, `SetPrice` (1 to `MaxUnitPrice` 10^9 bronze; never the Merchant's Seal), `Buy` (checks everything first: listing, stock, buyer's money and room, seller's purse; then pays the owner the price less `RemoteSaleFeeRate` 2% when `IsRemote`), `Close` (all back or nothing, `TradeRules.Fits`). Open (`IsOpen`) while the owner is in the shop's room or a seal is stocked; the owner is always online, since the shop lives with its session. Unlike the classic realm, equipment keeps its upgrades (classic stores item ids only, see MONO-009). Realm: `World/WorldHost.Shop`; the shop is part of the owner's `Session` and saved in its `MonoCharacter.Shop` column (`ShopRules.Serialize`, items in Lib's `ItemConverter` format; migration `PlayerShops`), so moving stock is one write and a sale saves both characters right away. Stalls go out in snapshots (`WorldSnapshot.Shops`, within `PlayerInterestRadius`; the own one always, `Open` false while hidden); browsing within `BrowseRange` (6 units), the realm pushes `ShopView` to browsers after every change and closes it when the shop closes or hides; the owner gets `MyShop` whenever its shop changes, including opening or hiding as it walks. Client: `/shop` (opens a stall, or shows it), Interact at a stall, `UI/ShopOverlay` (own shop: stock, bags, price buttons, take back, close; browse: listings, amount, Buy), stall markers and labels. Online only (offline Mono has no buyers).

**MP7 slice 1 status (2026-11-29): guilds, done in code, not yet play-tested.** The classic realm's core guild rules (`Services/GuildService`) as the Mono realm's `Services/GuildStore` on its own tables (`MonoGuild`, `MonoGuildMember` keyed by character, `MonoGuildInvite`; name and tag NOCASE-unique; deleting a guild or a character cascades): founding is free; officers invite (7 days, offline characters included; one pending invite per guild and character) and kick lower ranks; officers promote members to elite, the leader promotes up to officer and demotes down to member; the leader hands the lead over (becoming officer) or disbands and can't leave; `MaxMembers` 50. Ranks and reasons are shared (`Net.GuildRank`, `GuildReasons`). `WorldHost.Guild` runs requests outside the world's lock (they await the database), then notices (`ChatCodes.Guild*`) and a fresh `GuildInfo` (roster with online flags, pending invites) to everyone touched; each `Session` caches its `GuildMembership` for the guild chat channel (`ChatChannels.Guild`) and the tag in other players' snapshots (`OtherPlayerState.GuildTag`). Entering and leaving the world refresh the guild's online flags. Character deletion (player or operator) first hands a led guild to the highest-ranked, longest-serving member (`HandOverLeadsAsync`). Client: `/guild` (window) and its subcommands, `/gu` chat, `UI/GuildOverlay` (roster with promote/demote/remove/make leader, leave, disband with a second click; or invites with join/decline), new invites announced in chat, tags over names. Not yet: rookies, applications, settings, treasury, deposit, guild houses and bases.

**MP7 slice 2 status (2026-11-29): rookies and applications, done in code, not yet play-tested.** The classic RookieService and application rules: `GuildRank.Rookie` (0, below member); rookies come only by an invite they accept (`InviteAsync(asRookie: true)`, elites and up, invitee below `RookieMaxLevel` 20, `MaxRookies` 50 counted apart from members); the classic realm's direct "hire" without consent isn't carried over. Officers promote rookies to member (if there's room), elites and up remove them; members can't be demoted to rookie, nor rookies made leader. A rookie's `SimPlayer.XpBonus` (`RookieXpBonus` 0.07) adds to its kill XP (`KillRewards.Grant`); `WorldHost.Act`'s new rookie hook adds the same share of job XP for gathering, crafting and upgrading and books `RookieCommission` (0.03) of NPC purchases into `MonoGuild.Treasury` (an atomic update, after the purchase; a failure only loses the commission). Applications (`MonoGuildApplication`, message up to 300 characters): `ApplyAsync` by tag or name while `ApplicationsOpen` (wards and up switch it; guilds founded before default to open), officers see them in their `GuildState.Applications` and approve (as member) or reject; joining any guild clears a character's other invites and applications. The window shows the treasury, the applications switch and an applications view.

**MP7 slice 3 status (2026-11-29): guild houses and bases with walkable interiors, done in code, not yet play-tested.** User decisions: real interiors, as a fixed pool of plots; members donate to the treasury and prices are real (classic's numbers read as silver: house 200 s, rooms 50/100/75/150 s; base rooms use classic's materials). Geometry: 32 identical plots appended to world.json after every overworld face (existing face indices unchanged), 2000+ units out on X and Z, terrain `interior`, no room id; each plot is five faces in `GuildRoomType` order (hall, deposit west, treasury east, officers' hall north, leader's office beyond it), connected only to each other (`GuildPlotsTests`). `Navigation.GuildPlots` maps faces to (plot, room), entry spot and exit door. Interiors are flat (`TerrainHeights`), left off the minimap, world map and decoration spawner, and get walls with doorways (`World/InteriorWalls`); no night tint or weather indoors. Access: `WorldSim.CanEnterFace` (new face gate, also taken by `Movement.Step`) is the realm's `MayEnterFace`: only the own guild's plot, built rooms, rank at least the room's (`GuildHallRules.MayEnter`; rookies never); `WorldSnapshot.LockedFaces` lets the client's prediction stop at the same doors. `WorldHost.Hall` keeps every hall (`GuildStore.HallsAsync`, `HallRecord`) in memory: doors in snapshots (`GuildDoors`), `EnterGuildHall` (own guild's door within `DoorRange` 4) / `LeaveGuildHall` (the hall's exit door), `TickGuildHalls` takes out whoever lost access (to the hall, or out of the door, or the nearest shrine if the hall is gone), and a character saved inside is stored at its door. `BuyGuildHouse`/`FoundGuildBase` check the spot (city / wilds, `DoorSpacing` 12 from other doors) and pick the lowest free plot; `GuildStore.AcquireHallAsync` checks leader, one hall per guild, the unique plot and spends the treasury atomically. `BuildGuildRoom` takes a base's materials from the builder under the lock and gives them back if refused; `DonateToGuild` takes the coins first and gives them back if refused, then saves the character at once. Client: guild window "Hall" view (buy/found for the leader, rooms with build buttons and costs, room rank -/+, donation buttons), door frames with labels, F prompts to enter and leave, `/guild buyhouse|foundbase|donate silver`. Not carried over: classic's house listings between guilds; room functions (classic has none either).

**MP8 status (2026-11-29): friends and blocks, done in code, not yet play-tested.** The classic FriendsController/BlocksController rules as the Mono realm's `Services/FriendStore` (`MonoFriendship` one row per pair, pending until the addressee accepts; `MonoBlock`; both cascade with either character): requests by name to online or offline characters, refused as "no such character" when the target blocks you; accept by the addressee; remove by either side (also declines and withdraws). Blocks: whispers to the blocker are refused (`ChatCodes.CantMessage`), party invites and trade proposals look sent but go nowhere (classic does this for party invites). Each world `Session` caches `BlockedBy` (who blocks it) for those checks. Beyond classic: a block ends a friendship between the two; asking someone you block lifts that block; the client hides chat lines from characters it blocks; friends get `FriendOnline`/`FriendOffline` and a fresh list (with where each online friend is) when one enters or leaves the world; at most 100 friends+requests and 100 blocks. Client: `/friends` window (`UI/FriendsOverlay`, tabs friends / requests / blocked), `/friend add|accept|remove name`, `/block`, `/unblock`.
