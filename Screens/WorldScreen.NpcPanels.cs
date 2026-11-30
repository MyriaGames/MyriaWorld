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

/// <summary>The NPC service panels: shop, sell, class, craft, upgrade, quests. (Part of <see cref="WorldScreen"/>, split by area.)</summary>
public partial class WorldScreen
{
    // ── NPC sub-panels ────────────────────────────────────────────────────────

    private void DrawSubPanelFrame(SpriteBatch sb, int px, int py,
        int W, int H, string title, string? rightHeader = null)
    {
        Gfx.Rect(sb, 0, 0, _sw, _sh, new Color(0, 0, 0, 130));
        Gfx.Rect(sb, px, py, W, H, Theme.PanelBg);
        Gfx.Border(sb, new Rectangle(px, py, W, H), Theme.Gold);
        Gfx.Text(sb, Assets.FontNormal, title, new Vector2(px + 12, py + 10), Theme.GoldSoft);
        if (rightHeader != null)
        {
            var rSz = Assets.FontSmall.MeasureString(rightHeader);
            Gfx.Text(sb, Assets.FontSmall, rightHeader, new Vector2(px + W - rSz.X - 12, py + 14),
                new Color(200, 185, 115));
        }
        Gfx.Rect(sb, px + 10, py + 36, W - 20, 1, Theme.Gold * 0.35f);
    }

    private void DrawSubPanelList<T>(SpriteBatch sb, int px, int py,
        IReadOnlyList<T> items, int scroll, int selected,
        Func<T, (string label, string right, Color col)> rowData)
    {
        const int listX = 10, listY = 52, listW = 248, rowH = 23, visRows = 12;
        var hover = Mouse.GetState().Position;

        if (items.Count == 0)
        { Gfx.Text(sb, Assets.FontSmall, L("mono.world.nothing_here"), new Vector2(px + listX + 4, py + listY + 4), Theme.ForegroundDim); }

        for (int i = 0; i < visRows; i++)
        {
            int idx = scroll + i;
            if (idx >= items.Count) break;
            var (lbl, right, col) = rowData(items[idx]);
            bool sel = idx == selected;
            var rowR = new Rectangle(px + listX, py + listY + i * rowH, listW, rowH - 1);
            if (sel)                   Gfx.Rect(sb, rowR, Theme.NavHover);
            else if (rowR.Contains(hover)) Gfx.Rect(sb, rowR, new Color(60, 55, 50, 100));
            Gfx.Text(sb, Assets.FontSmall, (sel ? "> " : "  ") + lbl,
                new Vector2(px + listX + 4, py + listY + i * rowH + 4), col);
            if (right.Length > 0)
            {
                var rSz = Assets.FontSmall.MeasureString(right);
                Gfx.Text(sb, Assets.FontSmall, right,
                    new Vector2(px + listX + listW - rSz.X - 4, py + listY + i * rowH + 4), Theme.ForegroundDim);
            }
        }

        if (items.Count > visRows)
        {
            string pg = LF("mono.world.page_hint", scroll + 1, Math.Min(scroll + visRows, items.Count), items.Count);
            Gfx.Text(sb, Assets.FontSmall, pg, new Vector2(px + listX, py + listY + visRows * rowH + 2), Theme.ForegroundDim * 0.7f);
        }

        Gfx.Rect(sb, px + listX + listW + 4, py + 40, 1, 300, Theme.Gold * 0.25f);
    }

    private void DrawSubPanelBack(SpriteBatch sb, int px, int py, int W, int H)
    {
        Gfx.Rect(sb, px + 10, py + H - 54, W - 20, 1, Theme.Gold * 0.3f);
        var backR  = new Rectangle(px + W / 2 - 60, py + H - 46, 120, 36);
        bool backOv = backR.Contains(Mouse.GetState().Position);
        Gfx.Rect(sb, backR, backOv ? Theme.NavHover : Theme.PanelDark);
        Gfx.Border(sb, backR, Theme.Gold * (backOv ? 0.85f : 0.35f));
        Gfx.TextCentered(sb, Assets.FontNormal, L("mono.common.back"), backR, backOv ? Theme.GoldSoft : Theme.ForegroundDim);
        Gfx.Text(sb, Assets.FontSmall, L("mono.world.esc_close"), new Vector2(px + 10, py + H - 14), Theme.ForegroundDim * 0.6f);
    }

