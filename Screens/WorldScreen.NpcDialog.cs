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

/// <summary>NPC, player and node labels and the NPC dialogue. (Part of <see cref="WorldScreen"/>, split by area.)</summary>
public partial class WorldScreen
{
    // NPC labels + dialog ─────────────────────────────────────────────────────

    private void DrawNpcLabels(SpriteBatch sb)
    {
        var gd = ScreenManager.Instance.GraphicsDevice;
        foreach (var npc in _visibleNpcs)
        {
            // Project a point 2.1 units above the NPC's feet to screen space
            Vector3 worldTop = npc.Position + new Vector3(0f, 2.15f, 0f);
            Vector3 screen   = gd.Viewport.Project(worldTop, _lastProj, _lastView, Matrix.Identity);
            if (screen.Z >= 1f) continue;   // behind camera

            bool isNearby = npc == _nearbyNpc;

            // Name label
            string name = npc.DisplayName;
            var    nSz  = Assets.FontSmall.MeasureString(name);
            float  nx   = screen.X - nSz.X / 2f;
            float  ny   = screen.Y - nSz.Y;

            // Shadow
            Gfx.Text(sb, Assets.FontSmall, name, new Vector2(nx + 1, ny + 1),
                Color.Black * 0.6f);
            Gfx.Text(sb, Assets.FontSmall, name, new Vector2(nx, ny),
                isNearby ? Theme.GoldSoft : Theme.Foreground * 0.85f);

            // "Press F" prompt when nearby
            if (isNearby)
            {
                string prompt = L("mono.world.talk_prompt");
                var pSz = Assets.FontSmall.MeasureString(prompt);
                float px = screen.X - pSz.X / 2f;
                float py = ny - pSz.Y - 2f;
                Gfx.Text(sb, Assets.FontSmall, prompt, new Vector2(px + 1, py + 1),
                    Color.Black * 0.5f);
                Gfx.Text(sb, Assets.FontSmall, prompt, new Vector2(px, py), Theme.Gold);
            }
        }
    }

    /// <summary>Where another player stands in 3D (terrain height under them).</summary>
    private Vector3 PositionOf(RemotePlayer o)
    {
        int face = o.Face >= 0 ? o.Face : _navMesh.FindFaceIndex(o.Position);
        return new Vector3(o.Position.X, TerrainHeights.GetHeight(_heights, _navMesh, face, o.Position.X, o.Position.Y), o.Position.Y);
    }

    /// <summary>Name, level and health above each other player (online, P3).</summary>
    private void DrawOtherPlayerLabels(SpriteBatch sb)
    {
        var gd = ScreenManager.Instance.GraphicsDevice;
        foreach (var o in _host.OtherPlayers)
        {
            if (o.IsDead) continue;
            Vector3 screen = gd.Viewport.Project(PositionOf(o) + new Vector3(0f, 2.15f, 0f), _lastProj, _lastView, Matrix.Identity);
            if (screen.Z >= 1f) continue;   // behind camera

            const int barW = 46, barH = 4;
            int bx = (int)screen.X - barW / 2, by = (int)screen.Y - barH;
            float frac = o.MaxHp > 0 ? Math.Clamp(o.Hp / (float)o.MaxHp, 0f, 1f) : 0f;
            Gfx.Rect(sb, bx - 1, by - 1, barW + 2, barH + 2, Color.Black * 0.6f);
            Gfx.Rect(sb, bx, by, (int)(barW * frac), barH, new Color(90, 200, 110));

            string name = (o.GuildTag is { } tag ? $"<{tag}> " : "") + LF("mono.world.player_label", o.Name, o.Level);
            var    nSz  = Assets.FontSmall.MeasureString(name);
            var    pos  = new Vector2(screen.X - nSz.X / 2f, by - 2 - nSz.Y);
            Gfx.Text(sb, Assets.FontSmall, name, pos + Vector2.One, Color.Black * 0.6f);
            Gfx.Text(sb, Assets.FontSmall, name, pos, InParty(o.Name) ? new Color(120, 180, 255) : new Color(150, 220, 160));
        }
    }

