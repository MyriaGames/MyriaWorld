using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.Items;
using Myria.Lib.Core.Entities.NPCs;
using Myria.Lib.Core.Models.Dto;
using Myria.Lib.Core.Services;
using Myria.Lib.Core.Services.Manager;
using Myria.Lib.Core.Systems.Enums;
using Myria.Mono.Services;

namespace Myria.Mono.Actions;

/// <summary>
/// Offline backend: applies actions to the local <see cref="Character"/> using the same
/// Myria.Lib.Core services and the same checks as the realm's GameHub, so moving to the online
/// backend changes who decides an outcome, not what the outcome is. Moved out of WorldScreen
/// (SERVER_MODEL.md prerequisite); where WorldScreen's old inline code was weaker than the
/// server, the server's rule is used (noted per method).
///
/// "Is this NPC here?" is asked through <paramref name="isNpcHere"/> rather than the server's
/// room-NPC-list check: Mono stands NPCs inside buildings that can sit on a neighbouring face,
/// so the room check could refuse an NPC the player is talking to. Mono's actual rule is
/// interaction range, which WorldScreen knows.
/// </summary>
/// <param name="isInCombat">Whether a fight is going on (Mono: a monster has aggroed the player).
/// Defaults to never, for callers that don't care.</param>
public sealed class LocalGameActions(Character player, Func<int?> currentRoomId, Func<string, bool> isNpcHere,
                                     Func<bool>? isInCombat = null)
    : IGameActions
{
    private readonly Func<bool> _isInCombat = isInCombat ?? (() => false);

    /// <summary>Same cap as GameHub.MaxCraftBatch (A06 F3: unbounded batches overflowed).</summary>
    public const int MaxCraftBatch = 10_000;

    // ── Gathering ─────────────────────────────────────────────────────────────

    public Task<GatherActionResult> GatherAsync(int roomId)
    {
        if (currentRoomId() != roomId) return Done(new GatherActionResult(false, "wrong_room", null, 0, 0, null));
        var room = WorldDataService.GetRoom(roomId);
        if (room == null) return Done(new GatherActionResult(false, "no_spots", null, 0, 0, null));

        var o = GatherService.Gather(player, room);
        return Done(o.Result switch
        {
            GatherResult.Success       => new GatherActionResult(true, null, o.ItemId, o.Amount, o.XpGranted, o.JobId),
            GatherResult.NoTool        => new GatherActionResult(false, "no_tool", null, 0, 0, null),
            GatherResult.SkillTooLow   => new GatherActionResult(false, "skill_too_low", null, 0, 0, null),
            GatherResult.InventoryFull => new GatherActionResult(false, "inventory_full", null, 0, 0, null),
            GatherResult.Depleted      => new GatherActionResult(false, "depleted", null, 0, 0, null, 0),
            _                          => new GatherActionResult(false, "no_spots", null, 0, 0, null),
        });
    }

    // ── Crafting / upgrading ──────────────────────────────────────────────────

    public Task<CraftActionResult> CraftAsync(string npcId, string recipeOutputId, int quantity)
    {
        if (quantity <= 0 || quantity > MaxCraftBatch) return Done(new CraftActionResult(false, "invalid_quantity", null, 0, 0, null));
        if (!TryNpcHere(npcId, out var npc))            return Done(new CraftActionResult(false, "npc_not_here", null, 0, 0, null));

        var o = CraftExecutionService.Craft(player, npc, recipeOutputId, quantity);
        return Done(new CraftActionResult(o.Success, o.Reason, o.ItemId, o.Amount, o.XpGranted, o.JobId));
    }

    public Task<UpgradeActionResult> UpgradeAsync(string npcId, ItemRef item)
    {
        if (!TryNpcHere(npcId, out var npc)) return Done(new UpgradeActionResult(false, "npc_not_here", null, 0, 0, null));
        if (Resolve(item) is not EquipmentItem eq)
            return Done(new UpgradeActionResult(false, "item_not_found", item.Id, 0, 0, null));

        var o = CraftExecutionService.Upgrade(player, npc, eq);
        return Done(new UpgradeActionResult(o.Success, o.Reason, o.ItemId, o.UpgradeLevel, o.XpGranted, o.JobId));
    }

    // ── NPC shop ──────────────────────────────────────────────────────────────

    /// <remarks>Kept on Lib's <c>Npc.BuyItem</c> (refunds when the item doesn't fit, and applies
    /// inventory expansions, which GameHub's version doesn't). The item must be one this NPC
    /// lists, as the server requires.</remarks>
    public Task<NpcShopBuyResult> BuyAsync(string npcId, string itemId, int quantity)
    {
        if (quantity <= 0)                   return Done(new NpcShopBuyResult(false, "invalid_quantity", 0, 0));
        if (!TryNpcHere(npcId, out var npc)) return Done(new NpcShopBuyResult(false, "npc_not_here", 0, 0));

        var listed = npc.ItemRefs.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.OrdinalIgnoreCase));
        if (listed == null) return Done(new NpcShopBuyResult(false, "item_not_sold", 0, 0));

        long totalCost = (long)listed.BuyPrice * quantity;
        var r = npc.BuyItem(player, listed, quantity);
        if (r.Success) return Done(new NpcShopBuyResult(true, null, totalCost, quantity));

        return Done(new NpcShopBuyResult(false, r.MessageKey switch
        {
            "npc.action.buy.notEnoughMoney" => "not_enough_money",
            "npc.action.buy.inventoryFull"  => "inventory_full",
            "npc.action.buy.itemNotFound"   => "invalid_item",
            "npc.action.amount.invalid"     => "invalid_quantity",
            _                               => "cannot_purchase",
        }, totalCost, quantity));
    }

    /// <remarks>Server logic, not Lib's <c>Npc.SellItem</c>: that one removes the item even when
    /// the purse can't hold the payment (GameHub fixed this as "items used to vanish unpaid").</remarks>
    public Task<NpcSellResult> SellAsync(string npcId, ItemRef item, int quantity)
    {
        if (quantity <= 0)          return Done(new NpcSellResult(false, "invalid_quantity", 0, 0));
        if (!TryNpcHere(npcId, out _)) return Done(new NpcSellResult(false, "npc_not_here", 0, 0));

        var inv = Resolve(item);
        if (inv == null)              return Done(new NpcSellResult(false, "not_owned", 0, 0));
        if (inv.StackSize < quantity) return Done(new NpcSellResult(false, "not_enough_amount", 0, 0));

        long totalGain = (long)JobManager.GetSellValue(inv, player) * quantity;
        if (!player.Money.CanHold(totalGain)) return Done(new NpcSellResult(false, "money_full", 0, 0));

        if (inv.StackSize == quantity) player.Inventory.RemoveItem(inv);
        else inv.StackSize -= quantity;
        player.Money.TryAdd(totalGain);

        return Done(new NpcSellResult(true, null, totalGain, quantity));
    }

    // ── Quests ────────────────────────────────────────────────────────────────

    /// <remarks>Server rules (A06 F5): all acceptance conditions plus the giver being here. The old
    /// inline code only checked "not already active".</remarks>
    public Task<GameActionResult> AcceptQuestAsync(string questId)
    {
        var quest = QuestManager.GetQuestById(questId);
        if (quest == null)                         return Done(GameActionResult.Fail("unknown_quest"));
        if (quest.IsDynamic)                       return Done(GameActionResult.Fail("dynamic_quest"));
        if (!QuestManager.IsAcceptable(quest, player)) return Done(GameActionResult.Fail("not_acceptable"));
        if (!string.IsNullOrEmpty(quest.GiverNpcId) && !isNpcHere(quest.GiverNpcId))
            return Done(GameActionResult.Fail("npc_not_here"));

        QuestManager.StartQuest(player, quest);
        return Done(GameActionResult.Ok);
    }

    /// <remarks>Server rules: the return NPC must be here and the objectives are re-verified
    /// (item counts recounted from the inventory) before any reward. The old inline code granted
    /// rewards for whatever quest instance it was handed.</remarks>
    public Task<GameActionResult> TurnInQuestAsync(string questId)
    {
        var active = player.ActiveQuests.FirstOrDefault(q => q.Id == questId);
        if (active == null) return Done(GameActionResult.Fail("not_active"));
        if (active.IsDynamic) return Done(GameActionResult.Fail("dynamic_quest")); // realm-only (v0.3 guild quests)
        if (!string.IsNullOrEmpty(active.ReturnNpcIdResolved) && !isNpcHere(active.ReturnNpcIdResolved))
            return Done(GameActionResult.Fail("npc_not_here"));

        QuestManager.UpdateItemProgress(player);
        if (!QuestManager.ObjectivesMet(active)) return Done(GameActionResult.Fail("objectives_not_met"));

        active.GrantRewards(player);
        if (active.IsRepeatable)
        {
            if (!player.RepeatableQuestRecords.TryGetValue(active.Id, out var rec))
            {
                rec = new RepeatRecord();
                player.RepeatableQuestRecords[active.Id] = rec;
            }
            if (rec.LastCompletionDate?.Date != DateTime.Today) rec.CompletionsToday = 0;
            rec.TimesCompleted++;
            rec.CompletionsToday++;
            rec.LastCompletionDate = DateTime.Now;
        }
        else
        {
            active.Status = QuestStatus.Returned;
            player.CompletedQuests.Add(active);
        }
        player.ActiveQuests.Remove(active);
        return Done(GameActionResult.Ok);
    }

    // ── Equipment ─────────────────────────────────────────────────────────────

    public Task<EquipItemResult> EquipAsync(ItemRef item)
    {
        if (Resolve(item) is not EquipmentItem eq) return Done(new EquipItemResult(false, "item_not_found"));
        if (!eq.IsUsableBy(player))               return Done(new EquipItemResult(false, "wrong_class"));

        EquipmentItem? displaced = GetSlot(eq.SlotType);
        player.Inventory.RemoveItem(eq);
        // Can't fail: removing the equipped item just freed a slot.
        if (displaced != null) player.Inventory.AddItem(displaced, player);
        SetSlot(eq.SlotType, eq);
        return Done(new EquipItemResult(true, null));
    }

    public Task<GameActionResult> UnequipAsync(string slot)
    {
        var item = GetSlot(slot);
        if (item == null) return Done(GameActionResult.Fail("slot_empty"));
        if (!player.Inventory.AddItem(item, player, "unequip")) return Done(GameActionResult.Fail("inventory_full"));
        SetSlot(slot, null);
        return Done(GameActionResult.Ok);
    }

    // ── Class / job ───────────────────────────────────────────────────────────

    public Task<GameActionResult> ChangeClassAsync(string npcId, string classId)
    {
        if (!TryNpcHere(npcId, out _)) return Done(GameActionResult.Fail("npc_not_here"));
        if (classId.Equals(player.Class, StringComparison.OrdinalIgnoreCase)) return Done(GameActionResult.Fail("same_class"));

        if (!ClassManager.SetClass(player, classId))
            return Done(GameActionResult.Fail(ClassManager.GetClassChangeCooldownRemaining(player) > TimeSpan.Zero
                ? "class_cooldown" : "cannot_change_class"));

        WorldDataService.PrepareCharacter(player); // rebuild the class's skill list
        return Done(GameActionResult.Ok);
    }

    public Task<GameActionResult> SetActiveJobAsync(string npcId, string jobId)
    {
        if (!TryNpcHere(npcId, out var npc)) return Done(GameActionResult.Fail("npc_not_here"));
        // Only the job this NPC masters can be taken up here.
        if (string.IsNullOrEmpty(jobId) || !string.Equals(npc.MasterJobId, jobId, StringComparison.OrdinalIgnoreCase))
            return Done(GameActionResult.Fail("no_job"));
        if (player.ActiveJobId == jobId)    return Done(GameActionResult.Fail("job_already_active"));
        if (!JobManager.CanChangeJob(player)) return Done(GameActionResult.Fail("job_cooldown"));

        return Done(JobManager.SetActiveJob(player, jobId) ? GameActionResult.Ok : GameActionResult.Fail("cannot_change_job"));
    }

    // ── Healing ───────────────────────────────────────────────────────────────

    /// <remarks>The server's rule is "a Healer-type NPC in the room". Locally the NPC must offer the
    /// "heal" service, which is what Mono shows the Heal button for. The in-combat refusal is new
    /// for Mono: the old inline code healed anywhere, any time.</remarks>
    public Task<HealActionResult> HealAsync(string npcId)
    {
        if (!TryNpcHere(npcId, out var npc) ||
            !(npc.Type == NpcType.Healer || npc.Services.Contains("heal", StringComparer.OrdinalIgnoreCase)))
            return Done(Vitals(false, "no_healer_here"));
        if (_isInCombat()) return Done(Vitals(false, "in_combat"));

        player.Heal(int.MaxValue, "Healer");
        player.RestoreMana(int.MaxValue, "Healer");
        return Done(Vitals(true, null));
    }

    private HealActionResult Vitals(bool ok, string? reason) =>
        new(ok, reason, player.CurrentHealth, player.MaxHealth, player.CurrentMana, player.MaxMana);

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static Task<T> Done<T>(T result) => Task.FromResult(result);

    private bool TryNpcHere(string npcId, out Npc npc)
    {
        npc = null!;
        return isNpcHere(npcId) && NpcService.TryGet(npcId, out npc) && npc != null;
    }

    /// <summary>The item at the hinted inventory index if it still has this id, else the first with the id.</summary>
    private Item? Resolve(ItemRef r)
    {
        var items = player.Inventory.Items;
        if (r.InventoryIndex >= 0 && r.InventoryIndex < items.Count && items[r.InventoryIndex].Id == r.Id)
            return items[r.InventoryIndex];
        return items.FirstOrDefault(i => i.Id == r.Id);
    }

    private EquipmentItem? GetSlot(string slot) => slot switch
    {
        EquipmentType.Weapon    => player.WeaponSlot,
        EquipmentType.Armor     => player.ArmorSlot,
        EquipmentType.Accessory => player.AccessorySlot,
        _                       => null,
    };

    private void SetSlot(string slot, EquipmentItem? item)
    {
        switch (slot)
        {
            case EquipmentType.Weapon:    player.WeaponSlot    = item; break;
            case EquipmentType.Armor:     player.ArmorSlot     = item; break;
            case EquipmentType.Accessory: player.AccessorySlot = item; break;
        }
    }
}
