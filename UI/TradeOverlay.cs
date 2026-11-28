using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.Items;
using Myria.Mono.Lib.Net;
using Myria.Mono.Services;

namespace Myria.Mono.UI;

public enum TradeActionKind { None, Offer, OfferAll, Take, AddGold, ClearGold, Ready, Cancel }

/// <summary>What a click in the trade window asks for. <see cref="Index"/>: the inventory slot
/// (Offer, OfferAll) or the line of the own offer (Take); <see cref="Amount"/>: bronze (AddGold).</summary>
public readonly record struct TradeAction(TradeActionKind Kind, int Index = -1, long Amount = 0);

/// <summary>
/// The trade window (MP5, online only): the own offer, the partner's offer, the own bags, gold
/// buttons, Ready and Cancel. It draws the realm's <see cref="TradeState"/> and turns clicks into
/// <see cref="TradeAction"/>s; the realm decides everything (any change clears both ready marks).
/// </summary>
public sealed class TradeOverlay
{
    public const int Width = 780, Height = 470;
    private const int RowH = 20, ColW = 236, Pad = 16, ListTop = 64, ListRows = 14;

    /// <summary>Gold buttons, in bronze: 10 bronze, 1, 10 and 100 silver.</summary>
    public static readonly long[] GoldSteps = [10, 1_000, 10_000, 100_000];

    private readonly List<(Rectangle Rect, TradeAction Action)> _hits = new();
    private int _bagScroll;

    public void Reset() => _bagScroll = 0;

    /// <summary>Mouse wheel over the window scrolls the bags.</summary>
    public void Scroll(int notches, int bagCount)
        => _bagScroll = Math.Clamp(_bagScroll - notches, 0, Math.Max(0, bagCount - ListRows));

    public TradeAction Click(Point at, bool right)
    {
        foreach (var (rect, action) in _hits)
            if (rect.Contains(at))
                return right && action.Kind == TradeActionKind.Offer ? action with { Kind = TradeActionKind.OfferAll } : action;
        return default;
    }

    public static Rectangle Bounds(int sw, int sh) => new((sw - Width) / 2, (sh - Height) / 2, Width, Height);