    private void DrawNodeLabels(SpriteBatch sb)
    {
        var gd = ScreenManager.Instance.GraphicsDevice;

        foreach (var node in _visibleGatherNodes)
        {
            float topOffset = node.Type == GatheringType.Tree ? 3.2f : 1.0f;
            Vector3 worldTop = node.Position + new Vector3(0f, topOffset, 0f);
            Vector3 screen   = gd.Viewport.Project(worldTop, _lastProj, _lastView, Matrix.Identity);
            if (screen.Z >= 1f) continue;

            bool isNearby = node == _nearbyNode;
            bool depleted = node.IsDepleted;
            Color textColor = depleted
                ? Theme.ForegroundDim * 0.7f
                : (isNearby ? Theme.GoldSoft : new Color(180, 210, 170));

            var  lSz = Assets.FontSmall.MeasureString(node.Label);
            float lx = screen.X - lSz.X / 2f;
            float ly = screen.Y - lSz.Y;

            Gfx.Text(sb, Assets.FontSmall, node.Label, new Vector2(lx + 1, ly + 1), Color.Black * 0.55f);
            Gfx.Text(sb, Assets.FontSmall, node.Label, new Vector2(lx, ly), textColor);

            if (isNearby)
            {
                string prompt = depleted ? L("mono.world.depleted_tag") : L("mono.world.gather_prompt");
                Color  pc     = depleted ? new Color(160, 140, 100) : Theme.Gold;
                var    pSz    = Assets.FontSmall.MeasureString(prompt);
                float  px     = screen.X - pSz.X / 2f;
                float  py     = ly - pSz.Y - 2f;
                Gfx.Text(sb, Assets.FontSmall, prompt, new Vector2(px + 1, py + 1), Color.Black * 0.5f);
                Gfx.Text(sb, Assets.FontSmall, prompt, new Vector2(px, py), pc);
            }
        }
    }

    private void HandleNpcDialogClick(MouseState ms)
    {
        if (ms.LeftButton != ButtonState.Released ||
            _prevMouse.LeftButton != ButtonState.Pressed) return;

        var pos = ms.Position;
        if (_npcDialog == null) return;

        // Sub-panel is open — route to its own handler
        if (_activeService != "") { HandleSubPanelClick(pos); return; }

        int panW = 460, panH = 320;
        int px = (_sw - panW) / 2;
        int py = (_sh - panH) / 2;

        // Close button
        var closeR = new Rectangle(px + panW / 2 - 60, py + panH - 58, 120, 42);
        if (closeR.Contains(pos)) { _npcDialog = null; _npcDialogFeedback = ""; _activeService = ""; return; }

        // Service buttons
        var services = BuildServiceIds(_npcDialog);
        int btnW = 130, btnH = 38, btnGap = 8;
        int rowStartX = px + (panW - (services.Count * (btnW + btnGap) - btnGap)) / 2;
        int btnY = py + 188;

        for (int si = 0; si < services.Count; si++)
        {
            if (!new Rectangle(rowStartX + si * (btnW + btnGap), btnY, btnW, btnH).Contains(pos)) continue;

            switch (services[si])
            {
                case "heal":
                    _runner.Run(_actions.HealAsync(_npcDialog.Data.Id), r =>
                        NpcFeedback(r.Success ? L("mono.world.healed")
                                  : r.Reason == "in_combat" ? L("mono.world.heal_in_combat")
                                  : L("mono.world.cannot_heal"), 2.5f));
                    break;
                case "shop_equipment":
                case "buy_items":
                case "shop_general":
                    _activeService = "shop"; _shopScroll = 0; _shopItemIdx = -1;
                    break;
                case "sell_items":
                    _activeService = "sell"; _sellScroll = 0; _sellItemIdx = -1;
                    break;
                case "learn_job":
                    HandleLearnJob();
                    break;
                case "change_class":
                    _activeService  = "class"; _classScroll = 0; _classIdx = -1;
                    // Runic Mage isn't offered: rune magic is out of v0.3's scope (as in Wpf).
                    _classChoices   = ClassManager.GetAllowedClasses(_player.Race)
                        .Where(c => !c.Equals(CharacterClass.RunicMage, StringComparison.OrdinalIgnoreCase))
                        .OrderBy(c => c).ToArray();
                    break;
                case "craft":
                    _activeService = "craft"; _craftScroll = 0; _craftIdx = -1; _craftQty = 1;
                    LoadCraftRecipes();
                    break;
                case "upgrade":
                    _activeService = "upgrade"; _upgradeScroll = 0; _upgradeIdx = -1;
                    LoadUpgradeItems();
                    break;
                case "talk":
                    _npcDialogFeedback      = "...";
                    _npcDialogFeedbackTimer = 1.5f;
                    break;
                case var s when s.StartsWith("quest_return:"):
                {
                    var active = _player.ActiveQuests.FirstOrDefault(q => q.Id == s["quest_return:".Length..]);
                    if (active != null) OpenQuestDialogue(active, isReturn: true);
                    break;
                }
                case var s when s.StartsWith("quest:"):
                {
                    var template = QuestManager.GetQuestById(s["quest:".Length..]);
                    if (template != null) OpenQuestDialogue(template, isReturn: false);
                    break;
                }
                default:
                    _npcDialogFeedback      = LF("mono.world.coming_soon", ServiceLabel(services[si]));
                    _npcDialogFeedbackTimer = 2f;
                    break;
            }
            break;
        }
    }

