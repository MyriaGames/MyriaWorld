using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.Items;
using Myria.Mono.Lib.Net;
using Myria.Mono.Services;

namespace Myria.Mono.UI;

public enum ShopActionKind
{
    None,
    // Own shop
    Deposit, DepositAll, Select, Withdraw, WithdrawAll, AddPrice, OffSale, CloseShop,
    // Someone else's
    Buy, MoreQty, LessQty,
    // Both
    Done,
}

/// <summary>What a click in the shop window asks for. <see cref="Index"/>: the inventory slot
/// (Deposit), or the stock line's index (everything about a line); <see cref="Amount"/>: bronze
/// (AddPrice).</summary>
public readonly record struct ShopAction(ShopActionKind Kind, int Index = -1, long Amount = 0);

/// <summary>
/// The player shop window (MP6, online only). Two modes: the own shop (stock with prices, the bags
/// to stock it from, price buttons, close) and someone else's (what's for sale, an amount, Buy). It
/// draws the realm's <see cref="ShopState"/>/<see cref="ShopView"/> and turns clicks into
/// <see cref="ShopAction"/>s; the realm decides everything.
/// </summary>
public sealed class ShopOverlay
{
    public const int Width = 780, Height = 470;
    private const int RowH = 20, Pad = 16, ListTop = 64, ListRows = 14, StockW = 470, BagW = 260;

    private readonly List<(Rectangle Rect, ShopAction Action)> _hits = new();
    private int _bagScroll, _stockScroll;

    /// <summary>The selected stock line's index (the realm's), or -1.</summary>
    public int Selected { get; private set; } = -1;
    /// <summary>How many to buy of the selected listing.</summary>
    public int Quantity { get; private set; } = 1;

    public void Reset()
    {
        _bagScroll = _stockScroll = 0;
        Selected = -1;
        Quantity = 1;
    }

    public void Select(int index)
    {
        if (index != Selected) Quantity = 1;
        Selected = index;
    }

    public void ChangeQuantity(int by, int max) => Quantity = Math.Clamp(Quantity + by, 1, Math.Max(1, max));

    /// <summary>Mouse wheel: the bags when over their column, else the stock.</summary>
    public void Scroll(int notches, Point at, int sw, int sh, int bagCount, int stockCount)
    {
        var r = Bounds(sw, sh);
        if (at.X >= r.X + Pad + StockW + 14)
            _bagScroll = Math.Clamp(_bagScroll - notches, 0, Math.Max(0, bagCount - ListRows));
        else
            _stockScroll = Math.Clamp(_stockScroll - notches, 0, Math.Max(0, stockCount - ListRows));
    }

    public ShopAction Click(Point at, bool right)
    {
        foreach (var (rect, action) in _hits)
            if (rect.Contains(at))
                return right && action.Kind == ShopActionKind.Deposit ? action with { Kind = ShopActionKind.DepositAll } : action;
        return default;
    }

    public static Rectangle Bounds(int sw, int sh) => new((sw - Width) / 2, (sh - Height) / 2, Width, Height);

    // ── Own shop ──────────────────────────────────────────────────────────────

