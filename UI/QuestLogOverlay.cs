using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.NPCs;
using Myria.Lib.Core.Services;
using Myria.Lib.Core.Services.Manager;
using Myria.Lib.Core.Systems.Enums;
using Myria.Mono.Services;

namespace Myria.Mono.UI;

/// <summary>
/// The quest window (FG10/FG11, Wpf's quest list): Active / Available / Completed tabs, a detail
/// pane with objectives and rewards. Active quests: Track (the one the HUD shows), Abandon, and
/// Return for a repeatable quest finished before. Available quests (Lib's
/// <see cref="QuestManager.GetAvailableForCharacter"/>): who to speak to, or Accept for a
/// repeatable quest finished before (Wpf's rule, <c>CharacterActions.RepeatsFromTheQuestList</c>).
/// Owns no game rules: Abandon, Accept and Return are raised as events and the screen runs them
/// through the game actions (the realm online).
/// </summary>
public sealed class QuestLogOverlay
{
    public bool IsOpen { get; private set; }

    /// <summary>Raised when the player picks an active quest to show in the HUD tracker.</summary>
    public event Action<Quest>? Tracked;
    /// <summary>Raised when the player confirms abandoning an active quest (not yet removed).</summary>
    public event Action<Quest>? Abandoned;
    /// <summary>Raised for Accept on the Available tab (a repeatable quest finished before).</summary>
    public event Action<Quest>? Accepted;
    /// <summary>Raised for Return on the Active tab (a finished repeatable quest).</summary>
    public event Action<Quest>? Returned;

    private const int TabActive = 0, TabAvailable = 1, TabCompleted = 2;

    private Character? _player;
    private int   _tab;
    private List<Quest> _available = new();
    private int   _scroll;
    private int   _selectedIdx = -1;
    private string? _trackedId;   // by id: online the realm refills the quest list with new objects
    private Quest? _confirmAbandon;

    private const int PanelW  = 720;
    private const int PanelH  = 480;
    private const int ListW   = 230;
    private const int PadX    = 14;
    private const int EntryH  = 36;
    private const int TitleH  = 84;
    private const int FooterH = 32;
    private const int BtnH    = 32;

    private static string L(string key) => WorldDataService.Localize(key);
    private static string LF(string key, params object[] args) => WorldDataService.LocalizeFormat(key, args);

    private bool _showCompleted => _tab == TabCompleted;

    private IReadOnlyList<Quest> CurrentList
        => _player == null ? Array.Empty<Quest>()
         : _tab switch { TabCompleted => _player.CompletedQuests, TabAvailable => _available, _ => _player.ActiveQuests };

    /// <summary>Quests this character could take now, minus those already active, main first.</summary>
    public static List<Quest> AvailableFor(Character c) =>
        QuestManager.GetAvailableForCharacter(c)
            .Where(q => !q.IsDynamic && c.ActiveQuests.All(a => a.Id != q.Id))
            .OrderBy(q => q.Category).ThenBy(q => q.RequiredLevel).ToList();

    /// <summary>Wpf's quest list rule (same as <c>CharacterActions.RepeatsFromTheQuestList</c>).</summary>
    public static bool RepeatsFromHere(Character c, Quest q) =>
        q.IsRepeatable && c.RepeatableQuestRecords.TryGetValue(q.Id, out var rec) && rec.TimesCompleted >= 1;

    /// <summary>The quests changed (one accepted, returned or abandoned): rebuild the lists.</summary>
    public void Refresh()
    {
        if (_player == null) return;
        _available = AvailableFor(_player);
        _selectedIdx = Math.Min(_selectedIdx, CurrentList.Count - 1);
    }

    public void Open(Character player, Quest? tracked)
    {
        _player        = player;
        _trackedId    = tracked?.Id;
        _tab           = TabActive;
        _available     = AvailableFor(player);
        _scroll        = 0;
        _confirmAbandon = null;
        _selectedIdx   = player.ActiveQuests.Count > 0 ? 0 : -1;
        IsOpen         = true;
    }

    public void Close() { IsOpen = false; _confirmAbandon = null; }

    /// <summary>Keeps the selection inside the list after a quest left it.</summary>
    public void QuestRemoved()
    {
        Refresh();
    }

    /// <summary>Dismisses the abandon confirmation if one is showing. Returns true if it did, so
    /// the caller knows Escape was consumed and shouldn't also close the whole journal.</summary>
    public bool CancelSubState()
    {
        if (_confirmAbandon == null) return false;
        _confirmAbandon = null;
        return true;
    }