    private void HandleLearnJob()
    {
        if (_npcDialog == null) return;
        string jobId = _npcDialog.Data.MasterJobId ?? "";
        _runner.Run(_actions.SetActiveJobAsync(_npcDialog.Data.Id, jobId), r =>
        {
            if (r.Success)
            {
                var job = JobManager.GetById(jobId);
                string name = job?.Name?.Length > 0 ? job.Name : (char.ToUpper(jobId[0]) + jobId[1..]);
                NpcFeedback(LF("mono.world.job_active", name), 3f);
                return;
            }
            switch (r.Reason)
            {
                case "no_job":             NpcFeedback(L("mono.world.no_job"), 2f); break;
                case "job_already_active": NpcFeedback(L("mono.world.job_already"), 2f); break;
                case "job_cooldown":
                    int days = (int)JobManager.GetCooldownRemaining(_player).TotalDays + 1;
                    NpcFeedback(LF("mono.world.job_cooldown", days), 3f);
                    break;
                default:                   NpcFeedback(L("mono.world.no_job"), 2f); break;
            }
        });
    }

    private void NpcFeedback(string text, float seconds)
    {
        _npcDialogFeedback      = text;
        _npcDialogFeedbackTimer = seconds;
    }

    private void HandleSubPanelClick(Point pos)
    {
        switch (_activeService)
        {
            case "shop":    HandleShopClick(pos);    break;
            case "sell":    HandleSellClick(pos);    break;
            case "class":   HandleClassClick(pos);   break;
            case "craft":   HandleCraftClick(pos);   break;
            case "upgrade": HandleUpgradeClick(pos); break;
            case "quest":   HandleQuestClick(pos);   break;
        }
    }

    private void ScrollSubPanel(int delta)
    {
        if (_activeService == "shop")
            _shopScroll  = Math.Clamp(_shopScroll  + delta, 0, Math.Max(0, (_npcDialog?.Data.ItemRefs.Count  ?? 0) - 12));
        else if (_activeService == "sell")
            _sellScroll  = Math.Clamp(_sellScroll  + delta, 0, Math.Max(0, _player.Inventory.Items.Count - 12));
        else if (_activeService == "class")
            _classScroll = Math.Clamp(_classScroll + delta, 0, Math.Max(0, _classChoices.Length - 12));
        else if (_activeService == "craft")
            _craftScroll = Math.Clamp(_craftScroll + delta, 0, Math.Max(0, _craftRecipes.Length - 12));
        else if (_activeService == "upgrade")
            _upgradeScroll = Math.Clamp(_upgradeScroll + delta, 0, Math.Max(0, _upgradeItems.Length - 12));
    }

    private void LoadCraftRecipes(string? keepId = null)
    {
        string jobId = _npcDialog?.Data.MasterJobId ?? "blacksmith";
        int knowledge = JobXpService.GetLevel(JobManager.GetOrAdd(_player, jobId).KnowledgeXp);
        _craftRecipes = CraftingService.GetRecipes(_npcDialog!.Data.Id)
            .Where(r => r.RequiredKnowledgeLevel <= knowledge)
            .ToArray();

        _craftIdx = keepId != null
            ? Array.FindIndex(_craftRecipes, r => r.OutputId == keepId)
            : -1;
        if (_craftIdx < 0 && _craftRecipes.Length > 0) _craftIdx = 0;
        _craftQty = 1;
    }