    /// <summary>What the open NPC sells that this character's shop window lists: the NPC's own
    /// stock, a general trader's fill-ins for vendors the settlement lacks, for this class (like Wpf).</summary>
    private List<Item> ShopItems() => _npcDialog is null ? []
        : Myria.Mono.Lib.Trading.NpcStock.Shown(Myria.Mono.Lib.Trading.NpcStock.For(_npcDialog.Data, _currentRoom?.Id), _player);

    private void DrawShopPanel(SpriteBatch sb)
    {
        if (_npcDialog == null) return;
        const int W = 560, H = 400;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        int dx = px + 272;

        DrawSubPanelFrame(sb, px, py, W, H,
            LF("mono.world.title_equipment", _npcDialog.DisplayName),
            _player.Money.Balance.ToString());

        var items = ShopItems();
        DrawSubPanelList(sb, px, py, items, _shopScroll, _shopItemIdx,
            item =>
            {
                string name = WorldDataService.GetItemName(item);
                if (name.Length > 21) name = name[..21];
                return (name, $"{item.BuyPrice}br", RarityColor(item.Rarity));
            });

        // Detail pane
        int dy = py + 52;
        if (_shopItemIdx >= 0 && _shopItemIdx < items.Count)
        {
            var sel = items[_shopItemIdx];
            string dname = WorldDataService.GetItemName(sel);
            Gfx.Text(sb, Assets.FontNormal, dname, new Vector2(dx, dy), RarityColor(sel.Rarity)); dy += 24;
            Gfx.Text(sb, Assets.FontSmall, sel.Rarity.ToString(), new Vector2(dx, dy), Theme.ForegroundDim); dy += 20;
            if (!string.IsNullOrEmpty(sel.Description))
            { DrawWrapped(sb, Assets.FontSmall, sel.Description, dx, dy, 270, Theme.Foreground * 0.85f); }

            dy = py + 210;
            Gfx.Text(sb, Assets.FontSmall, LF("mono.world.price", sel.BuyPrice), new Vector2(dx, dy), Theme.Foreground); dy += 20;
            bool canAfford = _player.Money.CanAfford(sel.BuyPrice);
            Gfx.Text(sb, Assets.FontSmall, canAfford ? LF("mono.world.balance", _player.Money.Balance.ToString()) : L("mono.world.not_enough_money"),
                new Vector2(dx, dy), canAfford ? Theme.ForegroundDim : new Color(200, 80, 60));

            if (_npcDialogFeedbackTimer > 0f)
            {
                float a = MathHelper.Clamp(_npcDialogFeedbackTimer, 0f, 1f);
                Gfx.Text(sb, Assets.FontSmall, _npcDialogFeedback, new Vector2(dx, py + 258), new Color(100, 220, 130) * a);
            }

            var buyR  = new Rectangle(dx, py + 300, 120, 36);
            bool buyOv = buyR.Contains(Mouse.GetState().Position) && canAfford;
            Gfx.Rect(sb, buyR, canAfford ? (buyOv ? Theme.NavHover : Theme.PanelDark) : new Color(28, 24, 32, 200));
            Gfx.Border(sb, buyR, Theme.Gold * (canAfford ? (buyOv ? 0.9f : 0.5f) : 0.2f));
            Gfx.TextCentered(sb, Assets.FontNormal, L("mono.world.buy"), buyR,
                canAfford ? (buyOv ? Theme.GoldSoft : Theme.Foreground) : Theme.ForegroundDim);
        }
        else
        {
            Gfx.Text(sb, Assets.FontSmall, L("mono.world.select_item"), new Vector2(dx, dy + 10), Theme.ForegroundDim);
        }

        DrawSubPanelBack(sb, px, py, W, H);
    }