    public void DrawOwn(SpriteBatch sb, int sw, int sh, ShopState shop, IReadOnlyList<Item> bags, Point mouse)
    {
        _hits.Clear();
        var r = Bounds(sw, sh);
        var small = Assets.FontSmall;
        Frame(sb, r, L("mono.shop.title_own"));

        string status = !shop.Open ? L("mono.shop.status_hidden")
                      : shop.Remote ? L("mono.shop.status_remote") : L("mono.shop.status_open");
        Gfx.Text(sb, small, status, new Vector2(r.X + Pad, r.Y + 40), shop.Open ? new Color(120, 225, 120) : Theme.Error);

        int c1 = r.X + Pad, c2 = c1 + StockW + 14, top = r.Y + ListTop;
        if (shop.Stock.All(l => l.Index != Selected)) Selected = -1;

        // Stock (click a line to select it)
        Header(sb, c1, top, StockW, LF("mono.shop.stock", shop.Stock.Count, Myria.Mono.Lib.Trading.ShopRules.MaxLines));
        _stockScroll = Math.Clamp(_stockScroll, 0, Math.Max(0, shop.Stock.Count - ListRows));
        for (int row = 0; row < ListRows && _stockScroll + row < shop.Stock.Count; row++)
        {
            var line = shop.Stock[_stockScroll + row];
            var rect = new Rectangle(c1, top + 24 + row * RowH, StockW, RowH - 2);
            string price = line.Price is long p ? new Money(p).ToString() : L("mono.shop.not_for_sale");
            Row(sb, rect, LineText(line), price, rect.Contains(mouse), line.Index == Selected);
            _hits.Add((rect, new ShopAction(ShopActionKind.Select, line.Index)));
        }

        // Bags (click: one, right-click: the whole stack)
        Header(sb, c2, top, BagW, L("mono.trade.bags"));
        _bagScroll = Math.Clamp(_bagScroll, 0, Math.Max(0, bags.Count - ListRows));
        for (int row = 0; row < ListRows && _bagScroll + row < bags.Count; row++)
        {
            int idx = _bagScroll + row;
            var item = bags[idx];
            var rect = new Rectangle(c2, top + 24 + row * RowH, BagW, RowH - 2);
            string upgrade = item is EquipmentItem { UpgradeLevel: > 0 } e ? $" +{e.UpgradeLevel}" : "";
            string count = item.StackSize > 1 ? $" x{item.StackSize}" : "";
            Row(sb, rect, WorldDataService.GetItemName(item) + upgrade + count, null, rect.Contains(mouse), false);
            _hits.Add((rect, new ShopAction(ShopActionKind.Deposit, idx)));
        }

        int by = r.Bottom - 74;
        if (shop.Stock.FirstOrDefault(l => l.Index == Selected) is { } sel)
        {
            int bx = c1;
            foreach (long step in TradeOverlay.GoldSteps)
            {
                var b = new Rectangle(bx, by, 70, 26);
                Button(sb, b, "+" + new Money(step).ToString(), b.Contains(mouse));
                _hits.Add((b, new ShopAction(ShopActionKind.AddPrice, sel.Index, step)));
                bx += 76;
            }
            var off = new Rectangle(bx, by, 90, 26);
            Button(sb, off, L("mono.shop.off_sale"), off.Contains(mouse));
            _hits.Add((off, new ShopAction(ShopActionKind.OffSale, sel.Index)));

            var one = new Rectangle(c2, by, 125, 26);
            var all = new Rectangle(c2 + 131, by, 125, 26);
            Button(sb, one, L("mono.shop.take_one"), one.Contains(mouse));
            Button(sb, all, L("mono.shop.take_all"), all.Contains(mouse));
            _hits.Add((one, new ShopAction(ShopActionKind.Withdraw, sel.Index)));
            _hits.Add((all, new ShopAction(ShopActionKind.WithdrawAll, sel.Index)));
        }
        else Gfx.Text(sb, small, L("mono.shop.hint_own"), new Vector2(c1, by + 4), Theme.ForegroundDim);

        var close = new Rectangle(r.Right - Pad - 260, r.Bottom - 40, 125, 28);
        var done  = new Rectangle(r.Right - Pad - 125, r.Bottom - 40, 125, 28);
        Button(sb, close, L("mono.shop.close_shop"), close.Contains(mouse));
        Button(sb, done, L("mono.shop.done"), done.Contains(mouse));
        _hits.Add((close, new ShopAction(ShopActionKind.CloseShop)));
        _hits.Add((done, new ShopAction(ShopActionKind.Done)));
        Gfx.Text(sb, small, L("mono.shop.seal_hint"), new Vector2(c1, r.Bottom - 34), Theme.ForegroundDim);
    }

    // ── Someone else's ────────────────────────────────────────────────────────