    private void LoadUpgradeItems(string? keepId = null)
    {
        string category = _npcDialog?.Data.UpgradeCategory ?? "";
        _upgradeItems = _player.Inventory.Items.OfType<EquipmentItem>()
            .Where(e => e.UpgradeCategory == category)
            .ToArray();

        _upgradeIdx = keepId != null
            ? Array.FindIndex(_upgradeItems, e => e.Id == keepId)
            : -1;
        if (_upgradeIdx < 0 && _upgradeItems.Length > 0) _upgradeIdx = 0;
    }

    private int CraftMaxQuantity(CraftingRecipe recipe)
    {
        int max = int.MaxValue;
        foreach (var ing in recipe.Ingredients)
        {
            if (ing.Amount <= 0) continue;
            int owned = _player.Inventory.Items.Where(i => i.Id == ing.ItemId).Sum(i => i.StackSize);
            max = Math.Min(max, owned / ing.Amount);
        }
        return max == int.MaxValue ? 0 : max;
    }

    private void HandleCraftClick(Point pos)
    {
        const int W = 560, H = 400;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        const int listX = 10, listY = 52, listW = 248, rowH = 23, visRows = 12;
        int dx = px + listX + listW + 14;

        if (new Rectangle(px + W / 2 - 60, py + H - 46, 120, 36).Contains(pos)) { _activeService = ""; return; }

        for (int i = 0; i < visRows; i++)
        {
            int idx = _craftScroll + i;
            if (idx >= _craftRecipes.Length) break;
            if (new Rectangle(px + listX, py + listY + i * rowH, listW, rowH - 1).Contains(pos))
            { _craftIdx = idx; _craftQty = 1; return; }
        }

        if (_craftIdx < 0 || _craftIdx >= _craftRecipes.Length) return;
        var recipe = _craftRecipes[_craftIdx];
        int maxQty = CraftMaxQuantity(recipe);

        if (new Rectangle(dx, py + 250, 30, 30).Contains(pos)) { _craftQty = Math.Max(1, _craftQty - 1); return; }
        if (new Rectangle(dx + 100, py + 250, 30, 30).Contains(pos)) { _craftQty = maxQty > 0 ? Math.Min(maxQty, _craftQty + 1) : _craftQty; return; }
        if (new Rectangle(dx + 140, py + 250, 60, 30).Contains(pos)) { _craftQty = Math.Max(1, maxQty); return; }

        if (maxQty > 0 && _craftQty > 0 && new Rectangle(dx, py + 300, 120, 36).Contains(pos))
        {
            _runner.Run(_actions.CraftAsync(_npcDialog!.Data.Id, recipe.OutputId, _craftQty), r =>
            {
                NpcFeedback(r.Success
                    ? LF("mono.world.crafted", r.Amount, WorldDataService.Localize($"item.{recipe.OutputId}"))
                    : r.Reason switch
                    {
                        "missing_ingredients" => L("mono.world.not_enough_materials"),
                        "inventory_full"      => L("mono.world.inventory_full"),
                        _                     => L("mono.world.cannot_craft")
                    }, 2.5f);
                if (r.Success) LoadCraftRecipes(recipe.OutputId);
            });
        }
    }

    private void HandleUpgradeClick(Point pos)
    {
        const int W = 560, H = 400;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        const int listX = 10, listY = 52, listW = 248, rowH = 23, visRows = 12;
        int dx = px + listX + listW + 14;

        if (new Rectangle(px + W / 2 - 60, py + H - 46, 120, 36).Contains(pos)) { _activeService = ""; return; }

        for (int i = 0; i < visRows; i++)
        {
            int idx = _upgradeScroll + i;
            if (idx >= _upgradeItems.Length) break;
            if (new Rectangle(px + listX, py + listY + i * rowH, listW, rowH - 1).Contains(pos)) { _upgradeIdx = idx; return; }
        }

        if (_upgradeIdx < 0 || _upgradeIdx >= _upgradeItems.Length) return;
        var item = _upgradeItems[_upgradeIdx];

        if (new Rectangle(dx, py + 300, 120, 36).Contains(pos))
        {
            string currentId = item.Id;
            var itemRef = new ItemRef(item.Id, _player.Inventory.Items.IndexOf(item));
            _runner.Run(_actions.UpgradeAsync(_npcDialog!.Data.Id, itemRef), r =>
            {
                NpcFeedback(r.Success
                    ? LF("mono.world.upgraded", WorldDataService.Localize($"item.{currentId}"), r.UpgradeLevel)
                    : r.Reason switch
                    {
                        "knowledge_required" => L("mono.world.knowledge_low"),
                        "missing_materials"  => L("mono.world.not_enough_materials"),
                        _                    => L("mono.world.cannot_upgrade")
                    }, 2.5f);
                if (r.Success) LoadUpgradeItems(currentId);
            });
        }
    }

