using Myria.Mono.Lib.Actions;
using Myria.Lib.Core.Entities;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.Items;
using Myria.Lib.Core.Entities.NPCs;
using Myria.Lib.Core.Services.Builder;
using Myria.Lib.Core.Services.Manager;
using Myria.Lib.Core.Systems.Enums;
using Myria.Mono.Actions;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// The offline action backend (WorldScreen refactor, slice 1). Pins the server-equivalent rules
/// it applies (NPC must be here, objectives re-verified, pay-or-nothing) and the item-reference
/// handling that keeps offline play correct when two items share an id.
/// Uses the real game data: smith_default sells iron_sword (350 bronze, Knight/Barbarian/Fighter).
/// </summary>
[Collection("GameData")]
public class LocalGameActionsTests
{
    private const string Smith = "smith_default";
    private const string Sword = "iron_sword";

    private readonly Character _player = new("ActionsTest", new Stats()) { Class = CharacterClass.Knight };
    private bool _npcHere = true;
    private int? _room = 1;

    private bool _inCombat;

    private DateTime _now = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
    private LocalGameActions Actions => new(_player, () => _room, _ => _npcHere, () => _inCombat, () => _now);

    [Fact]
    public async Task Gear_CantBeChanged_InAFight_OrWhileDead()
    {
        var sword = NewSword();
        _player.Inventory.AddItem(sword, _player);
        _inCombat = true;
        Assert.Equal("in_combat", (await Actions.EquipAsync(new ItemRef(Sword))).Reason);
        _inCombat = false;
        _player.CurrentHealth = 0;
        Assert.Equal("dead", (await Actions.EquipAsync(new ItemRef(Sword))).Reason);
        _player.CurrentHealth = _player.MaxHealth;
        Assert.True((await Actions.EquipAsync(new ItemRef(Sword))).Success);
        _inCombat = true;
        Assert.Equal("in_combat", (await Actions.UnequipAsync(EquipmentType.Weapon)).Reason);
        Assert.Same(sword, _player.WeaponSlot);
    }

[Fact]
    public async Task Equip_IntoAChosenSlot_AsWhenDroppedOnIt_AndNotIntoAWrongOne()
    {
        var ring = (EquipmentItem)ItemFactory.CreateItem("imbued_ring")!;
        _player.Inventory.AddItem(ring, _player);
        Assert.Equal("wrong_slot", (await Actions.EquipAsync(new ItemRef("imbued_ring"), EquipmentType.Weapon)).Reason);

        string third = EquipmentType.RingSlot(3);
        Assert.True((await Actions.EquipAsync(new ItemRef("imbued_ring"), third)).Success);
        Assert.Same(ring, _player.InSlot(third));
    }

    [Fact]
    public async Task UseItem_DrinksOnePotion_InAFightOneEveryOtherTurn_NotWhileDead()
    {
        var potions = ItemFactory.CreateItem("t1_healing_potion")!;
        potions.StackSize = 5;
        _player.Inventory.AddItem(potions, _player);
        _player.CurrentHealth = 1;
        int Left() => _player.Inventory.Items.Where(i => i.Id == "t1_healing_potion").Sum(i => i.StackSize);

        Assert.True((await Actions.UseItemAsync(new ItemRef("t1_healing_potion"))).Success);
        Assert.True(_player.CurrentHealth > 1);
        Assert.True((await Actions.UseItemAsync(new ItemRef("t1_healing_potion"))).Success);   // no wait outside a fight
        Assert.Equal(3, Left());

        // In a fight (Wpf's rule): one, then wait two turns' worth of seconds for the next.
        _inCombat = true;
        Assert.True((await Actions.UseItemAsync(new ItemRef("t1_healing_potion"))).Success);
        Assert.Equal("item_cooldown", (await Actions.UseItemAsync(new ItemRef("t1_healing_potion"))).Reason);
        _now = _now.AddSeconds(CharacterActions.ItemCooldownSeconds);
        Assert.True((await Actions.UseItemAsync(new ItemRef("t1_healing_potion"))).Success);
        Assert.Equal(1, Left());

        _player.CurrentHealth = 0;
        Assert.Equal("dead", (await Actions.UseItemAsync(new ItemRef("t1_healing_potion"))).Reason);
        _player.CurrentHealth = _player.MaxHealth;
        Assert.Equal("not_usable", (await Actions.UseItemAsync(new ItemRef(Sword))).Reason);
    }