    private void DrawSellPanel(SpriteBatch sb)
    {
        if (_npcDialog == null) return;
        const int W = 560, H = 400;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        int dx = px + 272;

        DrawSubPanelFrame(sb, px, py, W, H,
            LF("mono.world.title_sell", _npcDialog.DisplayName),
            _player.Money.Balance.ToString());

        var items = _player.Inventory.Items;
        DrawSubPanelList(sb, px, py, (IReadOnlyList<Item>)items, _sellScroll, _sellItemIdx,
            item =>
            {
                string name = WorldDataService.GetItemName(item);
                if (name.Length > 16) name = name[..16];
                int sv = JobManager.GetSellValue(item, _player);
                return (name, $"x{item.StackSize} {sv}br", RarityColor(item.Rarity));
            });

        // Detail pane
        int dy = py + 52;
        if (_sellItemIdx >= 0 && _sellItemIdx < items.Count)
        {
            var item  = items[_sellItemIdx];
            string dname = WorldDataService.GetItemName(item);
            Gfx.Text(sb, Assets.FontNormal, dname, new Vector2(dx, dy), RarityColor(item.Rarity)); dy += 24;
            Gfx.Text(sb, Assets.FontSmall, item.Rarity.ToString(), new Vector2(dx, dy), Theme.ForegroundDim);

            int sv = JobManager.GetSellValue(item, _player);
            dy = py + 210;
            Gfx.Text(sb, Assets.FontSmall, LF("mono.world.sell_value", sv), new Vector2(dx, dy), Theme.Foreground); dy += 20;
            Gfx.Text(sb, Assets.FontSmall, LF("mono.world.sell_stack", item.StackSize, sv * item.StackSize),
                new Vector2(dx, dy), Theme.ForegroundDim);

            if (_npcDialogFeedbackTimer > 0f)
            {
                float a = MathHelper.Clamp(_npcDialogFeedbackTimer, 0f, 1f);
                Gfx.Text(sb, Assets.FontSmall, _npcDialogFeedback, new Vector2(dx, py + 258), new Color(100, 220, 130) * a);
            }

            var hover = Mouse.GetState().Position;
            // Sell 1
            var s1R   = new Rectangle(dx, py + 296, 110, 34);
            bool s1ov = s1R.Contains(hover);
            Gfx.Rect(sb, s1R, s1ov ? Theme.NavHover : Theme.PanelDark);
            Gfx.Border(sb, s1R, Theme.Gold * (s1ov ? 0.85f : 0.4f));
            Gfx.TextCentered(sb, Assets.FontSmall, L("mono.world.sell_one"), s1R, s1ov ? Theme.GoldSoft : Theme.Foreground);
            // Sell All
            if (item.StackSize > 1)
            {
                var saR   = new Rectangle(dx + 118, py + 296, 110, 34);
                bool saov = saR.Contains(hover);
                Gfx.Rect(sb, saR, saov ? Theme.NavHover : Theme.PanelDark);
                Gfx.Border(sb, saR, Theme.Gold * (saov ? 0.85f : 0.4f));
                Gfx.TextCentered(sb, Assets.FontSmall, L("mono.world.sell_all"), saR, saov ? Theme.GoldSoft : Theme.Foreground);
            }
        }
        else
        {
            Gfx.Text(sb, Assets.FontSmall, items.Count == 0 ? L("mono.world.inventory_empty") : L("mono.world.select_to_sell"),
                new Vector2(dx, dy + 10), Theme.ForegroundDim);
        }

        DrawSubPanelBack(sb, px, py, W, H);
    }