    /// <summary>
    /// FG1 follow-up: quests were jumping straight to the objective/reward summary panel,
    /// skipping the authored AcceptDialog/ReturnDialog conversation entirely. This walks those
    /// lines one at a time on the dedicated "talking screen" (DialogueOverlay) first — a quest
    /// with no authored lines (AcceptDialog/ReturnDialog empty) falls straight through to the
    /// summary panel exactly as before, via DialogueOverlay.Open's own empty-list fallback.
    /// </summary>
    private void OpenQuestDialogue(Quest quest, bool isReturn)
    {
        string npcName = _npcDialog?.DisplayName ?? "";
        var    lines   = isReturn ? quest.ReturnDialog : quest.AcceptDialog;
        string voiceCtx = $"{quest.Id}_{(isReturn ? "return" : "accept")}";

        _dialogueOverlay.Open(npcName, lines, voiceCtx,
            onFinished: () =>
            {
                _activeService = "quest";
                _questIsReturn = isReturn;
                _questTarget   = quest;
            });
    }

    private void HandleQuestClick(Point pos)
    {
        const int W = 460, H = 340;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;

        if (new Rectangle(px + W / 2 - 60, py + H - 46, 120, 36).Contains(pos))
        { _activeService = ""; _questTarget = null; return; }

        if (_questTarget == null) return;
        if (!new Rectangle(px + W - 150, py + H - 46, 130, 36).Contains(pos)) return;

        if (_questIsReturn) TurnInQuest(_questTarget);
        else                AcceptQuest(_questTarget);

        _activeService = "";
        _questTarget   = null;
    }

    /// <summary>Mirrors Console's OfferQuestAcceptance / Wpf's ExecuteQuestAction accept branch —
    /// <paramref name="template"/> is the shared quest definition (never mutated directly), so a
    /// fresh Clone() becomes the character's own progress-tracking instance.</summary>
    private void AcceptQuest(Quest template)
    {
        if (_player.ActiveQuests.Any(q => q.Id == template.Id)) return;

        string name = WorldDataService.Localize(template.Name);
        _runner.Run(_actions.AcceptQuestAsync(template.Id), r =>
        {
            if (r.Success) AudioService.Play(Sfx.QuestAccept, 0.7f);
            NpcFeedback(r.Success ? LF("mono.world.quest_accepted", name) : L("mono.world.quest_not_acceptable"), 3f);
        });
    }

    /// <summary>Mirrors Console's OfferQuestReturns / Wpf's ExecuteQuestAction return branch.
    /// The backend re-verifies the objectives before paying out, as the server does.</summary>
    private void TurnInQuest(Quest active)
    {
        string name = WorldDataService.Localize(active.Name);
        _runner.Run(_actions.TurnInQuestAsync(active.Id), r =>
        {
            if (r.Success) AudioService.Play(Sfx.QuestComplete, 0.7f);
            NpcFeedback(r.Success ? LF("mono.world.quest_turned_in", name)
                      : r.Reason == "objectives_not_met" ? L("mono.world.quest_not_done")
                      : r.Reason == "rewards_dont_fit"   ? L("mono.world.quest_rewards_dont_fit")
                      : L("mono.world.quest_not_acceptable"), 3f);
        });
    }

