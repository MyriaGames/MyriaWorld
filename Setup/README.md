# Myria World release (FG7)

`release.ps1` builds a signed Myria World (Mono client) installer and the Mono realm zips, the same
way `Myria.Wpf/Setup/release.ps1` does for Myria RPG. The client's self-update
(`Services/Update/UpdateService`) installs those releases.

**Not released yet:** Mono builds against Myria.Lib `v0.3`; releases start once v0.3 is merged into
`main`. Until then, build test releases from `D:\Myria Games\Myria.Release\v0.3`.

## Release checkout

Like the WPF releases (built in `D:\Myria Games\Myria.Release`), the script runs in a clean checkout
with the repos side by side, each committed and on its origin branch:

| Folder | Repo | Branch |
|---|---|---|
| `Myria.Lib` | Myria.Lib | `v0.3` (`-LibBranch`; `main` after the merge) |
| `Myria.World` | Myria.Mono.Lib | `main` |
| `Myria.Mono` | Myria.Mono (this repo) | `main` |
| `Myria.Server.MonoRealm` | Myria.Server.MonoRealm | `main` |

## Builds

```powershell
.\release.ps1                         # build and sign; nothing is published
.\release.ps1 -AllowUnreleasedCode    # test build of uncommitted code (marked in BUILDINFO)
.\release.ps1 -Publish -NotesEn "- ..." -NotesDe "- ..."
```

Needs the `CN=MyriaRPG Alpha, O=Rhyen` code-signing certificate (the client pins its thumbprint,
the same as the WPF client's), Inno Setup 6/7 and signtool.

## Where releases go

`downloads/mono/` on the game server, next to the WPF releases in `downloads/`:
`downloads/mono/latest.json` (what the client reads) and `downloads/mono/<version>/<files>`.
The upload goes to `~/myria-web/downloads/mono/.incoming/<version>/` like the WPF one.

**The server needs its own publish script** (`~/myria-ops/publish-mono-release.sh`) before
`-Publish` works: WPF's `publish-release.sh` also updates the classic realm, which must not happen
for a Mono release. It should do what WPF's does for `downloads/` (verify SHA256SUMS and its
signature, move `.incoming/<version>` to `<version>`, rewrite `latest.json`/`releases.json`), and
deploy the Mono realm if that's wanted. Until it exists, `-Publish` stops before building.

## Client side

- Release builds check `https://myria.myria-games.duckdns.org/downloads/mono/latest.json` at start
  (the update screen); debug builds don't, unless `MYRIA_MONO_UPDATE_FORCE=1`.
- `MYRIA_MONO_UPDATE_URL` points the check elsewhere (testing).
- An update is installed only if its SHA-256 matches, it's signed with the pinned certificate and its
  signed version is the announced one. A release that changes Major.Minor.CompatBreak asks first.
- Log: `Data/Misc/update.log` next to the game.

## Before the first release (checked 2026-11-30)

A full test build (`.\release.ps1`, not published) from clean, pushed repos works: signed installer
(64 MB; models, audio, art, `CREDITS.md` included) and both realm zips. The win-x64 realm zip starts,
creates and migrates its database and answers `/api/status`; in Production it refuses to start without
real secrets and an HTTPS endpoint, as intended. Still needed:

1. **v0.3 merged into `main`** (Mono builds against Myria.Lib `v0.3`; then `-LibBranch main`).
2. **Auth v0.3 deployed**: older Auth refuses Mono logins (MONO-013, fixed on Auth `v0.3`).
3. **`publish-mono-release.sh` on the server** (MONO-011, web): until then `-Publish` stops.
4. **Deploying the Mono realm** (a separate decision; no Mono realm runs on the server yet):
   - `ASPNETCORE_ENVIRONMENT=Production`, `Jwt__Key` and `Admin__InternalSecret` the same as Auth's.
   - `Kestrel:Endpoints:Https` with `Certificate:Path`/`Password` (Production refuses plain HTTP).
   - The version gate needs `.installed_version` next to the server (written by the deploy, like the
     classic realm's) or `Clients__MinimumVersion`; without either, outdated clients aren't refused.
   - A reverse proxy that isn't on loopback goes in `ForwardedHeaders:TrustedProxies`.
   - An entry in Auth's `Realms` with `"Client": "mono"` and an `InternalUrl` Auth can reach (Auth
     calls the operator API of every configured realm, so a stopped one makes renames fail).
5. **Legal texts**: `Legal/Nutzungsbedingungen.md` (2026-08-26) still says the Mono client's
   multiplayer isn't connected yet.

Minor, harmless: the realm zips also contain `appsettings.Development.json` (a loopback HTTP port, only
read in Development) and `.pdb` files (better stack traces in logs).
