using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Services;
using Myria.Lib.Core.Services.Manager;
using Myria.Mono.Services;

namespace Myria.Mono.UI;

public enum JobActionKind { None, Choose, Close }

/// <summary>What a click in the jobs window asks for: work as <see cref="JobId"/>, or stop (null).</summary>
public readonly record struct JobAction(JobActionKind Kind, string? JobId = null);

/// <summary>
/// The jobs window (Wpf's Jobs page): every job with its Skill, Knowledge and Fame levels, the active
/// one marked, and Work as / Stop working (starting a job waits out the change cooldown, shown on
/// top). Owns no rules: the choice goes through the game actions (the realm decides online).
/// </summary>
public sealed class JobsOverlay
{
    public const int Width = 780, Height = 500;
    private const int Pad = 18, RowH = 34;

    private readonly List<(Rectangle Rect, JobAction Action)> _hits = new();

    public static Rectangle Bounds(int sw, int sh) => new((sw - Width) / 2, (sh - Height) / 2, Width, Height);

    public JobAction Click(Point at)
    {
        foreach (var (rect, action) in _hits)
            if (rect.Contains(at)) return action;
        return default;
    }

    /// <summary>"3d 4h", "5h 12m" or "40m".</summary>
    public static string FormatCooldown(TimeSpan left) =>
        left.TotalDays >= 1 ? $"{(int)left.TotalDays}d {left.Hours}h"
        : left.TotalHours >= 1 ? $"{(int)left.TotalHours}h {left.Minutes}m"
        : $"{Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))}m";

    public void Draw(SpriteBatch sb, int sw, int sh, Character c, string toggleKey, Point mouse)
    {
        _hits.Clear();
        var r = Bounds(sw, sh);
        var small = Assets.FontSmall;
        Gfx.Rect(sb, 0, 0, sw, sh, new Color(0, 0, 0, 140));
        Gfx.Rect(sb, r, Theme.PanelBg);
        Gfx.Border(sb, r, Theme.Gold * 0.85f, 2);

        int x = r.X + Pad, y = r.Y + 12, w = Width - 2 * Pad;
        Gfx.Text(sb, Assets.FontMedium, L("mono.jobs.title"), new Vector2(x, y), Theme.GoldSoft);
        string current = c.ActiveJobId is { } id && JobManager.GetById(id) is { } active
            ? LF("mono.jobs.current", L(active.Name)) : L("mono.jobs.none_active");
        var cSz = small.MeasureString(current);
        Gfx.Text(sb, small, Assets.SafeString(current), new Vector2(r.Right - Pad - cSz.X, y + 8), Theme.ForegroundDim);
        y += 40;

        bool canChange = JobManager.CanChangeJob(c);
        if (!canChange)
        {
            var banner = new Rectangle(x, y, w, 26);
            Gfx.Rect(sb, banner, new Color(90, 50, 30, 200));
            Gfx.Border(sb, banner, Theme.Gold * 0.5f);
            Gfx.TextCentered(sb, small, LF("mono.jobs.cooldown", FormatCooldown(JobManager.GetCooldownRemaining(c))), banner, Theme.Foreground);
            y += 34;
        }

        // Column heads.
        int colSkill = x + 200, colKnow = x + 340, colFame = x + 480, colBtn = x + w - 150;
        Gfx.Text(sb, small, L("npc.jobmaster.skill"),     new Vector2(colSkill, y), Theme.ForegroundDim);
        Gfx.Text(sb, small, L("npc.jobmaster.knowledge"), new Vector2(colKnow, y),  Theme.ForegroundDim);
        Gfx.Text(sb, small, L("npc.jobmaster.fame"),      new Vector2(colFame, y),  Theme.ForegroundDim);
        y += 22;

        foreach (var job in JobManager.GetAll())
        {
            var entry = JobManager.GetOrAdd(c, job.Id);
            bool isActive = c.ActiveJobId == job.Id;
            var row = new Rectangle(x, y, w, RowH - 4);
            Gfx.Rect(sb, row, isActive ? Theme.Gold * 0.18f : Theme.PanelDark);
            if (isActive) Gfx.Rect(sb, row.X, row.Y, 3, row.Height, Theme.Gold);
            Gfx.Text(sb, small, Assets.SafeString(L(job.Name)), new Vector2(x + 10, y + 7), isActive ? Theme.GoldSoft : Theme.Foreground);
            Gfx.Text(sb, small, L(job.Type == "Gathering" ? "mono.jobs.gathering" : "mono.jobs.crafting"),
                new Vector2(x + 120, y + 7), Theme.ForegroundDim);
            MiniBar(sb, colSkill, y + 6, entry.SkillXp);
            MiniBar(sb, colKnow,  y + 6, entry.KnowledgeXp);
            MiniBar(sb, colFame,  y + 6, entry.FameXp);

            var btn = new Rectangle(colBtn, y + 2, 150, RowH - 8);
            bool enabled = isActive || canChange;
            string label = isActive ? L("npc.jobmaster.stop_working") : LF("mono.jobs.work", L(job.Name));
            Button(sb, btn, label, btn.Contains(mouse), enabled);
            if (enabled) _hits.Add((btn, new JobAction(JobActionKind.Choose, isActive ? null : job.Id)));
            y += RowH;
        }

        Gfx.Text(sb, small, LF("mono.jobs.footer_hint", toggleKey), new Vector2(x, r.Bottom - 32), Theme.ForegroundDim);
        var close = new Rectangle(r.Right - Pad - 110, r.Bottom - 40, 110, 28);
        Button(sb, close, L("mono.guild.close"), close.Contains(mouse), true);
        _hits.Add((close, new JobAction(JobActionKind.Close)));
    }

    private static void MiniBar(SpriteBatch sb, int x, int y, long xp)
    {
        var small = Assets.FontSmall;
        Gfx.Text(sb, small, LF("npc.jobmaster.level", JobXpService.GetLevel(xp)), new Vector2(x, y), Theme.Foreground);
        var bar = new Rectangle(x + 52, y + 4, 70, 10);
        Gfx.Rect(sb, bar, Theme.PanelBg);
        Gfx.Rect(sb, bar.X, bar.Y, (int)(bar.Width * Math.Clamp(JobXpService.GetProgressFraction(xp), 0, 1)), bar.Height, Theme.Gold * 0.7f);
        Gfx.Border(sb, bar, Theme.Gold * 0.35f);
    }

    private static void Button(SpriteBatch sb, Rectangle r, string label, bool hover, bool enabled)
    {
        float a = enabled ? 1f : 0.35f;
        Gfx.Rect(sb, r, (hover && enabled ? Theme.NavHover : Theme.PanelDark) * a);
        Gfx.Border(sb, r, Theme.Gold * (hover && enabled ? 0.9f : 0.5f) * a);
        if (Assets.FontSmall.MeasureString(label).X > r.Width - 8) label = label[..Math.Min(label.Length, 16)] + "..";
        Gfx.TextCentered(sb, Assets.FontSmall, Assets.SafeString(label), r, Theme.Foreground * a);
    }

    private static string L(string key) => WorldDataService.Localize(key);
    private static string LF(string key, params object[] args) => WorldDataService.LocalizeFormat(key, args);
}