    private void HandleShopClick(Point pos)
    {
        const int W = 560, H = 400;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        const int listX = 10, listY = 52, listW = 248, rowH = 23, visRows = 12;
        int dx = px + listX + listW + 14;

        if (new Rectangle(px + W / 2 - 60, py + H - 46, 120, 36).Contains(pos)) { _activeService = ""; return; }

        var items = _npcDialog!.Data.ItemRefs;
        for (int i = 0; i < visRows; i++)
        {
            int idx = _shopScroll + i;
            if (idx >= items.Count) break;
            if (new Rectangle(px + listX, py + listY + i * rowH, listW, rowH - 1).Contains(pos)) { _shopItemIdx = idx; return; }
        }

        if (_shopItemIdx >= 0 && _shopItemIdx < items.Count
            && new Rectangle(dx, py + 300, 120, 36).Contains(pos))
        {
            _runner.Run(_actions.BuyAsync(_npcDialog.Data.Id, items[_shopItemIdx].Id, 1), r =>
                NpcFeedback(r.Success ? PlayCoins(L("mono.world.purchased")) : r.Reason switch
                {
                    "not_enough_money" => L("mono.world.not_enough_money"),
                    "inventory_full"   => L("mono.world.inventory_full"),
                    _                  => L("mono.world.cannot_purchase")
                }, 2.5f));
        }
    }

    private void HandleSellClick(Point pos)
    {
        const int W = 560, H = 400;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        const int listX = 10, listY = 52, listW = 248, rowH = 23, visRows = 12;
        int dx = px + listX + listW + 14;

        if (new Rectangle(px + W / 2 - 60, py + H - 46, 120, 36).Contains(pos)) { _activeService = ""; return; }

        var items = _player.Inventory.Items;
        for (int i = 0; i < visRows; i++)
        {
            int idx = _sellScroll + i;
            if (idx >= items.Count) break;
            if (new Rectangle(px + listX, py + listY + i * rowH, listW, rowH - 1).Contains(pos)) { _sellItemIdx = idx; return; }
        }

        if (_sellItemIdx >= 0 && _sellItemIdx < items.Count)
        {
            var item    = items[_sellItemIdx];
            var itemRef = new ItemRef(item.Id, _sellItemIdx);
            // Sell 1, or Sell All of the stack
            bool sellOne = new Rectangle(dx, py + 296, 110, 34).Contains(pos);
            bool sellAll = !sellOne && item.StackSize > 1 && new Rectangle(dx + 118, py + 296, 110, 34).Contains(pos);
            if (sellOne || sellAll)
            {
                int qty = sellOne ? 1 : item.StackSize;
                _runner.Run(_actions.SellAsync(_npcDialog!.Data.Id, itemRef, qty), r =>
                {
                    NpcFeedback(!r.Success ? L("mono.world.cannot_sell")
                              : sellOne    ? PlayCoins(LF("mono.world.sold", r.TotalGain))
                              :              PlayCoins(LF("mono.world.sold_all", r.TotalGain)), 2.5f);
                    _sellItemIdx = Math.Min(_sellItemIdx, Math.Max(0, _player.Inventory.Items.Count - 1));
                });
            }
        }
    }

    private void HandleClassClick(Point pos)
    {
        const int W = 560, H = 400;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        const int listX = 10, listY = 52, listW = 248, rowH = 23, visRows = 12;
        int dx = px + listX + listW + 14;

        if (new Rectangle(px + W / 2 - 60, py + H - 46, 120, 36).Contains(pos)) { _activeService = ""; return; }

        for (int i = 0; i < visRows; i++)
        {
            int idx = _classScroll + i;
            if (idx >= _classChoices.Length) break;
            if (new Rectangle(px + listX, py + listY + i * rowH, listW, rowH - 1).Contains(pos)) { _classIdx = idx; return; }
        }

        if (_classIdx >= 0 && _classIdx < _classChoices.Length)
        {
            string selCls = _classChoices[_classIdx];
            bool isSame   = selCls.Equals(_player.Class, StringComparison.OrdinalIgnoreCase);
            if (!isSame && new Rectangle(dx, py + H - 94, 160, 36).Contains(pos))
            {
                _runner.Run(_actions.ChangeClassAsync(_npcDialog!.Data.Id, selCls), r =>
                    NpcFeedback(r.Success ? LF("mono.world.class_changed", selCls)
                              : r.Reason == "class_cooldown"
                                  ? LF("mono.world.class_cooldown", (int)ClassManager.GetClassChangeCooldownRemaining(_player).TotalDays + 1)
                                  : L("mono.world.cannot_change_class"), 3f));
            }
        }
    }

