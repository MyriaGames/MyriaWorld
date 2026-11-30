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

/// <summary>The HUD: character bars, target frame, minimap and clock, quest tracker, skill bar, combat text. (Part of <see cref="WorldScreen"/>, split by area.)</summary>
public partial class WorldScreen
{
    // ── HUD ───────────────────────────────────────────────────────────────────

    private void DrawHud(SpriteBatch sb)
    {
        // ── Character info (top-left) ────────────────────────────────────────────
        string info = LF("mono.world.hud_info", _player.Name, _player.Level, _player.Class);
        Gfx.Rect(sb, 0, 0, (int)Assets.FontNormal.MeasureString(info).X + 28, 40,
            new Color(0, 0, 0, 140));
        Gfx.Text(sb, Assets.FontNormal, info, new Vector2(14, 10), Theme.GoldSoft);

        // HP / MP / XP: bars tall enough for their value written inside
        const int barW = 220, barH = 20, barStep = 24, barTop = 46;
        DrawBar(sb, 14, barTop, barW, barH, _player.CurrentHealth, _player.MaxHealth,
            new Color(80, 180, 80), "HP");
        DrawBar(sb, 14, barTop + barStep, barW, barH, _player.CurrentMana, _player.MaxMana,
            new Color(60, 120, 210), "MP");
        DrawBar(sb, 14, barTop + 2 * barStep, barW, barH,
            (int)Math.Min(_player.Experience, int.MaxValue),
            (int)Math.Min(Math.Max(1, _player.ExpForNextLvl), int.MaxValue),
            new Color(170, 130, 40), "XP");

        // Money display
        int belowBars = barTop + 3 * barStep + 2;
        string moneyStr = _player.Money.Balance.ToString();
        var mSz = Assets.FontSmall.MeasureString(moneyStr);
        Gfx.Rect(sb, 14, belowBars, (int)mSz.X + 12, (int)mSz.Y + 2, new Color(0, 0, 0, 110));
        Gfx.Text(sb, Assets.FontSmall, moneyStr, new Vector2(20, belowBars + 1), new Color(200, 185, 115));

        if (_currentRoom?.HasMonsters == true)
        {
            int alive      = _monsters.Count(m => m.SpawnFace == _currentFace && m.IsAlive);
            int respawning = _monsters.Count(m => m.SpawnFace == _currentFace && m.IsRespawning);
            string danger  = LF("mono.world.hostile_hud", alive, respawning);
            var dSz = Assets.FontSmall.MeasureString(danger);
            int dy = belowBars + (int)mSz.Y + 8;
            Gfx.Rect(sb, 14, dy, (int)dSz.X + 16, (int)dSz.Y + 2, new Color(100, 30, 30, 180));
            Gfx.Text(sb, Assets.FontSmall, danger, new Vector2(22, dy + 1), new Color(220, 100, 80));
        }

        // GM2: Level-up overlay
        if (_levelUpTimer > 0f)
        {
            float alpha = MathHelper.Clamp(_levelUpTimer, 0f, 1f);
            string lvMsg = LF("mono.world.level_up_now", _levelUpTo);
            var lvSz = Assets.FontMedium.MeasureString(lvMsg);
            int lvY = _sh / 4;
            Gfx.Rect(sb, (int)((_sw - lvSz.X) / 2f) - 28, lvY - 10,
                (int)lvSz.X + 56, (int)lvSz.Y + 20, new Color(0, 0, 0, (int)(160 * alpha)));
            Gfx.Text(sb, Assets.FontMedium, lvMsg,
                new Vector2((_sw - lvSz.X) / 2f, lvY), Theme.GoldSoft * alpha);
        }

        // ── Minimap + clock (top-right) ───────────────────────────────────────
        int mapX = _sw - MinimapRenderer.Size - 14;
        int mapY = 14;
        _minimapRenderer.Draw(sb, mapX, mapY, _pos, _worldNpcs);

        // Clock under the minimap: time of day (the realm's online), night, and the weather.
        string weather = WeatherName(_weather.Current);
        string timeStr = (_dayNight.IsNight ? L("mono.world.night_tag") + " " : "")
                       + _dayNight.FormatTime()
                       + (weather.Length > 0 ? $"  {weather}" : "");
        var   timeSz  = Assets.FontSmall.MeasureString(Assets.SafeString(timeStr));
        int   timeX   = _sw - (int)timeSz.X - 14;
        int   timeY   = mapY + MinimapRenderer.Size + 6;
        Color timeCol = _dayNight.IsNight ? new Color(140, 160, 220) : new Color(220, 200, 120);
        Gfx.Rect(sb, timeX - 6, timeY - 2, (int)timeSz.X + 12, (int)timeSz.Y + 4, new Color(0, 0, 0, 130));
        Gfx.Text(sb, Assets.FontSmall, timeStr, new Vector2(timeX, timeY), timeCol);

        // ── Target panel (top centre), and below it who the monster is after ──
        if (_target != null)
        {
            // The painted portrait (shared with Wpf) on the left, if this monster has one.
            var portrait = GameArt.MonsterPortrait(_target.Data.Id);
            const int panelH = 58, portraitSz = panelH - 8;
            string targetName = Assets.SafeString(WorldDataService.Localize(_target.Data.Name));
            int nameW = (int)Assets.FontNormal.MeasureString(targetName).X + 20;
            int panelW = Math.Max(260, nameW) + (portrait != null ? portraitSz + 6 : 0);
            int px = (_sw - panelW) / 2, py = 14;
            int tx = portrait != null ? px + portraitSz + 10 : px;   // where name and bar start
            int textW = panelW - (tx - px);
            Gfx.Rect(sb, px, py, panelW, panelH, Theme.PanelBg);
            Gfx.Border(sb, new Rectangle(px, py, panelW, panelH),
                _target.IsAlive ? Theme.Gold * 0.7f : Theme.Gold * 0.3f);
            if (portrait != null)
            {
                var pr = new Rectangle(px + 4, py + 4, portraitSz, portraitSz);
                sb.Draw(portrait, pr, _target.IsAlive ? Color.White : Color.Gray * 0.6f);
                Gfx.Border(sb, pr, Theme.Gold * 0.5f);
            }
            Gfx.Text(sb, Assets.FontNormal, targetName, new Vector2(tx + 10, py + 6),
                _target.IsAlive ? Theme.Foreground : Theme.ForegroundDim);
            if (_target.IsAlive)
            {
                DrawBar(sb, tx + 10, py + 34, textW - 20, 18,
                    _target.Data.CurrentHealth, _target.Data.MaxHealth,
                    new Color(180, 60, 60), "HP");
            }
            else if (_target.IsRespawning)
            {
                string rt = LF("mono.world.respawn_timer", (int)Math.Ceiling(_target.RespawnTimeRemaining));
                var rtSz = Assets.FontSmall.MeasureString(rt);
                Gfx.Text(sb, Assets.FontSmall, rt,
                    new Vector2(tx + (textW - rtSz.X) / 2f, py + 34),
                    new Color(140, 140, 220));
            }

            if (_target.IsAlive && TargetOf(_target) is { } victim)
            {
                bool me = string.Equals(victim, _player.Name, StringComparison.OrdinalIgnoreCase);
                string line = Assets.SafeString(me ? L("mono.world.targeting_you") : LF("mono.world.targeting", victim));
                var lSz = Assets.FontSmall.MeasureString(line);
                var box = new Rectangle((int)((_sw - lSz.X) / 2f) - 8, py + panelH + 4, (int)lSz.X + 16, (int)lSz.Y + 4);
                Gfx.Rect(sb, box, new Color(0, 0, 0, 150));
                Gfx.Text(sb, Assets.FontSmall, line, new Vector2(box.X + 8, box.Y + 2),
                         me ? new Color(230, 110, 90) : new Color(150, 200, 240));
            }
        }

        // ── Active quest tracker (top-right, below the clock) ─────────────────
        DrawQuestTracker(sb, timeY + (int)timeSz.Y + 10);

        // ── Room name announcement ────────────────────────────────────────────
        if (_roomNameTimer > 0f && _roomName.Length > 0)
        {
            float alpha = MathHelper.Clamp(_roomNameTimer, 0f, 1f);
            var   sz    = Assets.FontMedium.MeasureString(_roomName);
            string? sub = _currentRoom?.HasMonsters == true ? L("mono.world.hostile_area") : null;
            var   subSz = sub is null ? Vector2.Zero : Assets.FontNormal.MeasureString(sub);
            int   ry    = _sh / 3;
            float w     = Math.Max(sz.X, subSz.X);
            Gfx.Rect(sb, (int)((_sw - w) / 2f) - 24, ry - 8,
                (int)w + 48, (int)(sz.Y + subSz.Y) + 16, new Color(0, 0, 0, (int)(130 * alpha)));
            Gfx.Text(sb, Assets.FontMedium, _roomName,
                new Vector2((_sw - sz.X) / 2f, ry), Theme.GoldSoft * alpha);
            if (sub != null)
                Gfx.Text(sb, Assets.FontNormal, sub, new Vector2((_sw - subSz.X) / 2f, ry + sz.Y), new Color(220, 130, 60) * alpha);
        }

        // UI3: Floating combat / status text
        foreach (var ft in _floatTexts)
        {
            float elapsed = FloatTextTime - ft.Timer;
            float dy      = elapsed / FloatTextTime * FloatDriftPx;
            float alpha   = MathHelper.Clamp(ft.Timer / (FloatTextTime * 0.4f), 0f, 1f);
            var   sz      = Assets.FontNormal.MeasureString(ft.Msg);
            Vector2 at;
            if (ft.World is { } world)
            {
                // Over its spot in the world, rising in world units; hidden while behind the camera.
                var right = Vector3.Normalize(new Vector3(_lastView.M11, _lastView.M21, _lastView.M31));
                var p = ScreenManager.Instance.GraphicsDevice.Viewport.Project(
                    world + right * ft.X + Vector3.Up * (elapsed / FloatTextTime * 1.2f), _lastProj, _lastView, Matrix.Identity);
                if (p.Z is < 0f or > 1f) continue;
                at = new Vector2(p.X - sz.X / 2f, p.Y - sz.Y);
                Gfx.Text(sb, Assets.FontNormal, ft.Msg, at + Vector2.One, Color.Black * (0.7f * alpha));
            }
            else at = new Vector2(ft.X - sz.X / 2f, ft.StartY - dy);
            Gfx.Text(sb, Assets.FontNormal, ft.Msg, at, ft.Color * alpha);
        }

        // ── Level-up banner (above room name) ────────────────────────────────
        if (_levelUpTimer > 0f && _levelUpMsg.Length > 0)
        {
            float alpha = MathHelper.Clamp(_levelUpTimer, 0f, 1f);
            var   sz    = Assets.FontMedium.MeasureString(_levelUpMsg);
            int   ry    = _sh / 3 - 60;
            Gfx.Rect(sb, (int)((_sw - sz.X) / 2f) - 36, ry - 12,
                (int)sz.X + 72, (int)sz.Y + 24, new Color(0, 0, 0, (int)(190 * alpha)));
            Gfx.Text(sb, Assets.FontMedium, _levelUpMsg,
                new Vector2((_sw - sz.X) / 2f, ry), new Color(220, 185, 60) * alpha);
        }

        // ── Nearby interaction prompt (NPC talk or loot pickup) ───────────────
        if (!_isDead && !_dialogueOverlay.IsOpen)
        {
            WorldNpc? nearNpc = _worldNpcs.FirstOrDefault(n =>
                Vector3.Distance(new Vector3(_pos.X, 0f, _pos.Z),
                                 new Vector3(n.Position.X, 0f, n.Position.Z)) <= WorldNpc.InteractRange);
            bool nearLoot = IsNearLoot();

            string? prompt     = null;
            Color   promptCol  = Color.White;
            if (nearNpc != null)   { prompt = LF("mono.world.talk_to", nearNpc.Name); promptCol = new Color(80, 200, 120); }
            else if (nearLoot)     { prompt = L("mono.world.pick_up");                 promptCol = Theme.GoldSoft; }
            else if (GuildDoorAction() is { } door)
            {
                prompt = L(door ? "mono.guild.prompt_enter" : "mono.guild.prompt_leave");
                promptCol = new Color(120, 220, 140);
            }
            else if (NearbyShop() is { } stall)
            {
                prompt = !stall.Open || IsMe(stall.Owner) ? L("mono.shop.prompt_own") : LF("mono.shop.prompt", stall.Owner);
                promptCol = new Color(240, 170, 120);
            }
            else if (NearbyWaypoint() != null) { prompt = L("mono.world.use_waypoint"); promptCol = new Color(100, 180, 255); }

            if (prompt != null)
            {
                var phSz = Assets.FontNormal.MeasureString(prompt);
                int phY  = _sh / 2 + 50;
                Gfx.Rect(sb, (int)((_sw - phSz.X) / 2f) - 14, phY - 4,
                    (int)phSz.X + 28, (int)phSz.Y + 8, new Color(0, 0, 0, 150));
                Gfx.Text(sb, Assets.FontNormal, prompt,
                    new Vector2((_sw - phSz.X) / 2f, phY), promptCol);
            }
        }

        // ── Skill bar (bottom centre) ─────────────────────────────────────────
        DrawSkillBar(sb);

        // ── Control hint (very bottom) ────────────────────────────────────────
        string hint = L("mono.world.controls_hint");
        var hSz = Assets.FontSmall.MeasureString(hint);
        Gfx.Rect(sb, (int)((_sw - hSz.X) / 2f) - 8, _sh - 28, (int)hSz.X + 16, 22,
            new Color(0, 0, 0, 120));
        Gfx.Text(sb, Assets.FontSmall, hint,
            new Vector2((_sw - hSz.X) / 2f, _sh - 24), Theme.ForegroundDim);
    }