    private void DrawClassPanel(SpriteBatch sb)
    {
        if (_npcDialog == null) return;
        const int W = 560, H = 400;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        int dx = px + 272;

        DrawSubPanelFrame(sb, px, py, W, H, LF("mono.world.title_class", _npcDialog.DisplayName));

        DrawSubPanelList(sb, px, py, _classChoices, _classScroll, _classIdx,
            cls =>
            {
                bool cur = cls.Equals(_player.Class, StringComparison.OrdinalIgnoreCase);
                string lbl = cls + (cur ? " *" : "");
                if (lbl.Length > 22) lbl = lbl[..22];
                return (lbl, ClassManager.GetClassGroup(cls), cur ? Theme.GoldSoft : Theme.Foreground);
            });

        // Detail pane
        int dy = py + 52;
        Gfx.Text(sb, Assets.FontSmall, L("mono.world.current_class"), new Vector2(dx, dy), Theme.ForegroundDim); dy += 18;
        Gfx.Text(sb, Assets.FontNormal, _player.Class, new Vector2(dx, dy), Theme.GoldSoft); dy += 26;
        Gfx.Text(sb, Assets.FontSmall, LF("mono.world.group", ClassManager.GetClassGroup(_player.Class)), new Vector2(dx, dy), Theme.ForegroundDim); dy += 18;
        Gfx.Text(sb, Assets.FontSmall, LF("mono.world.level", ClassManager.GetClassLevel(_player, _player.Class)), new Vector2(dx, dy), Theme.ForegroundDim);

        if (_classIdx >= 0 && _classIdx < _classChoices.Length)
        {
            string selCls = _classChoices[_classIdx];
            bool   isSame = selCls.Equals(_player.Class, StringComparison.OrdinalIgnoreCase);
            dy = py + 165;
            Gfx.Rect(sb, dx - 4, dy, W - 272 - 8, 1, Theme.Gold * 0.25f); dy += 8;
            Gfx.Text(sb, Assets.FontSmall, L("mono.world.selected"), new Vector2(dx, dy), Theme.ForegroundDim); dy += 18;
            Gfx.Text(sb, Assets.FontNormal, selCls, new Vector2(dx, dy), Theme.Foreground); dy += 24;
            Gfx.Text(sb, Assets.FontSmall, LF("mono.world.group", ClassManager.GetClassGroup(selCls)), new Vector2(dx, dy), Theme.ForegroundDim); dy += 18;
            Gfx.Text(sb, Assets.FontSmall, LF("mono.world.level_in_class", ClassManager.GetClassLevel(_player, selCls)), new Vector2(dx, dy), Theme.ForegroundDim);

            if (_npcDialogFeedbackTimer > 0f)
            {
                float a = MathHelper.Clamp(_npcDialogFeedbackTimer, 0f, 1f);
                Gfx.Text(sb, Assets.FontSmall, _npcDialogFeedback, new Vector2(dx, py + 280), new Color(100, 220, 130) * a);
            }

            bool canChange = !isSame && ClassManager.CanChangeClass(_player);
            string btnLbl = isSame ? L("mono.world.class_btn_current") : (canChange ? L("mono.world.class_btn_change") : L("mono.world.class_btn_cooldown"));
            var chR  = new Rectangle(dx, py + H - 94, 160, 36);
            bool chOv = chR.Contains(Mouse.GetState().Position) && canChange;
            Gfx.Rect(sb, chR, canChange ? (chOv ? Theme.NavHover : Theme.PanelDark) : new Color(28, 24, 32, 200));
            Gfx.Border(sb, chR, Theme.Gold * (canChange ? (chOv ? 0.9f : 0.5f) : 0.2f));
            Gfx.TextCentered(sb, Assets.FontSmall, btnLbl, chR,
                canChange ? (chOv ? Theme.GoldSoft : Theme.Foreground) : Theme.ForegroundDim);
            if (!canChange && !isSame)
            {
                var rem = ClassManager.GetClassChangeCooldownRemaining(_player);
                if (rem > TimeSpan.Zero)
                    Gfx.Text(sb, Assets.FontSmall, LF("mono.world.ready_in", (int)rem.TotalDays + 1),
                        new Vector2(dx, py + H - 52), Theme.ForegroundDim);
            }
        }
        else
        {
            Gfx.Text(sb, Assets.FontSmall, L("mono.world.select_class"), new Vector2(dx, dy + 20), Theme.ForegroundDim);
        }

        DrawSubPanelBack(sb, px, py, W, H);
    }