    // ── Layout ───────────────────────────────────────────────────────────────

    private static (int px, int py) Origin()
    {
        var vp = Myria.Mono.Screens.ScreenManager.Instance.GraphicsDevice.Viewport;
        return ((vp.Width - PanelW) / 2, (vp.Height - PanelH) / 2);
    }

    private static Rectangle TabRect(int px, int py, int tab)
        => new(px + PadX + tab * 130, py + 46, 124, 28);

    private static Rectangle TrackRect(int px, int py)
        => new(px + PanelW - PadX - 2 * 130 - 8, py + PanelH - FooterH - BtnH - 8, 130, BtnH);

    private static Rectangle ReturnRect(int px, int py)
        => new(px + ListW + 10, py + PanelH - FooterH - BtnH - 8, 130, BtnH);

    private bool CanReturnHere(Quest q) => _player != null && q.Status == QuestStatus.Completed && RepeatsFromHere(_player, q);

    private static Rectangle AbandonRect(int px, int py)
        => new(px + PanelW - PadX - 130, py + PanelH - FooterH - BtnH - 8, 130, BtnH);

    private static Rectangle ConfirmBox(int px, int py)
        => new(px + (PanelW - 420) / 2, py + (PanelH - 130) / 2, 420, 130);

    private static Rectangle ConfirmYes(Rectangle b) => new(b.X + 30, b.Bottom - 50, 160, 36);
    private static Rectangle ConfirmNo(Rectangle b)  => new(b.Right - 190, b.Bottom - 50, 160, 36);

    private int MaxVisible => (PanelH - TitleH - FooterH) / EntryH;

    // ── Update ───────────────────────────────────────────────────────────────