    private EquipmentItem NewSword(int upgradeLevel = 0)
    {
        var s = (EquipmentItem)ItemFactory.CreateItem(Sword)!;
        s.UpgradeLevel = upgradeLevel;
        // No MaxStackSize workaround needed any more: equipment no longer stacks (MONO-001,
        // fixed in Lib by the v03 session), so two copies stay two items.
        return s;
    }

    private static T Run<T>(Task<T> t)
    {
        Assert.True(t.IsCompleted, "the local backend must complete synchronously");
        return t.Result;
    }

    // ── NPC presence (every NPC service) ──────────────────────────────────────

    [Fact]
    public void NpcServices_RequireTheNpcToBeHere()
    {
        _npcHere = false;
        _player.Money.TryAdd(10_000);
        _player.Inventory.AddItem(NewSword(), _player);

        Assert.Equal("npc_not_here", Run(Actions.BuyAsync(Smith, Sword, 1)).Reason);
        Assert.Equal("npc_not_here", Run(Actions.SellAsync(Smith, new ItemRef(Sword, 0), 1)).Reason);
        Assert.Equal("npc_not_here", Run(Actions.CraftAsync(Smith, Sword, 1)).Reason);
        Assert.Equal("npc_not_here", Run(Actions.UpgradeAsync(Smith, new ItemRef(Sword, 0))).Reason);
        Assert.Equal("npc_not_here", Run(Actions.ChangeClassAsync(Smith, CharacterClass.Fighter)).Reason);
        Assert.Equal("npc_not_here", Run(Actions.SetActiveJobAsync(Smith, "blacksmith")).Reason);

        Assert.Equal(10_000, _player.Money.Balance.BronzeTotal); // nothing happened
        Assert.Single(_player.Inventory.Items);
    }

    // ── Buying ────────────────────────────────────────────────────────────────

    [Fact]
    public void Buy_PaysAndAddsTheItem()
    {
        // The price comes from Lib's item data (rebalanced on v0.3), not a fixed number.
        long price = ItemFactory.CreateItem(Sword)!.BuyPrice;
        _player.Money.TryAdd(price + 650);

        var r = Run(Actions.BuyAsync(Smith, Sword, 1));

        Assert.True(r.Success);
        Assert.Equal(price, r.TotalCost);
        Assert.Equal(650, _player.Money.Balance.BronzeTotal);
        Assert.Contains(_player.Inventory.Items, i => i.Id == Sword);
    }

    [Fact]
    public void Buy_ItemTheNpcDoesNotSell_IsRefused()
    {
        _player.Money.TryAdd(1_000_000);
        Assert.Equal("item_not_sold", Run(Actions.BuyAsync(Smith, "t1_healing_potion", 1)).Reason);
        Assert.Empty(_player.Inventory.Items);
    }

    [Fact]
    public void Buy_NotEnoughMoney_ChangesNothing()
    {
        _player.Money.TryAdd(100);
        Assert.Equal("not_enough_money", Run(Actions.BuyAsync(Smith, Sword, 1)).Reason);
        Assert.Equal(100, _player.Money.Balance.BronzeTotal);
        Assert.Empty(_player.Inventory.Items);
    }

    [Fact]
    public void Buy_InventoryFull_RefundsAndAddsNothing()
    {
        _player.Money.TryAdd(1_000);
        while (_player.Inventory.AddItem(NewSword(), _player)) { } // fill every slot
        int count = _player.Inventory.Items.Count;

        Assert.Equal("inventory_full", Run(Actions.BuyAsync(Smith, Sword, 1)).Reason);
        Assert.Equal(1_000, _player.Money.Balance.BronzeTotal);
        Assert.Equal(count, _player.Inventory.Items.Count);
    }