    private void DrawCraftPanel(SpriteBatch sb)
    {
        if (_npcDialog == null) return;
        const int W = 560, H = 400;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        int dx = px + 272;

        DrawSubPanelFrame(sb, px, py, W, H, LF("mono.world.title_craft", _npcDialog.DisplayName));

        DrawSubPanelList(sb, px, py, _craftRecipes, _craftScroll, _craftIdx,
            r =>
            {
                string name = WorldDataService.Localize($"item.{r.OutputId}");
                if (name.Length > 21) name = name[..21];
                return (name, "", Theme.Foreground);
            });

        int dy = py + 52;
        if (_craftIdx >= 0 && _craftIdx < _craftRecipes.Length)
        {
            var recipe = _craftRecipes[_craftIdx];
            string dname = WorldDataService.Localize($"item.{recipe.OutputId}");
            Gfx.Text(sb, Assets.FontNormal, dname, new Vector2(dx, dy), Theme.GoldSoft); dy += 26;

            Gfx.Text(sb, Assets.FontSmall, L("mono.world.ingredients"), new Vector2(dx, dy), Theme.ForegroundDim); dy += 18;
            foreach (var ing in recipe.Ingredients)
            {
                int owned = _player.Inventory.Items.Where(i => i.Id == ing.ItemId).Sum(i => i.StackSize);
                string ingName = WorldDataService.Localize($"item.{ing.ItemId}");
                bool enough = owned >= ing.Amount;
                Gfx.Text(sb, Assets.FontSmall, LF("mono.world.ingredient_line", ingName, ing.Amount, owned),
                    new Vector2(dx, dy), enough ? Theme.Foreground : new Color(200, 80, 60));
                dy += 18;
            }

            int maxQty = CraftMaxQuantity(recipe);
            dy = py + 220;
            Gfx.Text(sb, Assets.FontSmall, LF("mono.world.xp_reward", recipe.XpReward), new Vector2(dx, dy), Theme.ForegroundDim);

            var hover = Mouse.GetState().Position;
            var minusR = new Rectangle(dx, py + 250, 30, 30);
            Gfx.Rect(sb, minusR, minusR.Contains(hover) ? Theme.NavHover : Theme.PanelDark);
            Gfx.Border(sb, minusR, Theme.Gold * 0.4f);
            Gfx.TextCentered(sb, Assets.FontNormal, "-", minusR, Theme.Foreground);

            var qtyR = new Rectangle(dx + 34, py + 250, 62, 30);
            Gfx.TextCentered(sb, Assets.FontNormal, _craftQty.ToString(), qtyR, Theme.Foreground);

            var plusR = new Rectangle(dx + 100, py + 250, 30, 30);
            Gfx.Rect(sb, plusR, plusR.Contains(hover) ? Theme.NavHover : Theme.PanelDark);
            Gfx.Border(sb, plusR, Theme.Gold * 0.4f);
            Gfx.TextCentered(sb, Assets.FontNormal, "+", plusR, Theme.Foreground);

            var maxR = new Rectangle(dx + 140, py + 250, 60, 30);
            Gfx.Rect(sb, maxR, maxR.Contains(hover) ? Theme.NavHover : Theme.PanelDark);
            Gfx.Border(sb, maxR, Theme.Gold * 0.4f);
            Gfx.TextCentered(sb, Assets.FontSmall, L("mono.world.max"), maxR, Theme.Foreground);

            if (_npcDialogFeedbackTimer > 0f)
            {
                float a = MathHelper.Clamp(_npcDialogFeedbackTimer, 0f, 1f);
                Gfx.Text(sb, Assets.FontSmall, _npcDialogFeedback, new Vector2(dx, py + 288), new Color(100, 220, 130) * a);
            }

            bool canCraft = maxQty > 0 && _craftQty > 0;
            var craftR  = new Rectangle(dx, py + 300, 120, 36);
            bool craftOv = craftR.Contains(hover) && canCraft;
            Gfx.Rect(sb, craftR, canCraft ? (craftOv ? Theme.NavHover : Theme.PanelDark) : new Color(28, 24, 32, 200));
            Gfx.Border(sb, craftR, Theme.Gold * (canCraft ? (craftOv ? 0.9f : 0.5f) : 0.2f));
            Gfx.TextCentered(sb, Assets.FontNormal, L("mono.world.craft"), craftR,
                canCraft ? (craftOv ? Theme.GoldSoft : Theme.Foreground) : Theme.ForegroundDim);
        }
        else
        {
            Gfx.Text(sb, Assets.FontSmall, _craftRecipes.Length == 0 ? L("mono.world.no_recipes") : L("mono.world.select_recipe"),
                new Vector2(dx, dy + 10), Theme.ForegroundDim);
        }

        DrawSubPanelBack(sb, px, py, W, H);
    }

