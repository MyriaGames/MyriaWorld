# MyriaWorld — Project ToDo

Legend: ✅ Done | 🔧 In Progress | ⬜ Not Started | ⚠️ Partial

---

## Game Mechanics

| # | Item | Status | Notes |
|---|------|--------|-------|
| GM1 | XP grant on kill | ✅ Done | `OnMonsterKilled` calls `_player.GainXp(m.Data.Exp)` — hooked from both `DoAutoAttack` and `ExecuteSkill`. |
| GM2 | Level-up notification | ✅ Done | Subscribed to `_player.LeveledUp` in `LoadContent`; fading gold overlay at screen top-quarter. |
| GM3 | Loot drops on kill | ✅ Done | `OnMonsterKilled` calls `LootGenerator.GetLootFor`, adds items to inventory, shows a float text. |
| GM4 | Mana regeneration | ✅ Done | 2 % of max mana restored every 3 s out of combat in `WorldScreen.Update`. |
| GM5 | Death XP penalty | ✅ Done | `_player.ApplyDeathXpPenalty()` called in `TriggerDeath()`. |
| GM6 | Quest kill tracking | ✅ Done | `OnMonsterKilled` updates `KillProgress` and auto-completes quests. |

---

## UI / HUD

| # | Item | Status | Notes |
|---|------|--------|-------|
| UI1 | Window resize support | ✅ Done | Viewport dimensions checked at top of `Update`; `_sw`/`_sh`/`_skillBarBounds` recomputed on change. |
| UI2 | XP bar in HUD | ✅ Done | Gold XP bar drawn at y=80 below HP/MP bars; hostile-area indicator pushed to y=96. |
| UI3 | Floating combat text | ✅ Done | Single `_infoMessage` replaced with `List<FloatText>`; messages drift upward and fade, staggered to avoid overlap. |
| UI4 | Inventory screen | ✅ Done | Overlay toggled with `I`/`B` (ESC closes); shows equipment slots, item list with rarity colours, pagination (PageUp/Down). |
| UI5 | Loot popup / pickup | ✅ Done | Loot float text shown after each kill via `OnMonsterKilled`. |

---

## Screens / Flow

| # | Item | Status | Notes |
|---|------|--------|-------|
| SC1 | Character creation screen | ✅ Done | `CharacterCreationScreen` — race list (left), class grid (right), name entry + stat preview. Loads races/classes JSON directly. Creates character and passes to `LoadingScreen(player, saveOnLoad:true)`. |
| SC2 | Character selection screen | ✅ Done | `CharacterSelectScreen` — lists `Data/saves/local-*.json` via `LocalSaveService.List()` (no game data needed). Play/New/Delete with confirm dialog. Keyboard navigation. |
| SC3 | Settings screen | ✅ Done | `SettingsScreen` — fullscreen toggle + resolution picker (4 presets). Persists to `Data/settings.json`. Applied on startup via `SettingsService` + `Game1.Display`. In-world: ESC → pause menu (Resume / Save / Settings / Main Menu). F5 quick-saves anywhere. Audio section placeholder for future work. |
| SC4 | Login / Register — server wiring | ⬜ Not Started | `LoginScreen.HandleLogin` and `HandleRegister` show placeholder text. Wire to `ServerApiService` REST calls then navigate to character selection. |

---

## World & Content

| # | Item | Status | Notes |
|---|------|--------|-------|
| WC1 | Expand navmesh (world.json) | ✅ Done | 12 faces, 26 vertices. Original 8 + Echo Chamber (room 2, ore+monsters), Nuvmito Turn (room 25, monsters), Plateau South (room 15, monsters), Whispering Woods (room 21, tree gather+monsters). Portal fork at Nuvmito Trail: east→Turn, south→Woods. |
| WC2 | NPC interaction in world | ✅ Done | `WorldNpc` entities spawned from `world.json` placements per face. Type-coloured humanoid meshes, projected floating name labels, `[F] Talk` prompt when within range. Dialog panel shows name, description, service buttons (Heal is functional; others show "coming soon"). |
| WC3 | Gathering in world | ✅ Done | `WorldGatherNode` entities spawned from `world.json` `gatherNodes` array per face. Type-coloured meshes (boulder/tree/herb), projected floating labels, `[G] Gather` prompt within range. `GatherService.Gather()` called on keypress; depletion/no-tool/full-inventory results shown as float text. |