    public void Draw(SpriteBatch sb, int sw, int sh, TradeState t, IReadOnlyList<Item> bags, Point mouse)
    {
        _hits.Clear();
        var r = Bounds(sw, sh);
        var small = Assets.FontSmall;
        Gfx.Rect(sb, r, Theme.PanelDark * 0.97f);
        Gfx.Border(sb, r, Theme.Gold);
        Gfx.Text(sb, Assets.FontNormal, Assets.SafeString(LF("mono.trade.title", t.Partner)), new Vector2(r.X + Pad, r.Y + 12), Theme.GoldSoft);

        int c1 = r.X + Pad, c2 = c1 + ColW + 14, c3 = c2 + ColW + 14;
        int top = r.Y + ListTop;

        // Own offer (click a line to take it back)
        Header(sb, c1, top, L("mono.trade.mine"), t.ImReady);
        for (int i = 0; i < t.Mine.Count; i++)
        {
            var row = new Rectangle(c1, top + 24 + i * RowH, ColW, RowH - 2);
            Row(sb, row, LineText(t.Mine[i]), row.Contains(mouse));
            _hits.Add((row, new TradeAction(TradeActionKind.Take, i)));
        }
        Gold(sb, c1, top + 24 + ListRows * RowH - 30, t.MyGold);

        // Partner's offer
        Header(sb, c2, top, Assets.SafeString(LF("mono.trade.theirs", t.Partner)), t.TheyAreReady);
        for (int i = 0; i < t.Theirs.Count; i++)
            Row(sb, new Rectangle(c2, top + 24 + i * RowH, ColW, RowH - 2), LineText(t.Theirs[i]), false);
        Gold(sb, c2, top + 24 + ListRows * RowH - 30, t.TheirGold);

        // Own bags (click: one, right-click: the whole stack)
        Header(sb, c3, top, L("mono.trade.bags"), false);
        for (int row = 0; row < ListRows && _bagScroll + row < bags.Count; row++)
        {
            int idx = _bagScroll + row;
            var item = bags[idx];
            var rect = new Rectangle(c3, top + 24 + row * RowH, ColW, RowH - 2);
            string upgrade = item is EquipmentItem { UpgradeLevel: > 0 } e ? $" +{e.UpgradeLevel}" : "";
            string count = item.StackSize > 1 ? $" x{item.StackSize}" : "";
            Row(sb, rect, WorldDataService.GetItemName(item) + upgrade + count, rect.Contains(mouse));
            _hits.Add((rect, new TradeAction(TradeActionKind.Offer, idx)));
        }

        // Gold buttons, Ready, Cancel
        int by = r.Bottom - 74;
        Gfx.Text(sb, small, L("mono.trade.hint"), new Vector2(c1, by - 22), Theme.ForegroundDim);
        int bx = c1;
        foreach (long step in GoldSteps)
        {
            var b = new Rectangle(bx, by, 86, 26);
            Button(sb, b, "+" + new Money(step).ToString(), b.Contains(mouse));
            _hits.Add((b, new TradeAction(TradeActionKind.AddGold, Amount: step)));
            bx += 92;
        }
        var clear = new Rectangle(bx, by, 86, 26);
        Button(sb, clear, L("mono.trade.clear_gold"), clear.Contains(mouse));
        _hits.Add((clear, new TradeAction(TradeActionKind.ClearGold)));

        var ready  = new Rectangle(r.Right - Pad - 260, r.Bottom - 40, 125, 28);
        var cancel = new Rectangle(r.Right - Pad - 125, r.Bottom - 40, 125, 28);
        Button(sb, ready, t.ImReady ? L("mono.trade.ready_done") : L("mono.trade.ready"), ready.Contains(mouse) && !t.ImReady);
        Button(sb, cancel, L("mono.trade.cancel"), cancel.Contains(mouse));
        if (!t.ImReady) _hits.Add((ready, new TradeAction(TradeActionKind.Ready)));
        _hits.Add((cancel, new TradeAction(TradeActionKind.Cancel)));

        string status = t.ImReady && !t.TheyAreReady ? LF("mono.trade.waiting", t.Partner)
                      : t.TheyAreReady && !t.ImReady ? LF("mono.trade.they_ready", t.Partner) : "";
        if (status.Length > 0)
            Gfx.Text(sb, small, Assets.SafeString(status), new Vector2(c1, r.Bottom - 34), new Color(120, 225, 120));
    }

    private static string LineText(TradeLineState l)
    {
        string upgrade = l.UpgradeLevel > 0 ? $" +{l.UpgradeLevel}" : "";
        string count = l.Quantity > 1 ? $" x{l.Quantity}" : "";
        return WorldDataService.GetItemName(l.Name) + upgrade + count;
    }

    private static void Header(SpriteBatch sb, int x, int y, string text, bool ready)
    {
        Gfx.Text(sb, Assets.FontSmall, text, new Vector2(x, y), Theme.Gold);
        if (ready) Gfx.Text(sb, Assets.FontSmall, L("mono.trade.ready_mark"), new Vector2(x + ColW - 60, y), new Color(120, 225, 120));
        Gfx.Rect(sb, x, y + 18, ColW, 1, Theme.Gold * 0.4f);
    }

    private static void Row(SpriteBatch sb, Rectangle r, string text, bool hover)
    {
        if (hover) Gfx.Rect(sb, r, Theme.NavHover);
        Gfx.Text(sb, Assets.FontSmall, Assets.SafeString(text), new Vector2(r.X + 4, r.Y + 2), Theme.Foreground);
    }

    private static void Gold(SpriteBatch sb, int x, int y, long bronze)
        => Gfx.Text(sb, Assets.FontSmall, LF("mono.trade.gold", new Money(bronze).ToString()), new Vector2(x, y), new Color(220, 185, 60));

    private static void Button(SpriteBatch sb, Rectangle r, string label, bool hover)
    {
        Gfx.Rect(sb, r, hover ? Theme.NavHover : Theme.PanelDark);
        Gfx.Border(sb, r, Theme.Gold * (hover ? 0.9f : 0.5f));
        Gfx.TextCentered(sb, Assets.FontSmall, Assets.SafeString(label), r, Theme.Foreground);
    }

    private static string L(string key) => WorldDataService.Localize(key);
    private static string LF(string key, params object[] args) => WorldDataService.LocalizeFormat(key, args);
}
