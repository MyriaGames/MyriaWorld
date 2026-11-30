# Credits

Third-party assets and libraries shipped with the Myria MonoGame client.

## 3D models (CC0, no attribution required)

| Asset | Author | Licence | Where |
|---|---|---|---|
| KayKit Adventurers Character Pack 2.0 (characters, animations, weapons) | Kay Lousberg, [kaylousberg.com](https://www.kaylousberg.com) | CC0 1.0 | `Data/models/characters`, `Data/models/animations`, `Data/models/weapons` |
| KayKit Skeletons Character Pack 1.1 | Kay Lousberg, [kaylousberg.com](https://www.kaylousberg.com) | CC0 1.0 | `Data/models/characters/Skeleton_*`, `Data/models/weapons/Skeleton_*` |
| KayKit Forest Nature Pack 1.0 (trees, bushes, rocks, grass) | Kay Lousberg, [kaylousberg.com](https://www.kaylousberg.com) | CC0 1.0 | `Data/models/nature` |
| KayKit Medieval Builder Pack 1.0 (houses, market, mill, well, town walls…) | Kay Lousberg, [kaylousberg.com](https://www.kaylousberg.com) | CC0 1.0 | `Data/models/buildings` |

| KayKit Character Animations 1.1 (melee, ranged, magic and skeleton animations) | Kay Lousberg, [kaylousberg.com](https://www.kaylousberg.com) | CC0 1.0 | `Data/models/animations/Rig_Medium_Combat*.glb`, `Rig_Medium_Special.glb` |
| KayKit Dungeon Pack 1.1 (pillars, rubble, barrels, crates, torches…) | Kay Lousberg, [kaylousberg.com](https://www.kaylousberg.com) | CC0 1.0 | `Data/models/dungeon` |
| Ultimate Monsters (creature models with animations) | Quaternius, [quaternius.com](https://quaternius.com) | CC0 1.0 | `Data/models/monsters` (converted from glTF to .glb, renamed `<set>_<name>`) |

Licence texts: `Data/models/KayKit_*_License.txt`.

## Sound and music (CC0, no attribution required)

| Asset | Author | Licence | Where |
|---|---|---|---|
| RPG Audio (footsteps, hits, coins, books, doors, cloth…) | Kenney, [kenney.nl](https://kenney.nl/assets/rpg-audio) | CC0 1.0 | `Data/audio/sfx`, licence `Data/audio/Kenney_RPG_Audio_License.txt` |
| 15 Melodic RPG Chiptunes (11 of them) | Aureolus_Omicron, [OpenGameArt](https://opengameart.org/content/15-melodic-rpg-chiptunes) | CC0 1.0 | `Data/audio/music/rpgchip*.ogg` |
| Town Theme RPG | cynicmusic, [OpenGameArt](https://opengameart.org/content/town-theme-rpg) | CC0 1.0 | `Data/audio/music/town_theme_rpg.mp3` |
| RPG Battle Loop | iamoneabe, [OpenGameArt](https://opengameart.org/content/rpg-battle-loop) | CC0 1.0 | `Data/audio/music/rpg_battle_loop.mp3` |

Which sound and track plays when: `Data/audio/audio.json`.

## Fonts (SIL Open Font License 1.1)

| Font | Authors | Where |
|---|---|---|
| Gelasio (body text) | The Gelasio Project Authors | `Content/Fonts/Gelasio.ttf`, licence `Content/Fonts/Gelasio-OFL.txt` |
| Cinzel Bold (titles) | The Cinzel Project Authors | `Content/Fonts/Cinzel-Bold.ttf`, licence `Content/Fonts/Cinzel-OFL.txt` |

## Libraries

| Library | Licence |
|---|---|
| [MonoGame](https://monogame.net) | Ms-PL |
| [SharpGLTF](https://github.com/vpenades/SharpGLTF) (glTF loading) | MIT |
| [NVorbis](https://github.com/NVorbis/NVorbis) (OGG decoding, comes with MonoGame) | MIT |
| [NLayer](https://github.com/naudio/NLayer) (MP3 decoding) | MIT |
| Microsoft.AspNetCore.SignalR.Client | MIT |

## Painted art (shared with Myria.Wpf)

| Asset | Author | Licence | Where |
|---|---|---|---|
| Painterly Spell Icons, parts 1-4 (skill icons) | **J. W. Bjerk (eleazzaar)**, [www.jwbjerk.com/art](http://www.jwbjerk.com/art), found on [OpenGameArt](https://opengameart.org) | **CC-BY 3.0** ([licence](https://creativecommons.org/licenses/by/3.0/)), attribution required. The artist also offers GPL 2.0/3.0 and CC-BY-SA 3.0; Myria uses CC-BY 3.0 | `Data/art/skills` (scaled from 256x256 to 128x128, renamed after the skills) |
| Fantasy RPG Icons (gear and potion icons) | Drummyfish, [OpenGameArt](https://opengameart.org/content/fantasy-rpg-icons-0) | CC0 1.0 | `Data/art/items` (renamed) |
| RPG Fantasy icons - portraits, monsters, heroes, vampires (monster portraits) | Pan długa ryba, [OpenGameArt](https://opengameart.org/content/rpg-fantasy-icons-portraits-monsters-heroes-vampires) | CC0 1.0 | `Data/art/portraits` (renamed after monster ids) |

## Item icons

`Data/icons/items` are rendered from Myria.Wpf's own vector icons (`Assets/Icons.xaml`) by `Tools/IconRenderer`; items
with a painted icon (above) use that one instead.