---

## World Dressing

| # | Item | Status | Notes |
|---|------|--------|-------|
| WD1 | Static world decorations | ✅ Done | `WorldDecorations.cs` pre-bakes trees, rocks, pillars, benches, well, walls, stumps per zone. Drawn each frame with `Matrix.Identity` via the shared `BasicEffect`. |

---

## NPC Service Panels

| # | Service | Status | Notes |
|---|---------|--------|-------|
| NPC1 | shop_equipment | ✅ Done | Sub-panel with item list (rarity coloured), detail pane, Buy button. |
| NPC2 | sell_items | ✅ Done | Shows player inventory with sell value; Sell 1 / Sell All buttons. |
| NPC3 | learn_job | ✅ Done | Immediate action; sets `ActiveJobId` via JobManager with cooldown check. |
| NPC4 | change_class | ✅ Done | Class list panel; shows group + level; calls ClassManager.SetClass + refreshes skills. |
| NPC5 | upgrade / craft | ✅ Done | Craft sub-panel: recipe list, ingredient check, quantity stepper, Craft button. Upgrade sub-panel: eligible-equipment list, material cost/level check, Upgrade button. Both delegate to `CraftExecutionService.Craft`/`.Upgrade` (shared with WPF/server). |

---

## Server Connectivity (Auth + Realm)

| # | Item | Status | Notes |
|---|------|--------|-------|
| SV1 | Auth REST client | ⬜ Not Started | Port of Wpf's `ServerApiService`: login/register/account update against `MyriaAuthServer`, TOFU cert pinning, address normalization. |
| SV2 | Wire `LoginScreen` to SV1 | ⬜ Not Started | Replace the "not yet implemented" placeholders in `HandleLogin`/`HandleRegister`; on success navigate to realm selection. |
| SV3 | Realm/lobby selection screen | ⬜ Not Started | New screen listing realms from `/api/realms`, mirroring `Page_LobbySelectionPage`. |
| SV4 | SignalR hub client | ⬜ Not Started | Port of `GameHubService`/`ConsoleHubClient`: connect to `/hubs/game` on the chosen realm; session/presence, character sync. |
| SV5 | Server-backed character persistence | ⬜ Not Started | Load/save characters via the realm's character API instead of (or alongside, for offline mode) `LocalSaveService`. |
| SV6 | Dedicated Mono realm server | ⬜ Not Started | Longer-term: Mono-specific `Myria.Server.Realm` instance/config once client-side multiplayer logic is in place. Only the client-side logic is in scope for now. |

## Networking Architecture (MORPG → MMORPG growth path)

Unlike Wpf/Console (which only show other players as presence — a name in a roster), Mono renders the world in 3D, so other players must appear as actual moving entities (WoW-style), not a list. That needs a real-time position/animation-state sync channel in addition to the existing turn-based hub events, and it should be designed so it can grow toward MMO player counts later without a rewrite, even though current scale (few concurrent players) doesn't demand MMO-grade performance yet.

Recommended approach — keep it structurally scalable, not necessarily fast on day one:

- **Reuse SignalR for everything event-driven** (chat, trade, party, npc, shop) exactly as Wpf/Console already do — no reason to diverge there, and it keeps one server codebase.
- **Add a dedicated, throttled position/state sync path** on top of the same hub (e.g. `UpdatePosition`/`OnPlayerMoved` at a fixed tick rate like 10–20Hz, not per-frame) rather than piggy-backing movement onto arbitrary event calls. Client interpolates/extrapolates between received states so visual smoothness doesn't depend on network tick rate.
- **Server-side interest management from the start**: group/broadcast position updates only to clients whose character is in the same room/zone (and later, spatial cell within a zone), never to the whole realm. This is the structural piece that actually determines whether the design can grow to MMO scale — it matters far more than the transport choice.
- **Keep the transport swappable**: if SignalR's per-connection broadcast/TCP overhead becomes the bottleneck later, the position-sync path can be swapped for a raw UDP/unreliable channel (e.g. LiteNetLib) without touching game logic, *if* position updates are kept in their own isolated service/DTO from day one instead of mixed into the general hub API surface.
- Server remains authoritative for position (validate movement server-side, same trust model as combat/loot) so this doesn't open a cheating vector.