    // ── Selling ───────────────────────────────────────────────────────────────

    [Fact]
    public void Sell_UsesTheHintedCopy_WhenIdsAreShared()
    {
        var plain    = NewSword(0);
        var upgraded = NewSword(3);
        _player.Inventory.AddItem(plain, _player);
        _player.Inventory.AddItem(upgraded, _player);
        int idx = _player.Inventory.Items.IndexOf(plain);

        Assert.True(Run(Actions.SellAsync(Smith, new ItemRef(Sword, idx), 1)).Success);

        Assert.Same(upgraded, Assert.Single(_player.Inventory.Items)); // the +3 is kept
    }

    [Fact]
    public void Sell_StaleHint_FallsBackToFirstItemWithTheId()
    {
        _player.Inventory.AddItem(NewSword(), _player);
        Assert.True(Run(Actions.SellAsync(Smith, new ItemRef(Sword, 99), 1)).Success);
        Assert.Empty(_player.Inventory.Items);
    }

    [Fact]
    public void Sell_WhenPurseCannotHoldThePayment_KeepsTheItem()
    {
        // Lib's Npc.SellItem removed the item and silently dropped the payment in this case.
        _player.Inventory.AddItem(NewSword(), _player);
        _player.Money.Capacity = 0;

        Assert.Equal("money_full", Run(Actions.SellAsync(Smith, new ItemRef(Sword, 0), 1)).Reason);
        Assert.Single(_player.Inventory.Items);
    }

    [Fact]
    public void Sell_MoreThanOwned_IsRefused()
    {
        _player.Inventory.AddItem(NewSword(), _player);
        Assert.Equal("not_enough_amount", Run(Actions.SellAsync(Smith, new ItemRef(Sword, 0), 2)).Reason);
        Assert.Equal("not_owned", Run(Actions.SellAsync(Smith, new ItemRef("no_such_item", 0), 1)).Reason);
    }

    // ── Equipment ─────────────────────────────────────────────────────────────

    [Fact]
    public void Equip_UsesTheHintedCopy_AndReturnsTheDisplacedItem()
    {
        var plain    = NewSword(0);
        var upgraded = NewSword(3);
        _player.Inventory.AddItem(plain, _player);
        _player.Inventory.AddItem(upgraded, _player);

        Assert.True(Run(Actions.EquipAsync(new ItemRef(Sword, _player.Inventory.Items.IndexOf(upgraded)))).Success);
        Assert.Same(upgraded, _player.WeaponSlot);

        Assert.True(Run(Actions.EquipAsync(new ItemRef(Sword, _player.Inventory.Items.IndexOf(plain)))).Success);
        Assert.Same(plain, _player.WeaponSlot);
        Assert.Same(upgraded, Assert.Single(_player.Inventory.Items));
    }

    [Fact]
    public void Equip_WrongClass_IsRefused()
    {
        _player.Class = CharacterClass.ElementalMage;
        _player.Inventory.AddItem(NewSword(), _player);

        Assert.Equal("wrong_class", Run(Actions.EquipAsync(new ItemRef(Sword, 0))).Reason);
        Assert.Null(_player.WeaponSlot);
    }

    [Fact]
    public void Equip_BelowTheItemsLevel_IsRefusedAsSuch()
    {
        var sword = NewSword();
        sword.RequiredLevel = _player.Level + 1;   // v0.3: gear has a required level
        _player.Inventory.AddItem(sword, _player);

        Assert.Equal("level_too_low", Run(Actions.EquipAsync(new ItemRef(Sword, 0))).Reason);
        Assert.Null(_player.WeaponSlot);
    }