    /// <summary>Who a monster is after, by name: the realm says it online; offline it can only be
    /// the player. Null while it isn't after anyone.</summary>
    private string? TargetOf(WorldMonster m)
    {
        if (m.State != MonsterAiState.Aggroed) return null;
        if (_remote != null) return m.Sim.RemoteTargetName;
        return m.Sim.TargetId == LocalPlayerId ? _player.Name : null;
    }

    private void DrawQuestTracker(SpriteBatch sb, int py)
    {
        // Pick the first in-progress or just-completed quest if tracked one is gone
        if (_trackedQuest == null || !_player.ActiveQuests.Contains(_trackedQuest))
            _trackedQuest = _player.ActiveQuests.FirstOrDefault();
        if (_trackedQuest == null) return;

        var q = _trackedQuest;
        const int panelW = 230;
        int px = _sw - panelW - 14;

        bool ready = q.Status == QuestStatus.Completed;

        // Collect objective lines
        var lines = new List<(string text, bool done)>();
        foreach (var (id, req) in q.RequiredKills)
        {
            q.KillProgress.TryGetValue(id, out int got);
            string mobName = GetMonsterName(id);
            lines.Add(($"  {mobName}: {got}/{req}", got >= req));
        }
        foreach (var (itemId, req) in q.RequiredItems)
            lines.Add(($"  {WorldDataService.Localize($"item.{itemId}")} (x{req})", false));

        if (lines.Count == 0)
            lines.Add((L("mono.world.tracker_return"), ready));

        if (ready && q.RequiredKills.Count > 0)
            lines.Add((L("mono.world.tracker_return_ready"), true));

        int lh = Assets.FontSmall.LineSpacing;   // the font's own line height, so lines never touch
        int panelH = 6 + lh + lines.Count * lh + 6;
        Gfx.Rect(sb, px, py, panelW, panelH, Theme.PanelBg);
        Gfx.Border(sb, new Rectangle(px, py, panelW, panelH),
            ready ? new Color(120, 220, 80) * 0.8f : Theme.Gold * 0.45f);

        // Title
        string title = WorldDataService.Localize(q.Name);
        if (title.Length > 25) title = title[..25] + "..";
        Gfx.Text(sb, Assets.FontSmall, title, new Vector2(px + 8, py + 6),
            ready ? new Color(120, 220, 80) : Theme.GoldSoft);

        for (int i = 0; i < lines.Count; i++)
        {
            Color col = lines[i].done ? new Color(120, 220, 80) : Theme.ForegroundDim;
            Gfx.Text(sb, Assets.FontSmall, lines[i].text,
                new Vector2(px + 8, py + 6 + lh + i * lh), col);
        }
    }