| # | Item | Status | Notes |
|---|------|--------|-------|
| NA1 | Position/state sync hub method | ⬜ Not Started | New throttled `UpdatePosition`/broadcast on `GameHub`, isolated from other hub calls so transport can change later. |
| NA2 | Client-side interpolation | ⬜ Not Started | Mono-side smoothing between received remote-player states; independent of tick rate. |
| NA3 | Server interest management (room/zone grouping) | ⬜ Not Started | Broadcast position only within the same room/zone SignalR group, not realm-wide. |
| NA4 | Spatial cell subdivision within zones (future) | ⬜ Not Started | Only needed once zones have many concurrent players; split interest groups further than room-level. |

## Multiplayer Gameplay

| # | Item | Status | Notes |
|---|------|--------|-------|
| MP1 | Other players as world entities | ⬜ Not Started | Depends on SV4 + NA1–NA3. Unlike Wpf/Console's presence-list approach, Mono must render other players as actual moving 3D entities (model/position/animation state) in `WorldScreen`, not just a roster. |
| MP2 | Chat (global/room/party/guild/whisper) | ⬜ Not Started | New chat overlay, routed through the hub. |
| MP3 | Parties (invite/kick/leader) | ⬜ Not Started | Mirrors `PartyCommands`/hub party events. |
| MP4 | Group combat | ⬜ Not Started | Depends on MP3; mirrors `Page_PageFightMultiplayer`. |
| MP5 | Player-to-player trade | ⬜ Not Started | Mirrors `Page_Trade`/`TradeCommands`. |
| MP6 | Player shops | ⬜ Not Started | Mirrors `Page_PlayerShop`/`ShopCommands`. |
| MP7 | Guilds | ⬜ Not Started | Mirrors `Page_Guild`/`GuildCommands`. |
| MP8 | Friends / blocks | ⬜ Not Started | Mirrors `Page_Friends`/`Page_AddFriend`/`SocialCommands`. |

## Feature Gaps vs Wpf/Console (offline-capable) — CURRENT FOCUS

Multiplayer (Networking Architecture + Multiplayer Gameplay, above) is deliberately deferred. This section is the active phase: bring singleplayer up to Wpf/Console v0.2 capability first, since it's entirely local work with no server dependency. Suggested order (quick wins first, so parity gains show up fast):

