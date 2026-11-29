# Myria World play-test checklist

Everything here passes its automated tests but hasn't been played yet (status 2026-11-29). Tick
items off, and note anything odd: what you did, what you expected, what happened.

## Before playing: smoke run

`tests/Myria.Mono.Smoke/run-smoke.ps1` builds Auth and the Mono realm into a temp folder, starts
them on ports 5150/5151 with throwaway databases, and runs two scripted players through the client's
real login, realm list, character creation and world entry, then chat, parties, trading, friends,
guilds and shops (30 checks). It doesn't touch the dev Auth or the dev databases. If it says
`SMOKE OK`, the servers and the connection work and the play-test can focus on the game itself.

## Setup (online)

1. **Auth (v0.3) on localhost:5050.** Add the Mono realm to its `Realms` in
   `Myria.Server.Auth/appsettings.Development.json`, then restart Auth:
   `{ "Id": "mono-dev", "Name": "Mono Dev", "Url": "http://localhost:5101", "Client": "mono" }`
   (Auth calls every listed realm, so remove the entry when the Mono realm isn't running.)
2. **Mono realm:** `cd Myria.Server.MonoRealm/Myria.Server.MonoRealm` then
   `ASPNETCORE_ENVIRONMENT=Development dotnet run` (http://localhost:5101). It updates its database
   by itself at start.
3. **Clients:** two copies of Myria.Mono built from the same commits as the realm (two accounts,
   one character each). Login screen: server `localhost:5050`, then pick "Mono Dev".
4. Some items need a city (Royas) and coins: use the realm's operator API or play a while.

## Combat and loot

- [ ] Two players fight one monster: both get XP and quest credit; the loot lands on the ground
      once, for the side that did the most damage.
- [ ] The other player (not in your party) can't see or pick up your loot.
- [ ] In a party without a loot master both can pick it up; with `/lootmaster name` only that one.
- [ ] Loot vanishes after about 5 minutes.
- [ ] Ranged monsters (Dread Archer, Forest Witch, Maka Maka Hunter ...) stop at range and shoot;
      a light streak shows each shot.
- [ ] Skill ranges feel right: Hunter's Feral Slash is melee, Mark Prey reaches far; Cleric's
      Smite/Holy Light work from 8.
- [ ] Gear can't be changed in a fight or while dead (message shown).

## Chat, parties, trading

- [ ] Say / party / global / whisper (`/w name text`), `/r` replies.
- [ ] `/invite`, accept prompt, party frames, `/kick`, `/leader`, leaving.
- [ ] `/trade name` nearby: offers, coins, both ready, swap; an upgraded weapon keeps its +level.

## Player shops (in a city)

- [ ] `/shop` opens a stall; stock from the bags (click one, right-click all), price lines.
- [ ] The other player walks up, presses F, buys; both see the coins and items change.
- [ ] Walking out of the room hides the stall (no Merchant's Seal can be had yet, MONO-010).
- [ ] Close shop gives everything back (refused with full bags).

## Guilds

- [ ] `/guild create TAG Name`, `/guild invite name` (also to an offline character: the invite
      shows when they log in), join, `<TAG>` over names, `/gu` chat.
- [ ] Ranks in the window: promote / demote / remove / make leader; the leader can't just leave.
- [ ] `/guild rookie name` (below level 20): rookie gets bonus XP; NPC purchases fill the treasury.
- [ ] `/guild apply TAG text` from a guildless character; an officer accepts or rejects.
- [ ] Donate (`/guild donate 200` or the Hall view), buy a house in a city (200 silver), the door
      appears; members press F to go in, rooms locked until built, F at the hall door to leave.
- [ ] Inside the hall: walls look right, the camera doesn't fight the walls, no rain or night tint.
- [ ] A removed member standing inside is put out; logging out inside puts you at the door.
- [ ] Found a base in the wilds; build a room from stone/wood/iron.

## Friends and blocks

- [ ] `/friend add name`, accept in `/friends`, online/offline notices, where the friend is.
- [ ] `/block name`: their whispers are refused, their invites and trades go nowhere, their chat
      is hidden; blocking ends the friendship.

## Client

- [ ] Settings → Mods: a mod in `Data/Mods` shows up; a gameplay mod changes offline play but not
      online; a language mod changes text in both.
- [ ] Release build only: the update screen at start goes straight to the menu when there's no
      update (it reads `downloads/mono/latest.json`, which doesn't exist yet: expect "failed", then
      the menu; see `Data/Misc/update.log`).
