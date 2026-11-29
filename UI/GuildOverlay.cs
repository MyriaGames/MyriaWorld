using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Myria.Lib.Core.Entities.Characters;
using Myria.Mono.Lib.Net;
using Myria.Mono.Services;

namespace Myria.Mono.UI;

public enum GuildActionKind
{
    None, Select, Promote, Demote, Kick, MakeLeader, Leave, Disband, Accept, Decline, Close,
    ShowRoster, ShowApplications, Approve, Reject, ToggleApplications,
    ShowHall, BuildRoom, RankUp, RankDown, Donate, BuyHouse, FoundBase,
}

/// <summary>What a click in the guild window asks for. <see cref="Name"/>: the member it's about;
/// <see cref="Id"/>: the invite (Accept, Decline), application (Approve, Reject) or
/// <see cref="GuildRoomType"/> (room actions); <see cref="Amount"/>: bronze (Donate).</summary>
public readonly record struct GuildAction(GuildActionKind Kind, string? Name = null, int Id = 0, long Amount = 0);

/// <summary>
/// The guild window (MP7, online only). In a guild: name, tag, treasury, the roster (rank, level,
/// online) and, for the selected member, the rank actions; Leave or Disband; for wards and up the
/// applications switch, for officers the applications waiting. Without one: the pending invites
/// with Join/Decline, and how to found or apply to a guild. The realm decides everything.
/// </summary>
public sealed class GuildOverlay
{
    public const int Width = 620, Height = 470;
    private const int RowH = 20, Pad = 16, ListTop = 64, ListRows = 15;

    private readonly List<(Rectangle Rect, GuildAction Action)> _hits = new();
    private int _scroll;

    public string? Selected { get; private set; }
    /// <summary>Showing the applications instead of the roster (officers).</summary>
    public bool ShowingApplications { get; private set; }
    /// <summary>Showing the guild's house or base.</summary>
    public bool ShowingHall { get; private set; }

    /// <summary>Donation buttons, in bronze: 1, 10 and 100 silver.</summary>
    public static readonly long[] DonationSteps = [1_000, 10_000, 100_000];

    public void Reset() { _scroll = 0; Selected = null; ShowingApplications = false; ShowingHall = false; }
    public void Select(string? name) => Selected = name;
    public void Show(bool applications) { ShowingApplications = applications; ShowingHall = false; _scroll = 0; }
    public void ShowHall() { ShowingHall = true; ShowingApplications = false; _scroll = 0; }
    public void Scroll(int notches, int count) => _scroll = Math.Clamp(_scroll - notches, 0, Math.Max(0, count - ListRows));

    public GuildAction Click(Point at)
    {
        foreach (var (rect, action) in _hits)
            if (rect.Contains(at)) return action;
        return default;
    }

    public static Rectangle Bounds(int sw, int sh) => new((sw - Width) / 2, (sh - Height) / 2, Width, Height);

    public void Draw(SpriteBatch sb, int sw, int sh, GuildInfo info, string me, Point mouse)
    {
        _hits.Clear();
        var r = Bounds(sw, sh);
        Gfx.Rect(sb, r, Theme.PanelDark * 0.97f);
        Gfx.Border(sb, r, Theme.Gold);
        if (info.Guild is { } guild)
        {
            if (ShowingHall) DrawHall(sb, r, guild, mouse);
            else if (ShowingApplications && guild.Applications is { } apps) DrawApplications(sb, r, guild, apps, mouse);
            else DrawGuild(sb, r, guild, me, mouse);
        }
        else DrawInvites(sb, r, info.Invites, mouse);

        var close = new Rectangle(r.Right - Pad - 110, r.Bottom - 40, 110, 28);
        Button(sb, close, L("mono.guild.close"), close.Contains(mouse));
        _hits.Add((close, new GuildAction(GuildActionKind.Close)));
    }

    private void Header(SpriteBatch sb, Rectangle r, GuildState guild, Point mouse)
    {
        var small = Assets.FontSmall;
        Gfx.Text(sb, Assets.FontNormal, Assets.SafeString($"{guild.Name}  <{guild.Tag}>"), new Vector2(r.X + Pad, r.Y + 12), Theme.GoldSoft);
        int online = guild.Members.Count(m => m.Online);
        Gfx.Text(sb, small, Assets.SafeString(LF("mono.guild.summary", L($"mono.guild.rank.{guild.MyRank}"), guild.Members.Count, online)),
                 new Vector2(r.X + Pad, r.Y + 40), Theme.ForegroundDim);
        string treasury = LF("mono.guild.treasury", new Money(guild.Treasury).ToString());
        float tw = small.MeasureString(treasury).X;
        Gfx.Text(sb, small, treasury, new Vector2(r.Right - Pad - tw, r.Y + 16), new Color(220, 185, 60));

        if (guild.MyRank >= GuildRank.Ward)
        {
            var toggle = new Rectangle(r.Right - Pad - 200, r.Y + 36, 200, 22);
            Button(sb, toggle, L(guild.ApplicationsOpen ? "mono.guild.apps_open" : "mono.guild.apps_closed"), toggle.Contains(mouse));
            _hits.Add((toggle, new GuildAction(GuildActionKind.ToggleApplications)));
        }
    }

