using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Myria.Lib.Core.Entities.Effects;
using Myria.Lib.Core.Entities.Maps;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.NPCs;
using Myria.Lib.Core.Entities.Skills;
using Myria.Lib.Core.Entities.Items;
using Myria.Lib.Core.Services;
using Myria.Lib.Core.Services.Manager;
using Myria.Lib.Core.Systems;
using Myria.Lib.Core.Systems.Enums;
using Myria.Lib.Core.Systems.Events;
using Myria.Mono.Actions;
using Myria.Mono.Lib.Actions;
using Myria.Mono.Lib.Net;
using Myria.Mono.Services;
using Myria.Mono.UI;
using Myria.Mono.World;
using Sfx = Myria.Mono.Services.AudioService.Sfx;

namespace Myria.Mono.Screens;

/// <summary>The world simulation bridge: sim events, monster shots, room tracking, targeting, skills, death and respawn, figure models and music. (Part of <see cref="WorldScreen"/>, split by area.)</summary>
public partial class WorldScreen
{
    // ── Sim bridge ────────────────────────────────────────────────────────────

    /// <summary>The client view of a simulated monster, created on first sight with the terrain
    /// height at its position.</summary>
    // ── Ranged monsters' shots (RT3): a short streak from the monster to the player ──────────

    private readonly List<(Vector3 From, float Life)> _shots = new();
    private const float ShotLife = 0.25f;

    private void Shoot(SimMonster from) => _shots.Add((ViewOf(from).Position + new Vector3(0f, 1.2f, 0f), ShotLife));

    private void UpdateShots(float dt)
    {
        for (int i = _shots.Count - 1; i >= 0; i--)
        {
            var (from, life) = _shots[i];
            if ((life -= dt) <= 0f) _shots.RemoveAt(i);
            else _shots[i] = (from, life);
        }
    }