    [Fact]
    public void Unequip_InventoryFull_KeepsTheItemEquipped()
    {
        var worn = NewSword();
        _player.WeaponSlot = worn;
        while (_player.Inventory.AddItem(NewSword(), _player)) { }

        Assert.Equal("inventory_full", Run(Actions.UnequipAsync(EquipmentType.Weapon)).Reason);
        Assert.Same(worn, _player.WeaponSlot);
    }

    [Fact]
    public void Unequip_MovesTheItemToTheInventory()
    {
        var worn = NewSword();
        _player.WeaponSlot = worn;

        Assert.True(Run(Actions.UnequipAsync(EquipmentType.Weapon)).Success);
        Assert.Null(_player.WeaponSlot);
        Assert.Contains(worn, _player.Inventory.Items);
        Assert.Equal("slot_empty", Run(Actions.UnequipAsync(EquipmentType.Weapon)).Reason);
    }

    // ── Quests ────────────────────────────────────────────────────────────────

    private Quest KillQuest() =>
        QuestManager.GetAvailableForCharacter(_player).First(q => q.RequiredKills.Count > 0 && !q.IsDynamic);

    [Fact]
    public void TurnIn_UnfinishedObjectives_GrantsNothing()
    {
        var quest = QuestManager.StartQuest(_player, KillQuest());
        long xp = _player.Experience;
        long money = _player.Money.Balance.BronzeTotal;

        Assert.Equal("objectives_not_met", Run(Actions.TurnInQuestAsync(quest.Id)).Reason);
        Assert.Equal(xp, _player.Experience);
        Assert.Equal(money, _player.Money.Balance.BronzeTotal);
        Assert.Contains(quest, _player.ActiveQuests);
    }

    /// <summary>A delivery quest built here (no giver/return NPC, so "here" is always true).</summary>
    private Quest DeliveryQuest(int amount, int rewardGold = 0) => QuestManager.StartQuest(_player, new Quest
    {
        Id = "test_delivery", Name = "test", RequiredItems = new() { ["iron_ore"] = amount },
        RewardXp = 10, RewardGold = rewardGold,
    });

    private int Ore() => _player.Inventory.Items.Where(i => i.Id == "iron_ore").Sum(i => i.StackSize);

    [Fact]
    public void TurnIn_TakesTheDeliveredItems_AndOnlyThoseNeeded()
    {
        var ore = ItemFactory.CreateItem("iron_ore", 5)!;
        _player.Inventory.AddItem(ore, _player);
        var quest = DeliveryQuest(3);
        long xp = _player.Experience;

        Assert.True(Run(Actions.TurnInQuestAsync(quest.Id)).Success);
        Assert.Equal(2, Ore());                                     // 5 - 3: the bag paid the delivery
        Assert.True(_player.Experience > xp || _player.Level > 1);
    }

    [Fact]
    public void TurnIn_RewardsThatDontFit_RefuseTheHandIn_AndKeepTheItems()
    {
        _player.Inventory.AddItem(ItemFactory.CreateItem("iron_ore", 3)!, _player);
        var quest = DeliveryQuest(3, rewardGold: 100);
        _player.Money.Capacity = _player.Money.Balance.BronzeTotal;   // the purse is full

        Assert.Equal("rewards_dont_fit", Run(Actions.TurnInQuestAsync(quest.Id)).Reason);
        Assert.Equal(3, Ore());
        Assert.Contains(quest, _player.ActiveQuests);
    }

    [Fact]
    public void TurnIn_QuestNotActive_IsRefused()
        => Assert.Equal("not_active", Run(Actions.TurnInQuestAsync(KillQuest().Id)).Reason);

    [Fact]
    public void Abandon_RemovesTheQuest_WhichCanBeTakenAgain()
    {
        var quest = KillQuest();
        Assert.True(Run(Actions.AcceptQuestAsync(quest.Id)).Success);

        Assert.True(Run(Actions.AbandonQuestAsync(quest.Id)).Success);
        Assert.DoesNotContain(_player.ActiveQuests, q => q.Id == quest.Id);
        Assert.Equal("not_active", Run(Actions.AbandonQuestAsync(quest.Id)).Reason);
        Assert.True(Run(Actions.AcceptQuestAsync(quest.Id)).Success);
    }