    private static string GetMonsterName(int monsterId)
    {
        var m = Myria.Lib.Core.Services.MonsterService.GetMonsterById(monsterId);
        return m != null ? WorldDataService.Localize(m.Name) : $"#{monsterId}";
    }

    private void DrawSkillBar(SpriteBatch sb)
    {
        const int slotSz = 62, gap = 4;
        int count = Math.Min(_player.Skills.Count, 9);
        if (count == 0) return;

        int barX = (_sw - (count * (slotSz + gap) - gap)) / 2;
        int barY = _sh - slotSz - 38;
        (Skill Skill, Rectangle Slot, bool HasTarget, bool HasMana)? hovered = null;

        for (int i = 0; i < count; i++)
        {
            var  skill    = _player.Skills[i];
            int  sx       = barX + i * (slotSz + gap);
            bool hasMana  = _player.CurrentMana >= skill.ManaCost;
            bool hasTarget = skill.Target != SkillTarget.SingleEnemy || (_target is { IsAlive: true });
            bool onCd     = _cooldowns.ContainsKey(skill.Id);
            bool usable   = hasMana && hasTarget && !onCd;

            var slot = new Rectangle(sx, barY, slotSz, slotSz);

            // Slot background, then the painted skill icon (shared with Wpf) or the name
            Color bg = usable ? Theme.PanelDark : new Color(18, 14, 22, 210);
            Gfx.Rect(sb, sx, barY, slotSz, slotSz, bg);
            var icon = GameArt.SkillIcon(skill.Id);
            if (icon != null)
                sb.Draw(icon, new Rectangle(sx + 2, barY + 2, slotSz - 4, slotSz - 4), onCd ? Color.Gray * 0.6f : Color.White);
            else
            {
                string name = skill.Name.Length > 9 ? skill.Name[..9] : skill.Name;
                var    nSz  = Assets.FontSmall.MeasureString(name);
                Gfx.Text(sb, Assets.FontSmall, name,
                    new Vector2(sx + (slotSz - nSz.X) / 2f, barY + 22),
                    usable ? Theme.Foreground : Theme.ForegroundDim);
            }
            // Why it can't be used, as a tint: red = no target, blue = not enough mana
            if (!hasTarget)      Gfx.Rect(sb, sx, barY, slotSz, slotSz, new Color(120, 20, 10, 45));
            else if (!hasMana)   Gfx.Rect(sb, sx, barY, slotSz, slotSz, new Color(10, 20, 120, 110));
            Gfx.Border(sb, slot, !hasTarget ? new Color(200, 80, 50) : usable ? Theme.Gold * 0.75f : Theme.Gold * 0.25f);

            // Hotkey number (top-left) and mana cost (bottom-left), on small dark backs
            string key = $"{i + 1}";
            var kSz = Assets.FontSmall.MeasureString(key);
            Gfx.Rect(sb, sx + 2, barY + 2, (int)kSz.X + 6, (int)kSz.Y, new Color(0, 0, 0, 150));
            Gfx.Text(sb, Assets.FontSmall, key, new Vector2(sx + 5, barY + 2), Theme.Foreground);
            string mp = $"{skill.ManaCost}";
            var mSz = Assets.FontSmall.MeasureString(mp);
            Gfx.Rect(sb, sx + 2, barY + slotSz - (int)mSz.Y - 2, (int)mSz.X + 6, (int)mSz.Y, new Color(0, 0, 0, 150));
            Gfx.Text(sb, Assets.FontSmall, mp, new Vector2(sx + 5, barY + slotSz - mSz.Y - 2),
                     hasMana ? new Color(120, 170, 255) : new Color(230, 100, 90));

            if (slot.Contains(Mouse.GetState().Position)) hovered = (skill, slot, hasTarget, hasMana);

            // Cooldown overlay
            if (onCd && _cooldowns.TryGetValue(skill.Id, out float cd))
            {
                float frac = Math.Clamp(cd / GlobalCooldown, 0f, 1f);
                int   coverH = (int)(slotSz * frac);
                Gfx.Rect(sb, sx, barY, slotSz, coverH, new Color(0, 0, 0, 160));
                var cdSz = Assets.FontSmall.MeasureString($"{cd:F1}");
                Gfx.Text(sb, Assets.FontSmall, $"{cd:F1}",
                    new Vector2(sx + (slotSz - cdSz.X) / 2f, barY + slotSz / 2f - 7f),
                    Theme.Gold);
            }

        }

        // Hover: the skill's name, cost and why it can't be used right now
        if (hovered is { } h)
        {
            var lines = new List<(string Text, Color Color)> { (Assets.SafeString(h.Skill.Name), Theme.GoldSoft),
                                                               (LF("mono.world.skill_mana", h.Skill.ManaCost), new Color(120, 170, 255)) };
            if (!h.HasTarget) lines.Add((L("mono.world.target_label"), new Color(220, 100, 70)));
            else if (!h.HasMana) lines.Add((L("mono.world.skill_no_mana"), new Color(220, 100, 70)));
            float w = lines.Max(l => Assets.FontSmall.MeasureString(l.Text).X) + 16;
            int lh = (int)Assets.FontSmall.LineSpacing;
            var box = new Rectangle((int)(h.Slot.Center.X - w / 2f), h.Slot.Y - lines.Count * lh - 14, (int)w, lines.Count * lh + 8);
            box.X = Math.Clamp(box.X, 4, _sw - box.Width - 4);
            Gfx.Rect(sb, box, Theme.PanelBg);
            Gfx.Border(sb, box, Theme.Gold * 0.7f);
            for (int l = 0; l < lines.Count; l++)
                Gfx.Text(sb, Assets.FontSmall, lines[l].Text, new Vector2(box.X + 8, box.Y + 4 + l * lh), lines[l].Color);
        }
    }