    public void DrawBrowse(SpriteBatch sb, int sw, int sh, ShopView view, long purse, Point mouse)
    {
        _hits.Clear();
        var r = Bounds(sw, sh);
        var small = Assets.FontSmall;
        Frame(sb, r, Assets.SafeString(LF("mono.shop.title_of", view.Owner)));
        Gfx.Text(sb, small, LF("mono.trade.gold", new Money(purse).ToString()), new Vector2(r.X + Pad, r.Y + 40), new Color(220, 185, 60));

        int c1 = r.X + Pad, top = r.Y + ListTop, w = Width - 2 * Pad;
        if (view.Listings.All(l => l.Index != Selected)) { Selected = -1; Quantity = 1; }

        Header(sb, c1, top, w, L("mono.shop.for_sale"));
        if (view.Listings.Count == 0)
            Gfx.Text(sb, small, L("mono.shop.nothing_for_sale"), new Vector2(c1 + 4, top + 26), Theme.ForegroundDim);
        _stockScroll = Math.Clamp(_stockScroll, 0, Math.Max(0, view.Listings.Count - ListRows));
        for (int row = 0; row < ListRows && _stockScroll + row < view.Listings.Count; row++)
        {
            var line = view.Listings[_stockScroll + row];
            var rect = new Rectangle(c1, top + 24 + row * RowH, w, RowH - 2);
            Row(sb, rect, LineText(line), LF("mono.shop.each", new Money(line.Price ?? 0).ToString()),
                rect.Contains(mouse), line.Index == Selected);
            _hits.Add((rect, new ShopAction(ShopActionKind.Select, line.Index)));
        }

        int by = r.Bottom - 40;
        if (view.Listings.FirstOrDefault(l => l.Index == Selected) is { } sel)
        {
            var less = new Rectangle(c1, by, 28, 28);
            var more = new Rectangle(c1 + 100, by, 28, 28);
            Button(sb, less, "-", less.Contains(mouse));
            Button(sb, more, "+", more.Contains(mouse));
            Gfx.TextCentered(sb, Assets.FontNormal, Quantity.ToString(), new Rectangle(c1 + 28, by, 72, 28), Theme.Foreground);
            _hits.Add((less, new ShopAction(ShopActionKind.LessQty, sel.Index)));
            _hits.Add((more, new ShopAction(ShopActionKind.MoreQty, sel.Index)));

            long total = (sel.Price ?? 0) * Quantity;
            Gfx.Text(sb, small, LF("mono.shop.total", new Money(total).ToString()), new Vector2(c1 + 140, by + 6),
                     total <= purse ? Theme.Foreground : Theme.Error);

            var buy = new Rectangle(r.Right - Pad - 260, by, 125, 28);
            Button(sb, buy, L("mono.shop.buy"), buy.Contains(mouse));
            _hits.Add((buy, new ShopAction(ShopActionKind.Buy, sel.Index)));
        }
        else Gfx.Text(sb, small, L("mono.shop.hint_browse"), new Vector2(c1, by + 6), Theme.ForegroundDim);

        var done = new Rectangle(r.Right - Pad - 125, by, 125, 28);
        Button(sb, done, L("mono.shop.done"), done.Contains(mouse));
        _hits.Add((done, new ShopAction(ShopActionKind.Done)));
    }

    // ── Drawing helpers ───────────────────────────────────────────────────────

    private static string LineText(ShopLineState l)
    {
        string upgrade = l.UpgradeLevel > 0 ? $" +{l.UpgradeLevel}" : "";
        string count = l.Quantity > 1 ? $" x{l.Quantity}" : "";
        return WorldDataService.GetItemName(l.Name) + upgrade + count;
    }

    private static void Frame(SpriteBatch sb, Rectangle r, string title)
    {
        Gfx.Rect(sb, r, Theme.PanelDark * 0.97f);
        Gfx.Border(sb, r, Theme.Gold);
        Gfx.Text(sb, Assets.FontNormal, title, new Vector2(r.X + Pad, r.Y + 12), Theme.GoldSoft);
    }

    private static void Header(SpriteBatch sb, int x, int y, int w, string text)
    {
        Gfx.Text(sb, Assets.FontSmall, Assets.SafeString(text), new Vector2(x, y), Theme.Gold);
        Gfx.Rect(sb, x, y + 18, w, 1, Theme.Gold * 0.4f);
    }

    private static void Row(SpriteBatch sb, Rectangle r, string text, string? right, bool hover, bool selected)
    {
        if (selected) Gfx.Rect(sb, r, Theme.Gold * 0.25f);
        else if (hover) Gfx.Rect(sb, r, Theme.NavHover);
        Gfx.Text(sb, Assets.FontSmall, Assets.SafeString(text), new Vector2(r.X + 4, r.Y + 2), Theme.Foreground);
        if (right is null) return;
        string safe = Assets.SafeString(right);
        float w = Assets.FontSmall.MeasureString(safe).X;
        Gfx.Text(sb, Assets.FontSmall, safe, new Vector2(r.Right - 6 - w, r.Y + 2), new Color(220, 185, 60));
    }

    private static void Button(SpriteBatch sb, Rectangle r, string label, bool hover)
    {
        Gfx.Rect(sb, r, hover ? Theme.NavHover : Theme.PanelDark);
        Gfx.Border(sb, r, Theme.Gold * (hover ? 0.9f : 0.5f));
        Gfx.TextCentered(sb, Assets.FontSmall, Assets.SafeString(label), r, Theme.Foreground);
    }

    private static string L(string key) => WorldDataService.Localize(key);
    private static string LF(string key, params object[] args) => WorldDataService.LocalizeFormat(key, args);
}