    [Fact]
    public void Accept_StartsTheQuest_OnlyOnce()
    {
        var quest = KillQuest();

        Assert.True(Run(Actions.AcceptQuestAsync(quest.Id)).Success);
        Assert.Contains(_player.ActiveQuests, q => q.Id == quest.Id);

        Assert.Equal("not_acceptable", Run(Actions.AcceptQuestAsync(quest.Id)).Reason);
        Assert.Single(_player.ActiveQuests, q => q.Id == quest.Id);
    }

    [Fact]
    public void Accept_GiverNotHere_IsRefused()
    {
        var quest = QuestManager.GetAvailableForCharacter(_player).First(q => !string.IsNullOrEmpty(q.GiverNpcId) && !q.IsDynamic);
        _npcHere = false;

        Assert.Equal("npc_not_here", Run(Actions.AcceptQuestAsync(quest.Id)).Reason);
        Assert.Empty(_player.ActiveQuests);
    }

    // ── Healing ───────────────────────────────────────────────────────────────

    private const string Healer = "healer_default";

    private void Wound()
    {
        _player.CurrentHealth = 1;
        _player.CurrentMana   = 0;
        Assert.True(_player.MaxHealth > 1, "test needs a character with more than 1 max HP");
    }

    [Fact]
    public void Heal_AtAHealer_RestoresHpAndMana()
    {
        Wound();
        var r = Run(Actions.HealAsync(Healer));

        Assert.True(r.Success);
        Assert.Equal(_player.MaxHealth, _player.CurrentHealth);
        Assert.Equal(_player.MaxMana, _player.CurrentMana);
        Assert.Equal(_player.MaxHealth, r.CharacterHp);
    }

    [Fact]
    public void Heal_InCombat_IsRefused()
    {
        // A06 F8 on the server: a free full restore mid-fight made dying practically impossible.
        Wound();
        _inCombat = true;

        Assert.Equal("in_combat", Run(Actions.HealAsync(Healer)).Reason);
        Assert.Equal(1, _player.CurrentHealth);
    }

    [Fact]
    public void Heal_AtANonHealer_OrWithNoNpcHere_IsRefused()
    {
        Wound();
        Assert.Equal("no_healer_here", Run(Actions.HealAsync(Smith)).Reason);
        _npcHere = false;
        Assert.Equal("no_healer_here", Run(Actions.HealAsync(Healer)).Reason);
        Assert.Equal(1, _player.CurrentHealth);
    }

    // ── Misc ──────────────────────────────────────────────────────────────────

    [Fact]
    public void Gather_WhileFightingOrDead_IsRefused()
    {
        _room = 1;
        _inCombat = true;
        Assert.Equal("in_combat", Run(Actions.GatherAsync(1)).Reason);
        _inCombat = false;
        _player.CurrentHealth = 0;
        Assert.Equal("dead", Run(Actions.GatherAsync(1)).Reason);
    }

    [Fact]
    public void Gather_InAnotherRoom_IsRefused()
    {
        _room = 1;
        Assert.Equal("wrong_room", Run(Actions.GatherAsync(2)).Reason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(LocalGameActions.MaxCraftBatch + 1)]
    public void Craft_OutOfRangeQuantity_IsRefused(int qty)
        => Assert.Equal("invalid_quantity", Run(Actions.CraftAsync(Smith, Sword, qty)).Reason);

    [Fact]
    public void Job_OnlyTheNpcsOwnJobCanBeTaken()
        => Assert.Equal("no_job", Run(Actions.SetActiveJobAsync(Smith, "leathersmith")).Reason);

    [Fact]
    public void ChangeClass_ToTheCurrentClass_IsRefused()
        => Assert.Equal("same_class", Run(Actions.ChangeClassAsync(Smith, CharacterClass.Knight)).Reason);
}
