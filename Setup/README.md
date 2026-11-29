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