    public void Update(MouseState ms, MouseState prevMs)
    {
        if (!IsOpen || _player == null) return;
        var (px, py) = Origin();
        bool clicked = ms.LeftButton == ButtonState.Released && prevMs.LeftButton == ButtonState.Pressed;
        var pos = ms.Position;

        if (_confirmAbandon != null)
        {
            if (!clicked) return;
            var box = ConfirmBox(px, py);
            if (ConfirmYes(box).Contains(pos))
            {
                var q = _confirmAbandon;
                _confirmAbandon = null;
                Abandoned?.Invoke(q);
            }
            else if (ConfirmNo(box).Contains(pos)) _confirmAbandon = null;
            return;
        }

        var list = CurrentList;
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, list.Count - MaxVisible));

        int wheel = ms.ScrollWheelValue - prevMs.ScrollWheelValue;
        if (wheel != 0) _scroll = Math.Clamp(_scroll - wheel / 120, 0, Math.Max(0, list.Count - MaxVisible));

        if (!clicked) return;

        for (int tab = 0; tab < 3; tab++)
        {
            if (!TabRect(px, py, tab).Contains(pos) || _tab == tab) continue;
            _tab = tab;
            if (tab == TabAvailable) _available = AvailableFor(_player);
            _scroll = 0;
            _selectedIdx = CurrentList.Count > 0 ? 0 : -1;
            return;
        }

        for (int i = 0; i < Math.Min(list.Count, MaxVisible); i++)
        {
            var row = new Rectangle(px + 2, py + TitleH + i * EntryH, ListW - 4, EntryH - 2);
            if (row.Contains(pos)) { _selectedIdx = i + _scroll; return; }
        }

        if (_tab == TabActive && _selectedIdx >= 0 && _selectedIdx < _player.ActiveQuests.Count)
        {
            var q = _player.ActiveQuests[_selectedIdx];
            if (CanReturnHere(q) && ReturnRect(px, py).Contains(pos)) Returned?.Invoke(q);
            else if (TrackRect(px, py).Contains(pos)) { _trackedId = q.Id; Tracked?.Invoke(q); }
            else if (AbandonRect(px, py).Contains(pos)) _confirmAbandon = q;
        }
        else if (_tab == TabAvailable && _selectedIdx >= 0 && _selectedIdx < _available.Count)
        {
            var q = _available[_selectedIdx];
            if (RepeatsFromHere(_player, q) && AbandonRect(px, py).Contains(pos)) Accepted?.Invoke(q);
        }
    }

    // ── Draw ─────────────────────────────────────────────────────────────────

    public void Draw(SpriteBatch sb, string toggleKeyLabel)
    {
        if (!IsOpen || _player == null) return;
        var vp = Myria.Mono.Screens.ScreenManager.Instance.GraphicsDevice.Viewport;
        var (px, py) = Origin();
        var hover = Mouse.GetState().Position;

        Gfx.Rect(sb, 0, 0, vp.Width, vp.Height, new Color(0, 0, 0, 170));
        Gfx.Rect(sb, px, py, PanelW, PanelH, Theme.PanelBg);
        Gfx.Border(sb, new Rectangle(px, py, PanelW, PanelH), Theme.Gold * 0.85f, 2);

        Gfx.Text(sb, Assets.FontMedium, L("mono.qlog.title"), new Vector2(px + PadX, py + 10), Theme.GoldSoft);
        string countStr = LF("mono.qlog.counts3", _player.ActiveQuests.Count, _available.Count, _player.CompletedQuests.Count);
        var cSz = Assets.FontSmall.MeasureString(countStr);
        Gfx.Text(sb, Assets.FontSmall, countStr, new Vector2(px + PanelW - cSz.X - PadX, py + 16), Theme.ForegroundDim);

        for (int tab = 0; tab < 3; tab++)
        {
            var r   = TabRect(px, py, tab);
            bool on = _tab == tab;
            Gfx.Rect(sb, r, on ? Theme.BlueActive : (r.Contains(hover) ? Theme.NavHover : Theme.PanelDark));
            Gfx.Border(sb, r, Theme.Gold * (on ? 0.9f : 0.35f));
            Gfx.TextCentered(sb, Assets.FontSmall, L(tab switch { TabCompleted => "mono.qlog.tab_completed", TabAvailable => "mono.qlog.tab_available", _ => "mono.qlog.tab_active" }), r,
                on ? Theme.GoldSoft : Theme.ForegroundDim);
        }
        Gfx.Rect(sb, px + PadX, py + TitleH - 6, PanelW - PadX * 2, 1, Theme.Gold * 0.35f);

        int listH   = PanelH - TitleH - FooterH;
        int detailX = px + ListW + 10;
        int detailW = PanelW - ListW - 10 - PadX;
        Gfx.Rect(sb, px + ListW + 2, py + TitleH, 1, listH, Theme.Gold * 0.2f);

        DrawList(sb, px, py + TitleH, listH);
        DrawDetail(sb, px, py, detailX, py + TitleH, detailW, hover);

        Gfx.Rect(sb, px + PadX, py + PanelH - FooterH, PanelW - PadX * 2, 1, Theme.Gold * 0.2f);
        string hint = LF("mono.qlog.footer_hint", toggleKeyLabel);
        var hSz = Assets.FontSmall.MeasureString(hint);
        Gfx.Text(sb, Assets.FontSmall, hint, new Vector2(px + (PanelW - hSz.X) / 2f, py + PanelH - FooterH + 8), Theme.ForegroundDim);

        if (_confirmAbandon != null) DrawConfirm(sb, px, py, hover);
    }

    private void DrawList(SpriteBatch sb, int px, int py, int listH)
    {
        var list = CurrentList;
        if (list.Count == 0)
        {
            Gfx.Text(sb, Assets.FontSmall, L(_tab switch { TabCompleted => "mono.qlog.empty_completed", TabAvailable => "mono.qlog.empty_available", _ => "mono.qlog.empty_active" }),
                new Vector2(px + 10, py + 12), Theme.ForegroundDim);
            return;
        }

        int maxVisible = listH / EntryH;
        for (int i = 0; i < Math.Min(list.Count, maxVisible); i++)
        {
            int qi = i + _scroll;
            if (qi >= list.Count) break;
            var quest = list[qi];
            int ry = py + i * EntryH;
            bool sel = qi == _selectedIdx;

            Gfx.Rect(sb, px + 2, ry, ListW - 4, EntryH - 2, sel ? Theme.NavHover : Theme.PanelDark);
            if (sel) Gfx.Rect(sb, px + 2, ry, 3, EntryH - 2, Theme.Gold);

            string name = WorldDataService.Localize(quest.Name);
            if (name.Length > 24) name = name[..24] + "..";
            bool ready = _tab == TabActive && quest.Status == QuestStatus.Completed;
            Gfx.Text(sb, Assets.FontSmall, name, new Vector2(px + 10, ry + 4), ready ? new Color(120, 220, 80) : Theme.GoldSoft);

            string status = _showCompleted ? L("mono.qlog.status_done")
                          : _tab == TabAvailable ? LF("mono.qlog.status_available", quest.RequiredLevel)
                              + (quest.IsRepeatable ? "  " + L("mono.qlog.repeatable") : "")
                          : ready ? L("mono.qlog.status_ready")
                          : quest.Id == _trackedId ? L("mono.qlog.status_tracked")
                          : L("mono.qlog.status_active");
            Gfx.Text(sb, Assets.FontSmall, status, new Vector2(px + 10, ry + 19), Theme.ForegroundDim);
        }

        if (list.Count > maxVisible)
        {
            string sc = $"{_scroll + 1}-{Math.Min(_scroll + maxVisible, list.Count)}/{list.Count}";
            var scSz = Assets.FontSmall.MeasureString(sc);
            Gfx.Text(sb, Assets.FontSmall, sc, new Vector2(px + (ListW - scSz.X) / 2f, py + listH - 18), Theme.ForegroundDim);
        }
    }

    private void DrawDetail(SpriteBatch sb, int panelX, int panelY, int dx, int dy, int dw, Point hover)
    {
        var list = CurrentList;
        if (_selectedIdx < 0 || _selectedIdx >= list.Count)
        {
            Gfx.Text(sb, Assets.FontSmall, L("mono.qlog.select_hint"), new Vector2(dx + 8, dy + 12), Theme.ForegroundDim);
            return;
        }

        var q  = list[_selectedIdx];
        int cy = dy + 8;
        bool ready = _tab == TabActive && q.Status == QuestStatus.Completed;

        Gfx.Text(sb, Assets.FontMedium, WorldDataService.Localize(q.Name), new Vector2(dx, cy),
            ready ? new Color(120, 220, 80) : Theme.GoldSoft);
        cy += 28;

        foreach (var line in WrapLines(WorldDataService.Localize(q.Description), dw - 16, Assets.FontSmall))
        {
            Gfx.Text(sb, Assets.FontSmall, line, new Vector2(dx + 4, cy), Theme.Foreground);
            cy += 18;
        }
        cy += 6;

        if (_tab == TabAvailable)
        {
            string giver = NpcName(q.GiverNpcId);
            string line = RepeatsFromHere(_player!, q) ? L("mono.qlog.accept_here")
                        : giver.Length > 0 ? LF("mono.qlog.speak_to", giver) : L("mono.qlog.speak_to_anyone");
            Gfx.Text(sb, Assets.FontSmall, Assets.SafeString(line), new Vector2(dx + 4, cy), new Color(120, 200, 230));
            cy += 22;
        }

        if (!_showCompleted)
        {
            Gfx.Rect(sb, dx, cy, dw - 4, 1, Theme.Gold * 0.25f);
            cy += 4;
            Gfx.Text(sb, Assets.FontSmall, L("mono.qlog.objectives"), new Vector2(dx + 4, cy), Theme.ForegroundDim);
            cy += 20;

            foreach (var (monsterId, required) in q.RequiredKills)
            {
                q.KillProgress.TryGetValue(monsterId, out int got);
                Gfx.Text(sb, Assets.FontSmall, LF("mono.qlog.kill_line", GetMonsterName(monsterId), Math.Min(got, required), required),
                    new Vector2(dx + 4, cy), got >= required ? new Color(120, 220, 80) : Theme.Foreground);
                cy += 18;
            }
            foreach (var (itemId, required) in q.RequiredItems)
            {
                q.ItemProgress.TryGetValue(itemId, out int got);
                Gfx.Text(sb, Assets.FontSmall,
                    LF("mono.qlog.collect_line", WorldDataService.Localize($"item.{itemId}"), Math.Min(got, required), required),
                    new Vector2(dx + 4, cy), got >= required ? new Color(120, 220, 80) : Theme.Foreground);
                cy += 18;
            }
            if (q.RequiredKills.Count == 0 && q.RequiredItems.Count == 0)
            {
                Gfx.Text(sb, Assets.FontSmall, L("mono.qlog.talk_only"), new Vector2(dx + 4, cy), Theme.ForegroundDim);
                cy += 18;
            }
            if (ready)
            {
                cy += 4;
                Gfx.Text(sb, Assets.FontSmall, L("mono.qlog.return_hint"), new Vector2(dx + 4, cy), new Color(120, 220, 80));
                cy += 20;
            }
            cy += 6;
        }

        Gfx.Rect(sb, dx, cy, dw - 4, 1, Theme.Gold * 0.25f);
        cy += 4;
        Gfx.Text(sb, Assets.FontSmall, L("mono.qlog.rewards"), new Vector2(dx + 4, cy), Theme.ForegroundDim);
        cy += 20;

        string rewards = LF("mono.qlog.reward_xp", q.RewardXp);
        if (q.RewardGold > 0) rewards += "   " + LF("mono.qlog.reward_gold", q.RewardGold);
        Gfx.Text(sb, Assets.FontSmall, rewards, new Vector2(dx + 4, cy), new Color(220, 185, 60));
        cy += 18;
        foreach (var itemId in q.RewardItems)
        {
            Gfx.Text(sb, Assets.FontSmall, "  + " + WorldDataService.Localize($"item.{itemId}"), new Vector2(dx + 4, cy), Theme.Foreground);
            cy += 16;
        }

        if (_showCompleted) return;

        if (_tab == TabAvailable)
        {
            if (RepeatsFromHere(_player!, q))
            {
                var acceptR = AbandonRect(panelX, panelY);
                DrawButton(sb, acceptR, L("mono.qlog.accept"), acceptR.Contains(hover), enabled: true);
            }
            return;
        }

        if (CanReturnHere(q))
        {
            var returnR = ReturnRect(panelX, panelY);
            DrawButton(sb, returnR, L("mono.qlog.return"), returnR.Contains(hover), enabled: true);
        }
        var trackR   = TrackRect(panelX, panelY);
        var abandonR = AbandonRect(panelX, panelY);
        bool tracked = q.Id == _trackedId;
        DrawButton(sb, trackR, L(tracked ? "mono.qlog.tracking" : "mono.qlog.track"), trackR.Contains(hover) && !tracked, enabled: !tracked);
        DrawButton(sb, abandonR, L("mono.qlog.abandon"), abandonR.Contains(hover), enabled: true, danger: true);
    }

    private void DrawConfirm(SpriteBatch sb, int px, int py, Point hover)
    {
        var box = ConfirmBox(px, py);
        Gfx.Rect(sb, px, py, PanelW, PanelH, new Color(0, 0, 0, 150));
        Gfx.Rect(sb, box, Theme.PanelBg);
        Gfx.Border(sb, box, Theme.Error, 2);
        string msg = LF("mono.qlog.abandon_confirm", WorldDataService.Localize(_confirmAbandon!.Name));
        var mSz = Assets.FontSmall.MeasureString(msg);
        Gfx.Text(sb, Assets.FontSmall, msg, new Vector2(box.X + (box.Width - mSz.X) / 2f, box.Y + 22), Theme.Foreground);
        var yes = ConfirmYes(box); var no = ConfirmNo(box);
        DrawButton(sb, yes, L("mono.qlog.abandon"), yes.Contains(hover), enabled: true, danger: true);
        DrawButton(sb, no,  L("mono.common.cancel"), no.Contains(hover), enabled: true);
    }

    private static void DrawButton(SpriteBatch sb, Rectangle r, string label, bool hovered, bool enabled, bool danger = false)
    {
        float a = enabled ? 1f : 0.4f;
        Gfx.Rect(sb, r, (hovered ? Theme.NavHover : Theme.PanelDark) * a);
        Gfx.Border(sb, r, (danger ? Theme.Error : Theme.Gold) * (hovered ? 0.95f : 0.55f) * a);
        Gfx.TextCentered(sb, Assets.FontSmall, label, r, (danger ? Theme.Error : Theme.GoldSoft) * a);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static string NpcName(string? npcId) =>
        !string.IsNullOrEmpty(npcId) && NpcService.TryGet(npcId, out var npc) && npc != null ? WorldDataService.Localize(npc.NameKey) : "";

    private static string GetMonsterName(int monsterId)
    {
        var m = MonsterService.GetMonsterById(monsterId);
        return m != null ? WorldDataService.Localize(m.Name) : $"#{monsterId}";
    }

    private static IEnumerable<string> WrapLines(string text, int maxPx, SpriteFont font)
    {
        if (string.IsNullOrEmpty(text)) yield break;
        string current = "";
        foreach (var word in text.Split(' '))
        {
            string test = current.Length == 0 ? word : current + " " + word;
            if (font.MeasureString(test).X > maxPx && current.Length > 0) { yield return current; current = word; }
            else current = test;
        }
        if (current.Length > 0) yield return current;
    }
}