    private void DrawShots(GraphicsDevice gd)
    {
        if (_shots.Count == 0) return;
        var to = _pos + new Vector3(0f, 1.1f, 0f);
        var verts = new List<VertexPositionColor>();
        var idx = new List<int>();
        foreach (var (from, life) in _shots)
        {
            // A thin quad facing up and one facing sideways, so it reads from any camera angle.
            var col = new Color(255, 220, 140) * (life / ShotLife);
            var dir = to - from;
            if (dir.LengthSquared() < 0.01f) continue;
            var side = Vector3.Normalize(Vector3.Cross(dir, Vector3.Up)) * 0.06f;
            var up = new Vector3(0f, 0.06f, 0f);
            foreach (var w in new[] { side, up })
            {
                int n = verts.Count;
                verts.Add(new(from - w, col)); verts.Add(new(from + w, col));
                verts.Add(new(to - w, col));   verts.Add(new(to + w, col));
                idx.AddRange([n, n + 1, n + 2, n + 1, n + 3, n + 2, n, n + 2, n + 1, n + 1, n + 2, n + 3]);
            }
        }
        if (idx.Count == 0) return;
        _effect.World = Matrix.Identity;
        foreach (var pass in _effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, verts.ToArray(), 0, verts.Count, idx.ToArray(), 0, idx.Count / 3);
        }
    }

    private float _battleMusicHold;

    /// <summary>Picks the music for where the player is: battle while a monster is after them (and
    /// a few seconds after), the death tune while dead, otherwise by place (town, dungeon, hall, field).</summary>
    private void UpdateMusic(float dt)
    {
        bool fighting = _monsters.Any(m => m.IsAlive && TargetOf(m) is { } who
                                          && string.Equals(who, _player.Name, StringComparison.OrdinalIgnoreCase));
        _battleMusicHold = fighting ? 6f : Math.Max(0f, _battleMusicHold - dt);
        string ctx = _isDead               ? "death"
                   : _battleMusicHold > 0f ? "battle"
                   : Indoors               ? "interior"
                   : _currentRoom?.IsCity == true ? "town"   // a village of grass and paths too (Royas)
                   : _currentTerrain switch
                     {
                         "city"              => "town",
                         "cave" or "dungeon" => "dungeon",
                         _                   => "field",
                     };
        MusicPlayer.SetContext(ctx);
    }

    private static string PlayCoins(string text) { AudioService.Play(Sfx.Coins, 0.6f); return text; }

    /// <summary>Creates the models on first sight and advances their animations (player, other
    /// players, monsters, NPCs). Without Data/models nothing happens and the boxes are drawn.</summary>
    private void UpdateAvatars(float dt)
    {
        if (_models is null) return;
        var cfg = _models.Config;

        if (_playerAvatarClass != _player.Class)
        {
            _playerAvatarClass = _player.Class;
            _playerAvatar = _models.Create(cfg.ForClass(_player.Class));
        }
        _playerAvatar?.Update(dt, _pos, _isDead);

        var seen = new HashSet<int>();
        foreach (var other in _host.OtherPlayers)
        {
            seen.Add(other.Id);
            if (!_otherAvatars.TryGetValue(other.Id, out var entry) || entry.Class != other.Class)
                entry = (_models.Create(cfg.ForClass(other.Class)), other.Class, 0f);
            if (entry.Avatar is { } av)
            {
                // Snapshots say whether they're fighting, not each swing: swing every 1.4 s meanwhile.
                entry.NextSwing -= dt;
                if (other.Attacking && !other.IsDead && entry.NextSwing <= 0f) { av.Attack(); entry.NextSwing = 1.4f; }
                av.Update(dt, PositionOf(other), other.IsDead);
            }
            _otherAvatars[other.Id] = entry;
        }
        foreach (int gone in _otherAvatars.Keys.Where(id => !seen.Contains(id)).ToList()) _otherAvatars.Remove(gone);

        foreach (var m in _monsters)
        {
            if (!m.AvatarResolved) { m.AvatarResolved = true; m.Avatar = _models.Create(cfg.ForMonster(m.Data.Name)); }
            m.Avatar?.Update(dt, m.Position, !m.IsAlive);
        }

        foreach (var npc in _npcs.Concat(_worldNpcs))
        {
            if (!npc.AvatarResolved) { npc.AvatarResolved = true; npc.Avatar = _models.Create(cfg.ForNpc(npc.Source?.Id ?? npc.Name)); }
            if (npc.Avatar is not { } av) continue;
            var to = _pos - npc.Position; to.Y = 0f;
            float target = to.LengthSquared() < 64f ? MathF.Atan2(to.X, to.Z) : npc.Yaw;
            float diff = MathHelper.WrapAngle(target - npc.Yaw);
            npc.Yaw += diff * Math.Min(1f, dt * 5f);
            av.Update(dt, npc.Position);
        }
    }

    private WorldMonster ViewOf(SimMonster sim)
    {
        if (_monsterViews.TryGetValue(sim, out var view)) return view;
        float h = TerrainHeights.GetHeight(_heights, _navMesh, sim.SpawnFace, sim.Position.X, sim.Position.Y);
        view = new WorldMonster(sim, h);
        _monsterViews[sim] = view;
        return view;
    }

    /// <summary>Copies the sim's player position and facing into the client's view (plus height).</summary>
    private void SyncPlayerFromSim()
    {
        var p = _simPlayer.Position;
        int face = _currentFace >= 0 ? _currentFace : _navMesh.FindFaceIndex(p);
        _pos = new Vector3(p.X, TerrainHeights.GetHeight(_heights, _navMesh, face, p.X, p.Y), p.Y);
        _yaw = _simPlayer.Yaw;
    }

    /// <summary>Turns what the sim reported into the screen's feedback (text, sound, effects).</summary>
    private void ApplySimEvents()
    {
        foreach (var e in _host.DrainEvents())
        {
            switch (e)
            {
                case MonsterDamagedEvent d when d.Source == DamageSource.AutoAttack:
                    AudioService.Play(Sfx.Hit, d.Crit ? 0.7f : 0.5f, d.Crit ? -0.2f : (Random.Shared.NextSingle() - 0.5f) * 0.2f);
                    _playerAvatar?.Attack();
                    ViewOf(d.Monster).Avatar?.Hit();
                    AddWorldText(d.Crit ? LF("mono.world.crit", d.Damage) : $"-{d.Damage}",
                                 d.Crit ? new Color(255, 200, 60) : new Color(220, 120, 80), HeadOf(ViewOf(d.Monster)));
                    break;
                case MonsterDamagedEvent d when d.Source == DamageSource.Skill:
                    AudioService.Play(Sfx.Hit, 0.55f, -0.1f);
                    ViewOf(d.Monster).Avatar?.Hit();
                    AddWorldText($"-{d.Damage}", new Color(220, 80, 80), HeadOf(ViewOf(d.Monster)));
                    break;
                case MonsterDamagedEvent d when d.Source == DamageSource.AreaSkill:
                    ViewOf(d.Monster).HitFlashTimer = 0.22f;
                    break;
                case MonsterDamagedEvent d when d.Source == DamageSource.Poison:
                    ShowInfo(LF("mono.world.poison_tick", d.Damage), new Color(80, 200, 80));
                    break;
                case MissedEvent:
                    _playerAvatar?.Attack();
                    ShowInfo(L("mono.world.miss"), new Color(180, 180, 180));
                    break;
                case DodgedEvent dodged:
                    ViewOf(dodged.Monster).Avatar?.Attack();
                    AddWorldText(L("mono.world.dodge"), new Color(170, 200, 230), PlayerHead);
                    if (dodged.Monster.IsRanged) Shoot(dodged.Monster);
                    break;
                case EffectAppliedEvent fx:
                    ShowEffect(fx);
                    break;
                case ManaRestoredEvent mana:
                    AddWorldText(LF("mono.world.mana_mp", mana.Amount), new Color(60, 120, 210), PlayerHead);
                    break;
                case AreaHitEvent a:
                    AddFloatText(LF("mono.world.aoe_hit", a.TotalDamage, a.Hits), new Color(220, 160, 60));
                    break;
                case HealedEvent h:
                    AddWorldText(LF("mono.world.heal_hp", h.Amount), new Color(80, 200, 80), PlayerHead);
                    break;
                case SkillCastEvent:
                    _playerAvatar?.Cast();
                    AudioService.Play(Sfx.SkillCast, 0.55f);
                    break;
                case MonsterKilledEvent k:
                    AudioService.Play(Sfx.MonsterDeath, 0.5f);
                    PresentKill(KillSummary.From(k));
                    break;
                case RemoteKillEvent rk:
                    AudioService.Play(Sfx.MonsterDeath, 0.5f);
                    PresentKill(rk.Summary);
                    break;
                case WaypointDiscoveredEvent wd:
                    ShowQuestMsg(LF("mono.world.waypoint_discovered", wd.Waypoint.Name), new Color(100, 180, 255));
                    break;
                case TravelledEvent tr:
                    UpdateFace(_simPlayer.Face, announce: true);
                    AddFloatText(LF("mono.world.travelled", tr.Waypoint.Name), new Color(100, 180, 255));
                    break;
                case SkillRefusedEvent sr:
                    ShowSkillRefusal(sr.Result);
                    break;
                case TravelRefusedEvent trr:
                    ShowTravelRefusal(trr.Result);
                    break;
                case DisconnectedEvent dc:
                    LeaveOnline(dc.Reason);
                    return;
                case PlayerHitEvent hit:
                    AudioService.Play(Sfx.PlayerHurt, 0.45f);
                    ViewOf(hit.Monster).Avatar?.Attack();
                    _playerAvatar?.Hit();
                    AddWorldText(LF("mono.world.dmg_hp", hit.Damage), new Color(200, 80, 60), PlayerHead);
                    if (hit.Monster.IsRanged) Shoot(hit.Monster);
                    break;
                case PlayerDiedEvent:
                    OnPlayerDied();
                    break;
                case MoveDeniedEvent denied:
                    AddFloatText(WorldDataService.DeniedReason(_player, denied.Room), new Color(200, 80, 80));
                    break;
                case FaceChangedEvent f:
                    UpdateFace(f.ToFace, announce: true);
                    break;
            }
        }
    }

    /// <summary>Feedback for a Lib effect a skill applied: the common ones by their own text, the
    /// rest by the effect's name.</summary>
    private void ShowEffect(EffectAppliedEvent fx)
    {
        switch (fx.Effect.Type)
        {
            case EffectType.Poison:  ShowInfo(L("mono.world.poisoned"), new Color(60, 200, 60));   break;
            case EffectType.Stun:    ShowInfo(L("mono.world.stunned"), new Color(140, 140, 220));  break;
            case EffectType.Silence: ShowInfo(L("mono.world.silenced"), new Color(170, 120, 200)); break;
            default:
                ShowInfo(LF(fx.Monster == null ? "mono.world.effect_self" : "mono.world.effect_target", fx.Effect.Name),
                         new Color(200, 190, 140));
                break;
        }
    }

    // ── Room tracking ─────────────────────────────────────────────────────────

    private void UpdateFace(int faceIndex, bool announce)
    {
        _currentFace = faceIndex;
        if (faceIndex >= 0) _visitedFaces.Add(faceIndex);
        var face     = faceIndex >= 0 ? _navMesh.Faces[faceIndex] : null;

        _currentRoom = face?.RoomId.HasValue == true
            ? WorldDataService.GetRoom(face.RoomId.Value) : null;
        // Keep the character's room current, not only at save time: Lib rules read it (room-bound
        // quest objectives, for one).
        if (_currentRoom != null) _player.CurrentRoomId = _currentRoom.Id;

        string previousName = _roomName;
        _roomName = _currentRoom != null
            ? WorldDataService.GetRoomName(_currentRoom)
            : face?.RoomName ?? "";

        // Zone / terrain transition
        string newTerrain = face?.Terrain ?? "grass";
        if (newTerrain != _currentTerrain)
        {
            bool enteringUnderground = newTerrain is "dungeon" or "cave";
            bool leavingUnderground  = _currentTerrain is "dungeon" or "cave";

            if (announce && (enteringUnderground || leavingUnderground))
            {
                string zoneLabel = enteringUnderground
                    ? LF("mono.world.entering", _roomName)
                    : L("mono.world.returning_surface");
                _zoneOverlay.Trigger(WorldDataService.AsciiSafe(zoneLabel));
                AudioService.Play(Sfx.EnterDungeon, 0.7f);
            }

            _currentTerrain = newTerrain;
            AudioService.SetAmbientZone(_currentTerrain);
        }

        // Only when the name changes: a town of several faces (Royas) is one place.
        if (announce && _roomName.Length > 0 && _roomName != previousName)
        {
            _roomNameTimer = RoomNameTime;   // the banner says "hostile area" under the name itself
        }

        // Waypoint discovery is the simulation's (WaypointDiscoveredEvent), the realm's online.

        // The current face and the rooms next to it are loaded: their monsters (spawned on first need),
        // NPCs and gather nodes are all there; talking and gathering stay with this face.
        _monsters = GetOrSpawnMonsters(faceIndex);
        _npcs = GetOrSpawnNpcs(faceIndex);
        _visibleNpcs = _navMesh.WithNeighbours(faceIndex).SelectMany(GetOrSpawnNpcs).ToList();
        _gatherNodes = GetOrSpawnGatherNodes(faceIndex);
        _visibleGatherNodes = _navMesh.WithNeighbours(faceIndex).SelectMany(GetOrSpawnGatherNodes).ToList();

        // Clear any target that no longer belongs to this face
        if (_target != null && !_monsters.Contains(_target))
            _target = null;
    }

    /// <summary>Views of the monsters on a face and its neighbours. The sim decides which monsters exist
    /// (spawning them on first need, at any time of day).</summary>
    private List<WorldMonster> GetOrSpawnMonsters(int faceIndex)
    {
        var sims = _navMesh.WithNeighbours(faceIndex).SelectMany(_host.MonstersOnFace).ToList();
        // Online, monster mirrors come and go with snapshots: forget the views of ones that left.
        if (Online && _monsterViews.Count > sims.Count)
            foreach (var gone in _monsterViews.Keys.Where(k => !sims.Contains(k)).ToList())
                _monsterViews.Remove(gone);
        return sims.Select(ViewOf).ToList();
    }

    private List<WorldNpc> GetOrSpawnNpcs(int faceIndex)
    {
        if (faceIndex < 0) return new();
        if (_faceNpcs.TryGetValue(faceIndex, out var cached)) return cached;

        var list = _worldNpcs
            .Where(n => _navMesh.FindFaceIndex(new Vector2(n.Position.X, n.Position.Z)) == faceIndex)
            .ToList();
        _faceNpcs[faceIndex] = list;
        return list;
    }

    private List<WorldGatherNode> GetOrSpawnGatherNodes(int faceIndex)
    {
        if (faceIndex < 0) return new();
        if (_faceGatherNodes.TryGetValue(faceIndex, out var cached)) return cached;

        var face = _navMesh.Faces[faceIndex];
        var room = face.RoomId.HasValue ? WorldDataService.GetRoom(face.RoomId.Value) : null;

        var list = new List<WorldGatherNode>();
        foreach (var p in face.GatherNodes)
        {
            var spot = room?.GatheringSpots.FirstOrDefault(s => s.Type == p.Type);
            list.Add(new WorldGatherNode(p.Type, new Vector3(p.X, 0f, p.Z), p.Label, spot));
        }

        _faceGatherNodes[faceIndex] = list;
        return list;
    }

    private void HandleGather()
    {
        if (_nearbyNode == null) return;

        if (_nearbyNode.IsDepleted)
        {
            AddFloatText(LF("mono.world.node_depleted", _nearbyNode.Label), new Color(160, 140, 100));
            return;
        }

        if (_nearbyNode.Spot == null || _currentRoom == null)
        {
            AddFloatText(L("mono.world.nothing_to_gather"), Theme.ForegroundDim);
            return;
        }

        var node = _nearbyNode; // the player may walk off before an online result arrives
        _runner.Run(_actions.GatherAsync(_currentRoom.Id), r =>
        {
            if (r.Success)
            {
                node.TryConsume(); // the node's visual charges are client-side presentation
                AudioService.Play(node.Type switch
                {
                    GatheringType.Ore  => Sfx.GatherOre,
                    GatheringType.Tree => Sfx.GatherWood,
                    _                  => Sfx.GatherHerb,
                }, 0.6f);
                AddFloatText($"+ {node.Label}", new Color(120, 200, 120));
                return;
            }
            switch (r.Reason)
            {
                case "no_tool":
                    string toolHint = node.Type switch
                    {
                        GatheringType.Ore  => L("mono.world.need_pickaxe"),
                        GatheringType.Tree => L("mono.world.need_axe"),
                        _                  => L("mono.world.need_tool"),
                    };
                    AddFloatText(toolHint, new Color(200, 165, 60));
                    break;
                case "inventory_full":
                    AddFloatText(L("mono.world.inventory_full"), new Color(200, 80, 60));
                    break;
                case "skill_too_low": // spots can require a job skill level (Lib v0.3)
                    AddFloatText(L("mono.world.gather_skill_low"), new Color(200, 165, 60));
                    break;
                case "in_combat":
                    AddFloatText(L("mono.world.gather_in_combat"), new Color(200, 120, 60));
                    break;
                case "dead":
                    AddFloatText(L("mono.world.gather_dead"), new Color(200, 80, 60));
                    break;
                default: // depleted, no_spots, wrong_room
                    AddFloatText(LF("mono.world.node_depleted", node.Label), new Color(160, 140, 100));
                    break;
            }
        });
    }

    // ── Targeting ─────────────────────────────────────────────────────────────

    private void SelectNearestTarget()
    {
        WorldMonster? nearest  = null;
        float         bestDist = float.MaxValue;
        Vector3       flat     = new(_pos.X, 0f, _pos.Z);

        // Monsters in this room first; the next room's only when none is left here.
        var pool = _monsters.Any(m => m.IsAlive && m != _target && m.SpawnFace == _currentFace)
            ? _monsters.Where(m => m.SpawnFace == _currentFace) : _monsters;
        foreach (var m in pool)
        {
            if (!m.IsAlive || m == _target) continue;
            float d = Vector3.Distance(flat, new Vector3(m.Position.X, 0f, m.Position.Z));
            if (d < bestDist) { bestDist = d; nearest = m; }
        }

        if (nearest != null) _target = nearest;
    }

    private WorldMonster? TryPickTarget(int mouseX, int mouseY)
    {
        var gd = ScreenManager.Instance.GraphicsDevice;

        // Rebuild matrices to match Draw
        float cosP      = MathF.Cos(_camPitch);
        Vector3 headPos = _pos + new Vector3(0f, 1.4f, 0f);
        Vector3 camOff  = new Vector3(
            MathF.Sin(_camYaw) * cosP * _camDist,
           -MathF.Sin(_camPitch) * _camDist,
            MathF.Cos(_camYaw) * cosP * _camDist);

        Matrix view = Matrix.CreateLookAt(headPos + camOff, headPos, Vector3.Up);
        Matrix proj = Matrix.CreatePerspectiveFieldOfView(
            MathHelper.ToRadians(70f), (float)_sw / _sh, 0.05f, 600f);

        Vector3 nearPt = gd.Viewport.Unproject(new Vector3(mouseX, mouseY, 0f), proj, view, Matrix.Identity);
        Vector3 farPt  = gd.Viewport.Unproject(new Vector3(mouseX, mouseY, 1f), proj, view, Matrix.Identity);
        Vector3 ray    = Vector3.Normalize(farPt - nearPt);

        WorldMonster? best    = null;
        float         bestDist = float.MaxValue;
        foreach (var m in _monsters)
        {
            if (!m.IsAlive) continue;
            float t = RaySphere(nearPt, ray, m.Position + new Vector3(0f, 0.9f, 0f), 0.65f);
            if (t >= 0f && t < bestDist) { bestDist = t; best = m; }
        }
        _target = best;   // null clears the target if clicking empty space
        return best;
    }

    private static float RaySphere(Vector3 origin, Vector3 dir, Vector3 center, float r)
    {
        Vector3 oc = origin - center;
        float b = Vector3.Dot(oc, dir);
        float c = Vector3.Dot(oc, oc) - r * r;
        float d = b * b - c;
        return d < 0f ? -1f : -b - MathF.Sqrt(d);
    }

    // ── Skills ────────────────────────────────────────────────────────────────

    /// <summary>Asks the sim to use a skill: it casts now, or queues it and walks into range.
    /// Feedback for refusals is shown here; hits, kills and heals arrive as sim events.</summary>
    private void TryActivateSkill(Skill skill) => ShowSkillRefusal(_host.UseSkill(skill));

    /// <summary>Feedback for a refused skill: right away offline, when the realm answers online.</summary>
    private void ShowSkillRefusal(SkillUse result)
    {
        switch (result)
        {
            case SkillUse.NotReady:      AddFloatText(L("mono.world.not_ready"), Theme.ForegroundDim);          break;
            case SkillUse.NotEnoughMana: AddFloatText(L("mono.world.not_enough_mana"), new Color(60, 120, 210)); break;
            case SkillUse.NoTarget:      AddFloatText(L("mono.world.no_target"), new Color(200, 100, 60));       break;
            case SkillUse.Stunned:       AddFloatText(L("mono.world.cant_act_stunned"), new Color(140, 140, 220)); break;
            case SkillUse.Silenced:      AddFloatText(L("mono.world.cant_cast_silenced"), new Color(170, 120, 200)); break;
        }
    }

    // GM1/GM3/GM6: presents a kill. The sim already paid the rewards (Myria.Mono.Lib's KillRewards;
    // the realm online): XP, quest kill progress and loot. Items that didn't fit a full inventory
    // lie at the kill site (the sim's, the realm's online), picked up later with Interact.
    private void PresentKill(KillSummary kill)
    {
        // No XP: you fell in the fight and the others finished it (P3; quests still count).
        AddFloatText(kill.Xp > 0 ? LF("mono.world.defeated", kill.Xp) : L("mono.world.defeated_fallen"), Theme.GoldSoft);
        foreach (var quest in kill.QuestNames)
            AddFloatText(LF("mono.world.quest_complete", WorldDataService.Localize(quest)), Theme.GoldSoft);

        // MP5: the loot lies on the ground; the side with the most damage owns it.
        if (kill.LootMaster is { } master)
            AddFloatText(LF("mono.world.loot_to_master", master), new Color(120, 180, 255));
        else if (kill.Loot.Count > 0)
            AddFloatText(LF("mono.world.loot_on_ground", LootText(kill.Loot)), new Color(170, 210, 120));
    }

    private static string LootText(IEnumerable<LootLine> loot)
        => string.Join(", ", loot.Select(l => l.Count > 1 ? $"{l.Count} {WorldDataService.GetItemName(l.Name)}"
                                                          : WorldDataService.GetItemName(l.Name)));

    /// <summary>Interact near your loot: the sim (the realm online) picks up what fits.</summary>
    private void TryPickupNearbyLoot()
    {
        _runner.Run(_host.PickUpLootAsync(), r =>
        {
            if (!r.Nearby) { ShowInfo(L("mono.world.nothing_nearby"), Theme.ForegroundDim); return; }
            if (r.PickedUp.Count > 0) AudioService.Play(Sfx.PickUp, 0.6f);
            foreach (var line in r.PickedUp)
            {
                string name = WorldDataService.GetItemName(line.Name);
                ShowInfo(line.Count > 1 ? $"+ {line.Count} {name}" : $"+ {name}", new Color(180, 220, 120));
            }
            if (r.Full) ShowInfo(L("mono.world.inventory_full"), Theme.Error);
        });
    }

    private bool IsNearLoot() => _host.LootSpots.Any(spot =>
        System.Numerics.Vector2.Distance(new(_pos.X, _pos.Z), spot) <= WorldSim.PickupRange);

    // ── Death / respawn ───────────────────────────────────────────────────────

    /// <summary>The sim reported the player's death (it already cleared combat state and applied
    /// the death XP penalty, GM5). Only the screen's side remains.</summary>
    private void OnPlayerDied()
    {
        _deathTimer = DeathRespawnDelay;
        _floatTexts.Clear();
    }

    private WorldWaypoint? NearbyWaypoint()
        => _waypoints.FirstOrDefault(w =>
            Vector3.Distance(new Vector3(_pos.X, 0f, _pos.Z), new Vector3(w.Position.X, 0f, w.Position.Z))
            <= WorldWaypoint.InteractRange);

    /// <summary>Asks the host to travel to <paramref name="wp"/>'s shrine. The simulation checks it
    /// (standing at a shrine, destination discovered) and reports the trip as a TravelledEvent;
    /// online the realm decides and refusals come back as TravelRefusedEvent.</summary>
    private void TravelTo(WorldWaypoint wp) => ShowTravelRefusal(_host.TravelTo(wp.RoomId));

    private void ShowTravelRefusal(TravelResult result)
    {
        if (result != TravelResult.Travelled)
            AddFloatText(L("mono.world.travel_refused"), Theme.Error);
    }

    /// <summary>The realm ended the game connection (kick, ban, revoked login, or it went away):
    /// back to the character list, saying why.</summary>
    private void LeaveOnline(string? reason)
    {
        string notice = L(reason switch
        {
            KickReasons.Banned         => "mono.online.left.banned",
            KickReasons.SessionRevoked => "mono.online.left.session_revoked",
            KickReasons.AccountDeleted or KickReasons.AccountRenamed => "mono.online.left.account_changed",
            KickReasons.Kicked         => "mono.online.left.kicked",
            _                          => "mono.online.left.connection_lost",
        });
        OnlineCharacterSelectScreen.PendingNotice = notice;   // shown when the list reappears
        ScreenManager.Instance.GoBack();
    }

    /// <summary>Back to life at the nearest discovered waypoint (the simulation's rule; online the
    /// realm's record of discoveries), with full HP/MP.</summary>
    private void Respawn()
    {
        _host.Respawn();
        if (Online)
        {
            // The realm's next snapshot brings the player back; ask again only if it doesn't.
            _deathTimer = 1f;
            return;
        }
        UpdateFace(_navMesh.FindFaceIndex(_simPlayer.Position), announce: false);
        SyncPlayerFromSim();
    }
}
