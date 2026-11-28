using Myria.Lib.Core.Entities;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.Items;
using Myria.Lib.Core.Services.Builder;
using Myria.Lib.Core.Systems.Enums;
using Myria.Mono.Lib.Actions;
using Myria.Mono.Lib.Trading;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// MP5: the trade rules the Mono realm runs. Unlike the classic realm, which rebuilds traded items
/// from their id, equipment changes hands as the piece itself (upgrades and quality kept).
/// Real game data: iron_sword (equipment), beast_fang (a stackable material).
/// </summary>
[Collection("GameData")]
public class TradeRulesTests
{
    private const string Sword = "iron_sword";
    private const string Fang  = "beast_fang";

    private readonly Character _alice = new("Alice", new Stats()) { Class = CharacterClass.Knight };
    private readonly Character _bob   = new("Bob", new Stats()) { Class = CharacterClass.Knight };

    private static EquipmentItem NewSword(int upgrade = 0, float quality = 1f)
    {
        var s = (EquipmentItem)ItemFactory.CreateItem(Sword)!;
        s.UpgradeLevel = upgrade;
        s.CraftQuality = quality;
        return s;
    }

    private static Item Fangs(int count)
    {
        var f = ItemFactory.CreateItem(Fang)!;
        f.StackSize = count;
        return f;
    }

    private static TradeOffer Offer(Character c, params (ItemRef Item, int Qty)[] lines)
    {
        var offer = new TradeOffer();
        foreach (var (item, qty) in lines)
        {
            var (line, error) = TradeRules.Line(c, offer, item, qty);
            Assert.Null(error);
            TradeRules.Add(offer, line!);
        }
        return offer;
    }

    private static void Fill(Character c)
    {
        for (int i = c.Inventory.Items.Count; i < c.Inventory.Capacity; i++)
            c.Inventory.Items.Add(new MaterialItem { Id = $"filler_{i}", Name = $"Filler {i}" });
    }

    [Fact]
    public void Equipment_ChangesHandsAsThePiece_KeepingItsUpgradeAndQuality()
    {
        var plain = NewSword();
        var good  = NewSword(upgrade: 4, quality: 1.8f);
        _alice.Inventory.AddItem(plain, _alice);
        _alice.Inventory.AddItem(good, _alice);

        var offer = Offer(_alice, (new ItemRef(Sword, _alice.Inventory.Items.IndexOf(good)), 1));
        Assert.Same(good, offer.Lines[0].Piece);
        Assert.Null(TradeRules.Problem(_alice, offer, _bob, new TradeOffer()));
        TradeRules.Execute(_alice, offer, _bob, new TradeOffer());

        Assert.Same(good, Assert.Single(_bob.Inventory.Items));
        Assert.Equal((4, 1.8f), (good.UpgradeLevel, good.CraftQuality));
        Assert.Same(plain, Assert.Single(_alice.Inventory.Items));    // the other sword stays
    }

    [Fact]
    public void OfferingTheSameSwordIdTwice_TakesTheNextPiece_ThenRefuses()
    {
        _alice.Inventory.AddItem(NewSword(), _alice);
        _alice.Inventory.AddItem(NewSword(2), _alice);
        var offer = Offer(_alice, (new ItemRef(Sword, 0), 1), (new ItemRef(Sword, 0), 1));
        Assert.Equal(2, offer.Lines.Select(l => l.Piece).Distinct().Count());

        Assert.Equal(TradeRules.AlreadyOffered, TradeRules.Line(_alice, offer, new ItemRef(Sword, 0), 1).Error);
    }

    [Fact]
    public void Stackables_SplitOff_MergeIntoOneLine_AndCantExceedWhatIsHeld()
    {
        _alice.Inventory.AddItem(Fangs(10), _alice);
        var offer = Offer(_alice, (new ItemRef(Fang, 0), 3), (new ItemRef(Fang, 0), 4));
        Assert.Equal(7, Assert.Single(offer.Lines).Quantity);
        Assert.Equal(TradeRules.NotEnough, TradeRules.Line(_alice, offer, new ItemRef(Fang, 0), 4).Error);
        Assert.Equal(TradeRules.NotOwned, TradeRules.Line(_alice, offer, new ItemRef("nothing", 0), 1).Error);

        TradeRules.Execute(_alice, offer, _bob, new TradeOffer());
        Assert.Equal(3, Assert.Single(_alice.Inventory.Items).StackSize);
        Assert.Equal((Fang, 7), (_bob.Inventory.Items[0].Id, _bob.Inventory.Items[0].StackSize));
    }

    [Fact]
    public void Gold_Moves1To1_AndAFullPurseRefuses()
    {
        _alice.Money.SetBalance(5_000);
        _bob.Money.SetBalance(1_000);
        var gold = new TradeOffer { Gold = 2_000 };
        Assert.Null(TradeRules.Problem(_alice, gold, _bob, new TradeOffer()));
        TradeRules.Execute(_alice, gold, _bob, new TradeOffer());
        Assert.Equal((3_000L, 3_000L), (_alice.Money.Balance.BronzeTotal, _bob.Money.Balance.BronzeTotal));

        Assert.Equal(TradeRules.GoldNotOwned, TradeRules.Problem(_alice, new TradeOffer { Gold = 9_999 }, _bob, new TradeOffer()));
        _bob.Money.SetBalance(_bob.Money.Capacity);
        Assert.Equal(TradeRules.GoldCapacity, TradeRules.Problem(_alice, new TradeOffer { Gold = 1 }, _bob, new TradeOffer()));
    }

    [Fact]
    public void FullBags_Refuse_UnlessTheReceiverGivesAPieceAwayInTheSameTrade()
    {
        _alice.Inventory.AddItem(NewSword(1), _alice);
        var fromAlice = Offer(_alice, (new ItemRef(Sword, 0), 1));
        _bob.Inventory.AddItem(NewSword(), _bob);
        Fill(_bob);
        Assert.Equal(TradeRules.InventoryFull, TradeRules.Problem(_alice, fromAlice, _bob, new TradeOffer()));

        var fromBob = Offer(_bob, (new ItemRef(Sword, 0), 1));   // a swap: Bob's sword frees the slot
        Assert.Null(TradeRules.Problem(_alice, fromAlice, _bob, fromBob));
        TradeRules.Execute(_alice, fromAlice, _bob, fromBob);
        Assert.Contains(_bob.Inventory.Items, i => i is EquipmentItem { UpgradeLevel: 1 });
        Assert.Contains(_alice.Inventory.Items, i => i is EquipmentItem { UpgradeLevel: 0 });
    }

    [Fact]
    public void AnOfferedItemThatIsGone_StopsTheTrade()
    {
        var sword = NewSword();
        _alice.Inventory.AddItem(sword, _alice);
        _alice.Inventory.AddItem(Fangs(5), _alice);
        var offer = Offer(_alice, (new ItemRef(Sword, 0), 1));
        _alice.Inventory.RemoveItem(sword);                        // sold or equipped meanwhile
        Assert.Equal(TradeRules.ItemGone, TradeRules.Problem(_alice, offer, _bob, new TradeOffer()));

        var fangs = Offer(_alice, (new ItemRef(Fang, 0), 5));
        _alice.Inventory.Items[0].StackSize = 2;
        Assert.Equal(TradeRules.ItemGone, TradeRules.Problem(_alice, fangs, _bob, new TradeOffer()));
    }
}