    private void DrawUpgradePanel(SpriteBatch sb)
    {
        if (_npcDialog == null) return;
        const int W = 560, H = 400;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        int dx = px + 272;

        DrawSubPanelFrame(sb, px, py, W, H, LF("mono.world.title_upgrade", _npcDialog.DisplayName));

        DrawSubPanelList(sb, px, py, _upgradeItems, _upgradeScroll, _upgradeIdx,
            eq =>
            {
                string name = WorldDataService.Localize($"item.{eq.Id}");
                if (eq.UpgradeLevel > 0) name += $" +{eq.UpgradeLevel}";
                if (name.Length > 21) name = name[..21];
                return (name, "", Theme.Foreground);
            });

        int dy2 = py + 52;
        if (_upgradeIdx >= 0 && _upgradeIdx < _upgradeItems.Length)
        {
            var item = _upgradeItems[_upgradeIdx];
            string dname = WorldDataService.Localize($"item.{item.Id}");
            Gfx.Text(sb, Assets.FontNormal, dname, new Vector2(dx, dy2), Theme.GoldSoft); dy2 += 24;
            Gfx.Text(sb, Assets.FontSmall, LF("mono.world.upgrade_level", item.UpgradeLevel), new Vector2(dx, dy2), Theme.ForegroundDim);

            string jobId = _npcDialog.Data.MasterJobId ?? "blacksmith";
            int knowledgeLevel = JobXpService.GetLevel(JobManager.GetOrAdd(_player, jobId).KnowledgeXp);
            int knowledgeMax   = JobXpService.GetMaxUpgradeLevel(knowledgeLevel);
            string matId = CraftingService.UpgradeMaterialFor(_npcDialog.Data.UpgradeCategory);
            int matCount = CraftingService.UpgradeMaterialCount(item.UpgradeLevel);
            int have     = _player.Inventory.Items.Where(i => i.Id == matId).Sum(i => i.StackSize);
            string matName = WorldDataService.Localize($"item.{matId}");

            bool atMax = item.UpgradeLevel >= knowledgeMax;
            dy2 = py + 210;
            if (atMax)
            {
                Gfx.Text(sb, Assets.FontSmall, L("mono.world.max_level"), new Vector2(dx, dy2), new Color(200, 80, 60));
            }
            else
            {
                Gfx.Text(sb, Assets.FontSmall, LF("mono.world.cost", matCount, matName), new Vector2(dx, dy2), Theme.Foreground); dy2 += 20;
                Gfx.Text(sb, Assets.FontSmall, LF("mono.world.you_have", have), new Vector2(dx, dy2),
                    have >= matCount ? Theme.ForegroundDim : new Color(200, 80, 60));
            }

            if (_npcDialogFeedbackTimer > 0f)
            {
                float a = MathHelper.Clamp(_npcDialogFeedbackTimer, 0f, 1f);
                Gfx.Text(sb, Assets.FontSmall, _npcDialogFeedback, new Vector2(dx, py + 258), new Color(100, 220, 130) * a);
            }

            bool canUpgrade = !atMax && have >= matCount;
            var upR  = new Rectangle(dx, py + 300, 120, 36);
            bool upOv = upR.Contains(Mouse.GetState().Position) && canUpgrade;
            Gfx.Rect(sb, upR, canUpgrade ? (upOv ? Theme.NavHover : Theme.PanelDark) : new Color(28, 24, 32, 200));
            Gfx.Border(sb, upR, Theme.Gold * (canUpgrade ? (upOv ? 0.9f : 0.5f) : 0.2f));
            Gfx.TextCentered(sb, Assets.FontNormal, L("mono.world.upgrade"), upR,
                canUpgrade ? (upOv ? Theme.GoldSoft : Theme.Foreground) : Theme.ForegroundDim);
        }
        else
        {
            Gfx.Text(sb, Assets.FontSmall, _upgradeItems.Length == 0 ? L("mono.world.no_equipment") : L("mono.world.select_item"),
                new Vector2(dx, dy2 + 10), Theme.ForegroundDim);
        }

        DrawSubPanelBack(sb, px, py, W, H);
    }