    private void DrawGuild(SpriteBatch sb, Rectangle r, GuildState guild, string me, Point mouse)
    {
        var small = Assets.FontSmall;
        Header(sb, r, guild, mouse);

        int x = r.X + Pad, top = r.Y + ListTop, w = Width - 2 * Pad;
        Gfx.Rect(sb, x, top + 18, w, 1, Theme.Gold * 0.4f);
        Gfx.Text(sb, small, L("mono.guild.col_name"), new Vector2(x + 4, top), Theme.Gold);
        Gfx.Text(sb, small, L("mono.guild.col_rank"), new Vector2(x + 230, top), Theme.Gold);
        Gfx.Text(sb, small, L("mono.guild.col_level"), new Vector2(x + 350, top), Theme.Gold);

        if (Selected is not null && guild.Members.All(m => !Same(m.Name, Selected))) Selected = null;
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, guild.Members.Count - ListRows));
        for (int row = 0; row < ListRows && _scroll + row < guild.Members.Count; row++)
        {
            var m = guild.Members[_scroll + row];
            var rect = new Rectangle(x, top + 24 + row * RowH, w, RowH - 2);
            if (Same(m.Name, Selected)) Gfx.Rect(sb, rect, Theme.Gold * 0.25f);
            else if (rect.Contains(mouse)) Gfx.Rect(sb, rect, Theme.NavHover);
            var col = m.Online ? Theme.Foreground : Theme.ForegroundDim;
            Gfx.Text(sb, small, Assets.SafeString(m.Name), new Vector2(x + 4, rect.Y + 2), col);
            Gfx.Text(sb, small, L($"mono.guild.rank.{m.Rank}"), new Vector2(x + 230, rect.Y + 2), col);
            Gfx.Text(sb, small, m.Level.ToString(), new Vector2(x + 350, rect.Y + 2), col);
            Gfx.Text(sb, small, m.Online ? L("mono.guild.online") : L("mono.guild.offline"), new Vector2(x + 420, rect.Y + 2),
                     m.Online ? new Color(120, 225, 120) : Theme.ForegroundDim);
            _hits.Add((rect, new GuildAction(GuildActionKind.Select, m.Name)));
        }

        int by = r.Bottom - 76;
        if (Selected is { } name && !Same(name, me))
        {
            int bx = x;
            foreach (var (kind, key) in new[] { (GuildActionKind.Promote, "promote"), (GuildActionKind.Demote, "demote"),
                                                (GuildActionKind.Kick, "kick"), (GuildActionKind.MakeLeader, "make_leader") })
            {
                var b = new Rectangle(bx, by, 120, 26);
                Button(sb, b, L($"mono.guild.{key}"), b.Contains(mouse));
                _hits.Add((b, new GuildAction(kind, name)));
                bx += 126;
            }
        }
        else Gfx.Text(sb, small, L("mono.guild.hint"), new Vector2(x, by + 4), Theme.ForegroundDim);

        bool leader = guild.MyRank == GuildRank.Leader;
        var leave = new Rectangle(x, r.Bottom - 40, 140, 28);
        Button(sb, leave, L(leader ? "mono.guild.disband" : "mono.guild.leave"), leave.Contains(mouse));
        _hits.Add((leave, new GuildAction(leader ? GuildActionKind.Disband : GuildActionKind.Leave)));

        if (guild.Applications is { } apps)
        {
            var show = new Rectangle(x + 150, r.Bottom - 40, 150, 28);
            Button(sb, show, LF("mono.guild.applications", apps.Count), show.Contains(mouse));
            _hits.Add((show, new GuildAction(GuildActionKind.ShowApplications)));
        }
        var hallButton = new Rectangle(x + 310, r.Bottom - 40, 90, 28);
        Button(sb, hallButton, L("mono.guild.hall"), hallButton.Contains(mouse));
        _hits.Add((hallButton, new GuildAction(GuildActionKind.ShowHall)));
    }

    private void DrawHall(SpriteBatch sb, Rectangle r, GuildState guild, Point mouse)
    {
        var small = Assets.FontSmall;
        Header(sb, r, guild, mouse);
        int x = r.X + Pad, top = r.Y + ListTop, w = Width - 2 * Pad;
        bool ward = guild.MyRank >= GuildRank.Ward;

        if (guild.Hall is not { } hall)
        {
            Gfx.Text(sb, small, L("mono.guild.no_hall"), new Vector2(x, top), Theme.Gold);
            Gfx.Text(sb, small, LF("mono.guild.hall_house_info", new Money(Myria.Mono.Lib.Guilds.GuildHallRules.HousePrice).ToString()),
                     new Vector2(x, top + 24), Theme.Foreground);
            Gfx.Text(sb, small, L("mono.guild.hall_base_info"), new Vector2(x, top + 44), Theme.Foreground);
            if (guild.MyRank == GuildRank.Leader)
            {
                var house = new Rectangle(x, top + 76, 200, 28);
                var camp  = new Rectangle(x + 210, top + 76, 200, 28);
                Button(sb, house, L("mono.guild.buy_house"), house.Contains(mouse));
                Button(sb, camp, L("mono.guild.found_base"), camp.Contains(mouse));
                _hits.Add((house, new GuildAction(GuildActionKind.BuyHouse)));
                _hits.Add((camp, new GuildAction(GuildActionKind.FoundBase)));
            }
            else Gfx.Text(sb, small, L("mono.guild.hall_leader_only"), new Vector2(x, top + 80), Theme.ForegroundDim);
        }
        else
        {
            string where = hall.Place is { } place ? LF("mono.guild.hall_at", L($"mono.guild.hall_type.{hall.Type}"), place)
                                                   : L($"mono.guild.hall_type.{hall.Type}");
            Gfx.Text(sb, small, Assets.SafeString(where), new Vector2(x, top), Theme.Gold);
            Gfx.Rect(sb, x, top + 18, w, 1, Theme.Gold * 0.4f);
            for (int i = 0; i < hall.Rooms.Count; i++)
            {
                var room = hall.Rooms[i];
                int y = top + 26 + i * 32;
                var col = room.Built ? Theme.Foreground : Theme.ForegroundDim;
                Gfx.Text(sb, small, L($"mono.guild.room.{room.Room}"), new Vector2(x + 4, y + 6), col);
                if (room.Built)
                {
                    Gfx.Text(sb, small, LF("mono.guild.room_min_rank", L($"mono.guild.rank.{room.MinRank}")), new Vector2(x + 180, y + 6), col);
                    if (ward && room.Room != GuildRoomType.LeaderOffice)
                    {
                        var down = new Rectangle(x + 380, y + 2, 26, 24);
                        var up   = new Rectangle(x + 410, y + 2, 26, 24);
                        Button(sb, down, "-", down.Contains(mouse));
                        Button(sb, up, "+", up.Contains(mouse));
                        _hits.Add((down, new GuildAction(GuildActionKind.RankDown, Id: (int)room.Room)));
                        _hits.Add((up, new GuildAction(GuildActionKind.RankUp, Id: (int)room.Room)));
                    }
                }
                else
                {
                    string cost = hall.Type == GuildPropertyType.House
                        ? new Money(Myria.Mono.Lib.Guilds.GuildHallRules.HouseRoomPrice(room.Room)).ToString()
                        : string.Join(", ", Myria.Mono.Lib.Guilds.GuildHallRules.BaseRoomCost(room.Room)
                                .Select(c => $"{c.Amount} {WorldDataService.GetItemName(c.ItemId)}"));
                    Gfx.Text(sb, small, Assets.SafeString(LF("mono.guild.room_cost", cost)), new Vector2(x + 180, y + 6), col);
                    if (ward)
                    {
                        var build = new Rectangle(x + w - 110, y + 2, 110, 24);
                        Button(sb, build, L("mono.guild.build"), build.Contains(mouse));
                        _hits.Add((build, new GuildAction(GuildActionKind.BuildRoom, Id: (int)room.Room)));
                    }
                }
            }
        }

        // Donations: anyone in the guild.
        int dy = r.Bottom - 76;
        Gfx.Text(sb, small, L("mono.guild.donate"), new Vector2(x, dy + 6), Theme.Gold);
        int dx = x + 90;
        foreach (long step in DonationSteps)
        {
            var b = new Rectangle(dx, dy, 90, 26);
            Button(sb, b, "+" + new Money(step).ToString(), b.Contains(mouse));
            _hits.Add((b, new GuildAction(GuildActionKind.Donate, Amount: step)));
            dx += 96;
        }

        var back = new Rectangle(x, r.Bottom - 40, 140, 28);
        Button(sb, back, L("mono.guild.back_to_roster"), back.Contains(mouse));
        _hits.Add((back, new GuildAction(GuildActionKind.ShowRoster)));
    }

    private void DrawApplications(SpriteBatch sb, Rectangle r, GuildState guild, List<GuildApplicationState> apps, Point mouse)
    {
        var small = Assets.FontSmall;
        Header(sb, r, guild, mouse);
        int x = r.X + Pad, top = r.Y + ListTop, w = Width - 2 * Pad;
        Gfx.Text(sb, small, LF("mono.guild.applications", apps.Count), new Vector2(x, top), Theme.Gold);
        Gfx.Rect(sb, x, top + 18, w, 1, Theme.Gold * 0.4f);
        if (apps.Count == 0)
            Gfx.Text(sb, small, L("mono.guild.no_applications"), new Vector2(x + 4, top + 26), Theme.ForegroundDim);

        const int rowH = 40, rows = 8;
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, apps.Count - rows));
        for (int i = 0; i < rows && _scroll + i < apps.Count; i++)
        {
            var app = apps[_scroll + i];
            int y = top + 24 + i * rowH;
            Gfx.Text(sb, small, Assets.SafeString(LF("mono.guild.applicant", app.Name, app.Level)), new Vector2(x + 4, y + 2), Theme.Foreground);
            if (app.Message is { } msg)
                Gfx.Text(sb, small, Assets.SafeString(Clip(msg, 64)), new Vector2(x + 4, y + 18), Theme.ForegroundDim);
            var approve = new Rectangle(x + w - 216, y + 4, 104, 26);
            var reject  = new Rectangle(x + w - 106, y + 4, 104, 26);
            Button(sb, approve, L("mono.guild.approve"), approve.Contains(mouse));
            Button(sb, reject, L("mono.guild.reject"), reject.Contains(mouse));
            _hits.Add((approve, new GuildAction(GuildActionKind.Approve, Id: app.Id)));
            _hits.Add((reject, new GuildAction(GuildActionKind.Reject, Id: app.Id)));
        }

        var back = new Rectangle(x, r.Bottom - 40, 140, 28);
        Button(sb, back, L("mono.guild.back_to_roster"), back.Contains(mouse));
        _hits.Add((back, new GuildAction(GuildActionKind.ShowRoster)));
    }

    private void DrawInvites(SpriteBatch sb, Rectangle r, List<GuildInviteState> invites, Point mouse)
    {
        var small = Assets.FontSmall;
        Gfx.Text(sb, Assets.FontNormal, L("mono.guild.title_none"), new Vector2(r.X + Pad, r.Y + 12), Theme.GoldSoft);
        Gfx.Text(sb, small, L("mono.guild.how_to_found"), new Vector2(r.X + Pad, r.Y + 40), Theme.ForegroundDim);

        int x = r.X + Pad, top = r.Y + ListTop + 10, w = Width - 2 * Pad;
        Gfx.Text(sb, small, L("mono.guild.invites"), new Vector2(x, top), Theme.Gold);
        Gfx.Rect(sb, x, top + 18, w, 1, Theme.Gold * 0.4f);
        if (invites.Count == 0)
            Gfx.Text(sb, small, L("mono.guild.no_invites"), new Vector2(x + 4, top + 26), Theme.ForegroundDim);
        for (int i = 0; i < invites.Count && i < ListRows; i++)
        {
            var inv = invites[i];
            int y = top + 24 + i * 30;
            string line = LF("mono.guild.invite_line", inv.GuildName, inv.Tag, inv.Inviter) + (inv.AsRookie ? " " + L("mono.guild.as_rookie") : "");
            Gfx.Text(sb, small, Assets.SafeString(line), new Vector2(x + 4, y + 6), Theme.Foreground);
            var accept  = new Rectangle(x + w - 216, y, 104, 26);
            var decline = new Rectangle(x + w - 106, y, 104, 26);
            Button(sb, accept, L("mono.guild.accept"), accept.Contains(mouse));
            Button(sb, decline, L("mono.guild.decline"), decline.Contains(mouse));
            _hits.Add((accept, new GuildAction(GuildActionKind.Accept, Id: inv.Id)));
            _hits.Add((decline, new GuildAction(GuildActionKind.Decline, Id: inv.Id)));
        }
        Gfx.Text(sb, small, L("mono.guild.how_to_apply"), new Vector2(x, r.Bottom - 70), Theme.ForegroundDim);
    }

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static void Button(SpriteBatch sb, Rectangle r, string label, bool hover)
    {
        Gfx.Rect(sb, r, hover ? Theme.NavHover : Theme.PanelDark);
        Gfx.Border(sb, r, Theme.Gold * (hover ? 0.9f : 0.5f));
        Gfx.TextCentered(sb, Assets.FontSmall, Assets.SafeString(label), r, Theme.Foreground);
    }

    private static string L(string key) => WorldDataService.Localize(key);
    private static string LF(string key, params object[] args) => WorldDataService.LocalizeFormat(key, args);
}