    private void DrawDeathOverlay(SpriteBatch sb)
    {
        // Full-screen dark vignette
        Gfx.Rect(sb, 0, 0, _sw, _sh, new Color(40, 0, 0, 200));

        float cx = _sw / 2f;
        float cy = _sh / 2f;

        // "You Died"
        var titleSz = Assets.FontMedium.MeasureString(L("mono.world.you_died"));
        Gfx.Text(sb, Assets.FontMedium, L("mono.world.you_died"),
            new Vector2(cx - titleSz.X / 2f, cy - 60),
            new Color(210, 50, 50));

        // Countdown / prompt
        int secs   = Math.Max(0, (int)Math.Ceiling(_deathTimer));
        string sub = secs > 0
            ? LF("mono.world.respawning_in", secs)
            : L("mono.world.respawning");
        var subSz = Assets.FontNormal.MeasureString(sub);
        Gfx.Text(sb, Assets.FontNormal, sub,
            new Vector2(cx - subSz.X / 2f, cy),
            new Color(180, 120, 120));
    }

    private static void DrawBar(SpriteBatch sb, int x, int y, int w, int h,
        int current, int max, Color fill, string label)
    {
        Gfx.Rect(sb, x, y, w, h, new Color(30, 30, 30, 180));
        if (max > 0)
            Gfx.Rect(sb, x, y, (int)(w * Math.Clamp((float)current / max, 0f, 1f)), h, fill);
        Gfx.Border(sb, new Rectangle(x, y, w, h), Theme.Gold * 0.5f);
        string text = $"{label} {current}/{max}";
        var size = Assets.FontSmall.MeasureString(text);
        if (h >= 16)
        {
            // Inside the bar, centred, with a shadow so it reads on every fill colour.
            var at = new Vector2(x + (w - size.X) / 2f, y + (h - size.Y) / 2f);
            Gfx.Text(sb, Assets.FontSmall, text, at + Vector2.One, Color.Black * 0.8f);
            Gfx.Text(sb, Assets.FontSmall, text, at, Color.White);
        }
        else
            Gfx.Text(sb, Assets.FontSmall, text, new Vector2(x + w + 6, y + (h - size.Y) / 2f), Theme.ForegroundDim);
    }
}