    private void DrawQuestPanel(SpriteBatch sb)
    {
        if (_npcDialog == null || _questTarget == null) return;
        const int W = 460, H = 340;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        var q = _questTarget;

        DrawSubPanelFrame(sb, px, py, W, H, _questIsReturn ? L("mono.world.quest_turn_in_title") : L("mono.world.quest_offer_title"));

        string name = WorldDataService.Localize(q.Name);
        Gfx.Text(sb, Assets.FontNormal, name, new Vector2(px + 20, py + 48), Theme.GoldSoft);

        string desc = WorldDataService.Localize(q.Description);
        DrawWrapped(sb, Assets.FontSmall, desc, px + 20, py + 76, W - 40, Theme.Foreground);

        int dy = py + 190;
        if (_questIsReturn)
        {
            Gfx.Text(sb, Assets.FontSmall, L("mono.world.ready_to_turn_in"), new Vector2(px + 20, dy), new Color(120, 210, 140));
        }
        else
        {
            string progress = Myria.Lib.Core.Services.Formatter.QuestFormatter.BuildProgressText(q);
            Gfx.Text(sb, Assets.FontSmall, progress, new Vector2(px + 20, dy), Theme.ForegroundDim);
        }
        dy += 24;

        var rewardParts = new List<string>();
        if (q.RewardXp > 0)   rewardParts.Add(LF("mono.world.reward_xp", q.RewardXp));
        if (q.RewardGold > 0) rewardParts.Add(LF("mono.world.gold_gain", q.RewardGold).TrimStart('+'));
        foreach (var itemId in q.RewardItems) rewardParts.Add(WorldDataService.Localize($"item.{itemId}"));
        if (rewardParts.Count > 0)
            Gfx.Text(sb, Assets.FontSmall, L("mono.world.reward") + string.Join(", ", rewardParts),
                new Vector2(px + 20, dy), Theme.Foreground);

        if (_npcDialogFeedbackTimer > 0f)
        {
            float a = MathHelper.Clamp(_npcDialogFeedbackTimer, 0f, 1f);
            Gfx.Text(sb, Assets.FontSmall, _npcDialogFeedback, new Vector2(px + 20, py + 258), new Color(100, 220, 130) * a);
        }

        // Action button (Accept / Turn In) — kept in sync with HandleQuestClick's hit rect
        var actR  = new Rectangle(px + W - 150, py + H - 46, 130, 36);
        bool actOv = actR.Contains(Mouse.GetState().Position);
        Gfx.Rect(sb, actR, actOv ? Theme.NavHover : Theme.PanelDark);
        Gfx.Border(sb, actR, Theme.Gold * (actOv ? 0.9f : 0.5f));
        Gfx.TextCentered(sb, Assets.FontNormal, _questIsReturn ? L("mono.world.turn_in") : L("mono.world.accept"), actR,
            actOv ? Theme.GoldSoft : Theme.Foreground);

        DrawSubPanelBack(sb, px, py, W, H);
    }

    private static string L(string key) => WorldDataService.Localize(key);