| # | Item | Status | Notes |
|---|------|--------|-------|
| FG4 | Keybinding remap UI | ✅ Done | New `Services/MonoKeybindings.cs` (19 rebindable actions: 4 movement, interact/gather/toggle-inventory/quicksave/respawn/select-target, 9 skill slots) + `Services/KeyBinding.cs` (parse/match helper) + `Screens/KeybindingsScreen.cs` (click-to-listen remap UI, scrollable, per-row + reset-all), reached via a new "Controls" section in `SettingsScreen`. `WorldScreen` now reads bindings instead of hardcoding `Keys.*`, with Escape/Enter/PageUp/PageDown and the arrow-key movement/E/B alternates kept as fixed fallbacks (see code comments for why). Covered by 8 new tests in `Myria.Mono.Tests`. |
| FG3 | Language switch UI | ⚠️ Partial (infra done) | Added `AppSettings.Language` ("en"/"de"), `WorldDataService.ReloadLocale(lang)` (reloads both Mono's own `_locale` dict and the shared `Myria.Lib.Core` `Localization` system without redoing the full game-data load), and a language toggle in `SettingsScreen`. Retrofitted the 43 UI-chrome strings actually used today onto `WorldDataService.Localize("mono.*")` across `MainMenuScreen`, `SettingsScreen`, `KeybindingsScreen`, and `WorldScreen`'s pause menu — `Data/locales/de.json` has real German translations for all of them (parity-checked by `WorldDataServiceLocalizeTests`). **Deliberately not done**: the rest of Mono's screens (`WorldScreen` HUD/overlays, character creation/selection, loading, login) still have hardcoded English text — that's a large remaining surface, tracked as follow-up FG3b below rather than rushed. Note also that `Data/locales/en.json`'s pre-existing 1400+ `app.general.UI.*`/`pg.*` keys (present before this session, apparently merged in from Wpf/Lib at some point) are still unused by any Mono screen and were left as-is; `de.json` covers them only by falling back to the English value where no Lib/Wpf German translation existed for that exact key. |
| FG3b | Full UI-string externalization | ✅ Done | Externalized every player-facing string in `WorldScreen` (HUD, floating/combat text, death overlay, NPC panels — shop/sell/class/craft/upgrade/quest — inventory, service labels, feedback messages), `CharacterCreationScreen`, `CharacterSelectScreen`, `LoginScreen`, `LoadingScreen` onto `WorldDataService.Localize`/new `LocalizeFormat` (`{0}` placeholders), 189 new `mono.*` keys with real German translations. Fixed two latent bugs on the way: the "Quest complete" float text showed the raw locale key, and the item-pickup float text showed `item.Name` (a key) instead of the resolved name. `WorldDataServiceLocalizeTests` now asserts every `mono.*` key exists in both languages with matching `{n}` placeholders (a mismatch would throw in `string.Format` at draw time). **Intentionally left English**: `ErrorScreen` (must not depend on locale loading — it may be showing a locale crash), the dead legacy overlays (`ShopOverlay`/`QuestLogOverlay`/`PauseMenuOverlay`/`InventoryOverlay`/`FastTravelOverlay`/`WorldMapOverlay` — localize when FG10–13 wire them up), race/class display names in character creation (no locale keys exist for them), `HP`/`MP`/`XP` bar abbreviations, `WorldDataService.DeniedReason`, and the hardcoded `F`/`G`/`I` key letters inside hint strings (don't follow keybinding remaps — separate concern). German strings are hand-translated and unreviewed by a native speaker; long ones (e.g. the controls hint) may overflow fixed-width panels at low resolutions — needs an in-game visual pass. |
| FG5 | Audio settings | ✅ Done | Found and fixed a pre-existing bug along the way: `AudioService.Init()` was never called anywhere, so every sound effect and ambient loop was silently a no-op — fixed by calling it from `Game1.LoadContent()`. Added `AppSettings.MasterVolume`/`Muted`, `AudioService.SetVolume`/`EffectiveVolume` (applied to both one-shot `Play()` calls and the ambient loop), and real controls (10%-step volume stepper + mute toggle) replacing the `SettingsScreen` placeholder. Covered by 8 new tests. |
| FG9 | `Myria.Mono.Tests` project | ✅ Done | Scaffolded (mirrors `Myria.Console.Tests`/`Myria.Wpf.Tests`): `AppSettings` resolution-index clamping (4 cases) + `LocalSaveService.List()` JSON parsing (bare format, `Character`-wrapped format, corrupt file, missing name — 6 cases). Wired into `Myria.slnx` and `TESTING.md`. |
| FG1 | Quest turn-in dialog panel | ✅ Done | New `_activeService == "quest"` sub-panel (`DrawQuestPanel`/`HandleQuestClick`), matching the existing shop/craft/upgrade sub-panel convention. Quest offers/turn-ins aren't stored on `Npc.Services` — `BuildServiceIds` injects synthetic `quest:<id>`/`quest_return:<id>` buttons from `QuestManager.GetAcceptableForNpc`/`GetReturnableForNpc`, mirroring how Wpf's `DialogPanelViewModel` does it. `AcceptQuest`/`TurnInQuest` mirror Console's `QuestDialogHandler`/Wpf's `ExecuteQuestAction` exactly (clone+`GrantAcceptItems` on accept, `GrantRewards`+repeatable-record-or-`CompletedQuests` on turn-in). Confirmed item-collection quest progress already works with no extra wiring — `Inventory.AddItem` (shared `Myria.Lib.Core`) fires `GameEvents.ItemReceived` unconditionally, and `GameService.InitializeGame()` (which Mono already calls) subscribes `QuestManager.OnItemReceived` to it; only kill-progress is Mono's own hand-rolled duplicate (GM6) since Mono never raises `GameEvents.MonsterKilled`. No new tests: the sub-panel isn't constructible outside a running `WorldScreen` (needs `GraphicsDevice`/live NPC/player state), the same reason Wpf's ViewModels are "deliberately not covered" per `TESTING.md`; the mutation logic itself (accept/turn-in) is a direct mirror of already-covered `Quest`/`QuestManager` behavior in `Myria.Lib.Tests`, not new logic needing its own suite. |
| FG1b | Quest dialogue lines were being skipped | ✅ Done | Follow-up fix: the FG1 panel above jumped straight to the objective/reward summary, skipping the quest's authored `AcceptDialog`/`ReturnDialog` (`List<DialogLine>`) entirely. Rewrote `UI/DialogueOverlay.cs` (previously dead code, per the FG1-note below) into a proper line-by-line "talking screen": docked speaker-nameplate + text box distinct from the centered boxy sub-panels, `Advance()`/`Cancel()`, resolves the `"npc"`/`"player"`/`"npc:<id>"`/literal `DialogLine.Speaker` convention. `WorldScreen.OpenQuestDialogue` opens it on a quest button click and only proceeds to the existing objective/reward panel via an `onFinished` callback once the player reads through every line (or falls through immediately for a quest with no authored dialogue — not silently skipped, just nothing to show). Also added optional per-line voice clips: `AudioService.PlayVoiceClip(path)` looks for `Data/voice/{questId}_{accept|return}/{lineIndex}.wav` and plays it if present, entirely silently if not — no data-model change, no requirement that any line have audio, purely a file-existence convention so voiced lines can be dropped in later without touching code. Respects the existing master volume/mute settings. 5 new tests (2 `AudioService.PlayVoiceClip` safety cases — missing file, malformed file — plus 4 new locale-parity keys); `DialogueOverlay` itself isn't unit-testable for the same `GraphicsDevice`-construction reason as the rest of `WorldScreen`'s UI. **Follow-up**: generated real placeholder `.wav` clips (short procedural test tones, not voice acting) for all 6 `co1_first_day` dialogue lines at `Data/voice/co1_first_day_{accept,return}/{index}.wav`, wired into both csproj's Content items, so the level-1 "first day" quest at the blacksmith exercises the whole optional-audio path end-to-end instead of only ever hitting the missing-file branch. 3 more tests confirm the real shipped files load without throwing (a regression guard, in case one is ever replaced with a corrupt/wrong-format export). |
| FG1-note | Found unwired legacy overlay scaffold | ⚠️ Partially resolved | While researching FG1: `DialogueOverlay`, `ShopOverlay`, `QuestLogOverlay`, `PauseMenuOverlay`, `InventoryOverlay` classes exist and are instantiated in `WorldScreen` but were largely dead — the live UI is the inline `_activeService`-driven sub-panel system (`DrawShopPanel`/`DrawCraftPanel`/etc., `_showPause`/`_showInventory` bools) that superseded them. **`DialogueOverlay` is no longer one of the dead ones** — FG1b (above) rewrote it into the real, actively-used quest talking-screen. `ShopOverlay`/`PauseMenuOverlay`/`InventoryOverlay` are genuinely dead (their functionality already lives in `WorldScreen`'s inline panels, safe to delete later). **`QuestLogOverlay`, `WorldMapOverlay`, `FastTravelOverlay`, and `ZoneTransitionOverlay` are dead in a way that's an actual player-facing gap, not just tech debt** — see FG10–FG13 below, found on a later parity re-check. |
| FG10 | Quest log screen | ✅ Done | Rewrote `UI/QuestLogOverlay.cs` (was dead) into the live journal: Active / Completed tabs, scrollable list, detail pane (description, kill + item objectives with live progress from `KillProgress`/`ItemProgress`, "return to giver" hint, rewards with resolved item names), Track button (sets the HUD tracker via a `Tracked` event) and, for FG11, Abandon with a confirmation. Opened with a new rebindable `OpenQuestLog` key (default `J`, also added to `KeybindingsScreen`); modal like the other panels (Escape dismisses the confirmation first, then closes the journal; the NPC/node world labels are hidden while it's open). All strings localized (26 new keys, en/de, covered by the parity test). Not unit-testable (needs a `GraphicsDevice`), so verified by build + full suite + smoke launch only — **needs a manual in-game look** (layout at 1280x720, German text width). |
| FG11 | Abandon quest | ✅ Done | Delivered with FG10: Abandon removes the character's live quest instance from `ActiveQuests` (shared template untouched, so the quest is acceptable again from its giver; items granted on accept are kept), clears the HUD tracker if it was that quest, and shows a float text. |
| FG12 | World map screen never shown | ✅ Done | `WorldMapOverlay` (already fully built: pre-rendered navmesh texture, room labels for visited faces, NPC markers, player dot, terrain legend) is now wired in: new rebindable `OpenMap` key (default `M`, also in `KeybindingsScreen`) toggles it, the toggle key or Escape closes it, it blocks gameplay input while open, and world-space labels are hidden underneath. Its title/hint/legend are localized (10 new keys). **Known limitations, not fixed**: the map panel and render target are sized once at `LoadContent` from the initial window size, so resizing/fullscreen-toggling after entering the world leaves it at the old size (off-center if the window grew); room labels come from `face.RoomName` in `world.json` and aren't localized. Not unit-testable (`GraphicsDevice`) — verified by build + suite + smoke launch; **needs a manual in-game look**. |
| FG13 | Fast travel unusable; zone-transition banner never renders | ✅ Done | **Banner bug fixed**: `ZoneTransitionOverlay` was `.Trigger()`ed but never `.Update()`d or `.Draw()`n — now updated each frame and drawn last (on top of everything). **Fast travel**: standing within `WorldWaypoint.InteractRange` of a waypoint pillar and pressing Interact (when no NPC is in range) opens `FastTravelOverlay` (the world-map texture with clickable icons for discovered waypoints, "(here)" marker, Escape cancels); clicking one calls `WorldScreen.TravelTo`, which teleports the player beside the destination pillar (tries a ring of offsets until one lands on the navmesh), re-resolves the face/room/terrain, and clears target/auto-attack/pending-skill. A "F  Use waypoint" HUD prompt shows near a pillar. **Persistence**: waypoint discovery and visited-face (map reveal) data were never saved — new `WorldProgressService` writes `Data/saves/world-{name}.json` alongside the character on save/quick-save, loads it on entering the world, and is deleted with the character; named `world-*` so `LocalSaveService.List()` (globs `local-*`) can't mistake it for a character. This also resolves FG12's "visited faces reset each session" limitation. 5 new locale keys (en/de) + 4 `WorldProgressServiceTests` (round-trip, missing file, corrupt file, not-listed-as-character). Not covered by unit tests: the overlay/teleport (needs `GraphicsDevice`) — verified by build + suite + smoke launch; **needs a manual in-game look** (esp. that the ring-offset landing spot feels right and travel between far waypoints works). Note travel is only possible *from* a waypoint (no remote travel from the map screen), matching how the overlay was designed. |
| FG8 | Crash / init error UX | ✅ Done | Two-tier design mirroring Wpf's split (recoverable runtime error vs. fatal startup error), adapted for MonoGame's constraints (no `Dispatcher`, no built-in `MessageBox`): (1) `Game1.Update`/`Draw` wrap `ScreenManager` calls in try/catch — on the first exception, logs via new `Services/CrashLogService.cs` (writes to `%AppData%/Myria.Mono/crash-logs/`) and swaps in new `Screens/ErrorScreen.cs` (scrollable stack trace, log path, Main Menu / Quit) instead of crashing; a `_handledCrash` guard stops re-catching so a double-fault (e.g. a bug in `ErrorScreen` itself) falls through instead of looping. (2) `Program.cs` wraps `game.Run()` for anything before the loop starts (`Initialize`/`LoadContent`) or a double-fault, plus `AppDomain.UnhandledException`/`TaskScheduler.UnobservedTaskException` hooks for logging-only coverage of other threads — mirrors `Window_InitError` always exiting, since there's no window left to recover into. Verified end-to-end with a temporary forced exception: caught, logged with full stack trace, process stayed alive on `ErrorScreen` (not just build-checked). 2 new tests for `CrashLogService`; `ErrorScreen`/`Game1`'s catch wiring aren't constructible/triggerable in a unit test, same reasoning as FG1. |
| FG2 | Rune drawing / fusion UI | ⏸️ Paused | **Paused until the Rune Mage class is reactivated in Wpf.** It's currently deactivated there due to a problem with the underlying logic; until Wpf either fixes that logic or ships a replacement approach (or drops it entirely), porting the current handwriting-recognition system (`RuneLetterRecognizer`, `Page_RuneDrawing`, `SvgLetterParser` backed by shared `RuneWordService`/`RuneManager`) to Mono risks being wasted work on a design that gets replaced or removed. Revisit once Wpf's rune mage status is resolved. |
| FG6 | Mod loading | ⬜ Not Started | Wpf has `Services/Mods/` + shared `Systems/Mods/IModLoaderExtender`; no Mono integration. Lower priority — niche feature, revisit after core parity. |
| FG7 | Self-update / patcher | ⬜ Not Started | Mirrors Wpf's `UpdateService`/`UpdateCoordinator`. Lower priority until Mono has a distributable build pipeline worth patching. |

## Real-Time Combat (Mono-specific — Wpf/Console have no positional concept at all)

| # | Item | Status | Notes |
|---|------|--------|-------|
| RT1 | Variable attack range (ranged classes) | ✅ Done | Added `Skill.Range` (`Myria.Lib.Core`, default 0 = "inherit class range"; wired through `SkillData`/`SkillFactory`/`CloneWithDeltas`) and `ClassProfile.AttackRange` (default 2.4f melee; `classes.json` sets Archer/Hunter to 10.0 and ElementalMage/ArcanMage/RunicMage to 8.0). `WorldScreen.GetPlayerAttackRange()`/`ResolveSkillRange(skill)` replace the old flat `AttackRange` constant at all 3 call sites (auto-attack approach, `TryActivateSkill`'s move-into-range check, the pending-skill auto-move-then-cast check). Purely additive to the shared lib — Wpf/Console/servers are unaffected since nothing there reads either field; confirmed via a full-solution build+test pass. **Caught during implementation**: Mono ships its own duplicate of `classes.json` (same pattern as its locale files) — editing only `Myria.Lib.Core`'s canonical copy would have silently shipped melee range for every class in the actual game; both copies are now in sync, with a new test (`MonoClassesDataTests`) reading Mono's shipped file directly so the two can't silently drift apart again. 8 new tests total (`Skill.Range` default + `CloneWithDeltas` preservation, `ClassProfile.AttackRange` default/override, Mono's shipped-file parity). `AoeRadius` (blast radius for `AllEnemies` skills) is a separate, unrelated concept and wasn't touched. |
| RT2 | Per-skill range overrides | ⬜ Not Started | Follow-up: no skill in `skills.json` sets `Range` explicitly yet — every skill currently inherits its caster's flat class-level `AttackRange`. Fine for "classes generally have the right reach," but doesn't yet support a class having a mix of ranges (e.g. a melee "gap closer" skill on an Archer, or a short-range spell vs. a long-range spell on the same mage). Author explicit `"Range"` values on individual skills in `skills.json` if/when that granularity is wanted. |
| RT3 | Ranged monster archetypes | ⬜ Not Started | `WorldMonster`'s own `AttackRadius` (2.2f, independent constant, always melee-approach-and-attack) wasn't touched — every monster still closes to melee regardless of the player's range. Out of scope for "ranged player classes" but worth flagging if ranged enemies (archer bandits, casters) are ever wanted. |
| RT4 | Monster spawn density + per-monster respawn | ✅ Done | Two changes: (1) `MonsterSpawner.Spawn` now spawns `MinPerZone`..`MaxPerZone` (3-5) monsters **per `MonsterSpawnZones` clearing** instead of one small room-wide batch (2-4 total) — a room with its usual 1-2 clearings now gets 3-10 monsters; a face with no clearing data falls back to one face-wide batch of the same size instead of the old flat count. (2) Added `Monster.RespawnSeconds` (`Myria.Lib.Core`, default `5f`) — `WorldMonster` reads `Data.RespawnSeconds` on death instead of the old flat 30s `RespawnDelay` constant, so it's genuinely per-monster; `monsters.json` was bulk-authored with `RespawnSeconds = clamp(4, 8, 4 + Level*0.15)` for all 38 monsters (roughly 5-7s, centered near the requested ~5s, with tougher/higher-level monsters taking a bit longer) rather than leaving every monster at the same flat default. Checked which navmesh rooms have no monsters at all (23 of 71) — all 23 are legitimately safe (city districts + one cave-entrance buffer room), so no room was silently missing monster data; nothing needed there. **Caught again**: Mono's duplicate `monsters.json` needed the same sync as `classes.json` (RT1) — both copies now match, guarded by new `MonoMonstersDataTests` (existence + field-for-field parity) so this specific class of bug can't recur a third time unnoticed. 8 new tests (`Monster.RespawnSeconds` default/`Clone` preservation, `MonsterSpawner` per-zone/no-zone/multi-zone counts + face-containment, empty-room case, Mono-file parity). Not verified in a live session — **needs a manual in-game look** at whether 3-10 monsters per room feels right rather than crowded. |

_Last updated: 2026-09-27 (monster spawn density + per-monster respawn)_