    private void DrawNpcDialog(SpriteBatch sb)
    {
        if (_npcDialog == null) return;
        // The quest talking screen takes over the scene on its own (see _dialogueOverlay.Draw in
        // Draw()) — hide the button panel underneath instead of layering it behind the dialogue box.
        if (_dialogueOverlay.IsOpen) return;
        if (_activeService == "shop")    { DrawShopPanel(sb);    return; }
        if (_activeService == "sell")    { DrawSellPanel(sb);    return; }
        if (_activeService == "class")   { DrawClassPanel(sb);   return; }
        if (_activeService == "craft")   { DrawCraftPanel(sb);   return; }
        if (_activeService == "upgrade") { DrawUpgradePanel(sb); return; }
        if (_activeService == "quest")   { DrawQuestPanel(sb);   return; }

        const int panW = 460, panH = 320;
        int px = (_sw - panW) / 2;
        int py = (_sh - panH) / 2;

        // Backdrop
        Gfx.Rect(sb, 0, 0, _sw, _sh, new Color(0, 0, 0, 120));
        Gfx.Rect(sb, px, py, panW, panH, Theme.PanelBg);
        Gfx.Border(sb, new Rectangle(px, py, panW, panH), Theme.Gold);

        // NPC name
        var  nSz = Assets.FontMedium.MeasureString(_npcDialog.DisplayName);
        Gfx.Text(sb, Assets.FontMedium, _npcDialog.DisplayName,
            new Vector2(px + (panW - nSz.X) / 2f, py + 12), Theme.GoldSoft);

        Gfx.Rect(sb, px + 20, py + 48, panW - 40, 1, Theme.Gold * 0.35f);

        // Description (word-wrap to ~panW-50 px)
        string desc = _npcDialog.Description.Length > 0
            ? _npcDialog.Description
            : L("mono.world.nothing_to_say");
        DrawWrapped(sb, Assets.FontSmall, desc, px + 24, py + 56, panW - 48, Theme.Foreground);

        // Feedback message
        if (_npcDialogFeedbackTimer > 0f)
        {
            float alpha = MathHelper.Clamp(_npcDialogFeedbackTimer, 0f, 1f);
            var fSz = Assets.FontSmall.MeasureString(_npcDialogFeedback);
            Gfx.Text(sb, Assets.FontSmall, _npcDialogFeedback,
                new Vector2(px + (panW - fSz.X) / 2f, py + 150),
                new Color(100, 220, 130) * alpha);
        }

        Gfx.Rect(sb, px + 20, py + 178, panW - 40, 1, Theme.Gold * 0.25f);

        // Service buttons
        var services = BuildServiceIds(_npcDialog);
        int btnW = 130, btnH = 38, btnGap = 8;
        int totalBtns = services.Count;
        int rowStartX = px + (panW - (totalBtns * (btnW + btnGap) - btnGap)) / 2;
        int btnY = py + 188;
        var hover = Mouse.GetState().Position;

        for (int si = 0; si < services.Count; si++)
        {
            var r    = new Rectangle(rowStartX + si * (btnW + btnGap), btnY, btnW, btnH);
            bool ov  = r.Contains(hover);
            Gfx.Rect(sb, r, ov ? Theme.NavHover : Theme.PanelDark);
            Gfx.Border(sb, r, Theme.Gold * (ov ? 0.85f : 0.35f));
            Gfx.TextCentered(sb, Assets.FontSmall, ServiceLabel(services[si]), r,
                ov ? Theme.GoldSoft : Theme.Foreground);
        }

        // Close button
        var closeR = new Rectangle(px + panW / 2 - 60, py + panH - 58, 120, 42);
        bool cov = closeR.Contains(hover);
        Gfx.Rect(sb, closeR, cov ? Theme.NavHover : Theme.PanelDark);
        Gfx.Border(sb, closeR, Theme.Gold * (cov ? 0.85f : 0.4f));
        Gfx.TextCentered(sb, Assets.FontNormal, L("mono.common.close"), closeR,
            cov ? Theme.GoldSoft : Theme.ForegroundDim);

        // ESC hint
        Gfx.Text(sb, Assets.FontSmall, L("mono.world.esc_close"),
            new Vector2(px + 10, py + panH - 18), Theme.ForegroundDim * 0.6f);
    }
}