    /// <summary>The weather for the HUD clock; clear weather shows nothing.</summary>
    private static string WeatherName(WeatherType w) => w switch
    {
        WeatherType.Cloudy    => L("mono.weather.cloudy"),
        WeatherType.LightRain => L("mono.weather.rain"),
        WeatherType.HeavyRain => L("mono.weather.heavy_rain"),
        WeatherType.Fog       => L("mono.weather.fog"),
        WeatherType.Storm     => L("mono.weather.storm"),
        _                     => "",
    };
    private static string LF(string key, params object[] args) => WorldDataService.LocalizeFormat(key, args);

    private static string ServiceLabel(string svc)
    {
        if (svc.StartsWith("quest_return:")) return L("mono.world.turn_in");
        if (svc.StartsWith("quest:"))        return L("mono.world.quest");
        return svc switch
        {
            "heal"            => L("mono.svc.heal"),
            "shop_equipment"  => L("mono.svc.equipment"),
            "shop_general"    => L("mono.svc.shop"),
            "buy_items"       => L("mono.svc.buy"),
            "sell_items"      => L("mono.svc.sell"),
            "upgrade"         => L("mono.svc.upgrade"),
            "craft"           => L("mono.svc.craft"),
            "learn_job"       => L("mono.svc.learn_job"),
            "talk"            => L("mono.svc.talk"),
            _                 => svc,
        };
    }

    /// <summary>
    /// FG1: quest offers aren't stored on Npc.Services (that field only lists real service
    /// buttons — shop/craft/etc); they're discovered dynamically the same way Wpf/Console do it,
    /// via QuestManager's giver/return NPC lookups. Injecting them as synthetic "quest:<id>" /
    /// "quest_return:<id>" pseudo-ids keeps the existing flat service-button list/click-dispatch
    /// working unchanged for both real and quest buttons.
    /// </summary>
    /// <summary>Services Mono has a panel or action for. Anything else in the data (e.g. Lib v0.3's
    /// "adventurers_guild") is hidden instead of showing a button that does nothing.</summary>
    private static readonly HashSet<string> SupportedServices = new(StringComparer.OrdinalIgnoreCase)
    {
        "heal", "shop_equipment", "buy_items", "sell_items", "learn_job", "change_class", "craft", "upgrade", "talk",
    };

    private List<string> BuildServiceIds(WorldNpc npc)
    {
        var ids = new List<string>();
        foreach (var svc in npc.Data.Services)
        {
            // A general shop buys and sells (as in Wpf). Mono has separate Buy and Sell panels, so
            // it shows both. Mono's old data copy patched this into trader_default instead.
            if (svc.Equals("shop_general", StringComparison.OrdinalIgnoreCase)) { ids.Add("buy_items"); ids.Add("sell_items"); }
            else if (SupportedServices.Contains(svc)) ids.Add(svc);
        }
        ids = ids.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var q in QuestManager.GetAcceptableForNpc(_player, npc.Data.Id))
            ids.Add($"quest:{q.Id}");
        foreach (var q in QuestManager.GetReturnableForNpc(_player, npc.Data.Id))
            ids.Add($"quest_return:{q.Id}");
        return ids;
    }

    private static void DrawWrapped(SpriteBatch sb, SpriteFont font, string text,
                                    int x, int y, int maxW, Color color)
    {
        var words  = text.Split(' ');
        var lineW  = 0f;
        var line   = new System.Text.StringBuilder();
        float lineH = font.MeasureString("A").Y;

        foreach (var word in words)
        {
            float ww = font.MeasureString(word + " ").X;
            if (lineW + ww > maxW && line.Length > 0)
            {
                Gfx.Text(sb, font, line.ToString().TrimEnd(), new Vector2(x, y), color);
                y    += (int)lineH + 2;
                line.Clear();
                lineW = 0f;
            }
            line.Append(word + " ");
            lineW += ww;
        }
        if (line.Length > 0)
            Gfx.Text(sb, font, line.ToString().TrimEnd(), new Vector2(x, y), color);
    }
}
