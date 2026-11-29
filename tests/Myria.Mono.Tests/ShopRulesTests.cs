using System.Numerics;
using Myria.Lib.Core.Entities;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.Items;
using Myria.Lib.Core.Services;
using Myria.Lib.Core.Services.Builder;
using Myria.Lib.Core.Systems.Enums;
using Myria.Mono.Lib.Actions;
using Myria.Mono.Lib.Trading;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// MP6: the player shop rules the Mono realm runs (the classic realm's, but equipment keeps its
/// upgrades). Real game data: iron_sword (equipment), beast_fang (a stackable), merchant_seal.
/// </summary>
[Collection("GameData")]
public class ShopRulesTests
{
    private const string Sword = "iron_sword";
    private const string Fang  = "beast_fang";

    private readonly Character _owner = new("Olga", new Stats()) { Class = CharacterClass.Knight };
    private readonly Character _buyer = new("Bert", new Stats()) { Class = CharacterClass.Knight };
    private readonly PlayerShop _shop = new(roomId: 1, new Vector2(5, 5));

    private static EquipmentItem NewSword(int upgrade = 0)
    {
        var s = (EquipmentItem)ItemFactory.CreateItem(Sword)!;
        s.UpgradeLevel = upgrade;
        return s;
    }

    private static Item New(string id, int count)
    {
        var i = ItemFactory.CreateItem(id)!;
        i.StackSize = count;
        return i;
    }

    private static int Held(Character c, string id) => c.Inventory.Items.Where(i => i.Id == id).Sum(i => i.StackSize);

    private static void Fill(Character c)
    {
        for (int i = c.Inventory.Items.Count; i < c.Inventory.Capacity; i++)
            c.Inventory.Items.Add(new MaterialItem { Id = $"filler_{i}", Name = $"Filler {i}" });
    }

    [Fact]
    public void Stocking_MovesEquipmentAsThePiece_AndStackablesOntoOneLine_ThatKeepsItsPrice()
    {
        var sword = NewSword(upgrade: 3);
        _owner.Inventory.AddItem(sword, _owner);
        _owner.Inventory.AddItem(New(Fang, 10), _owner);

        Assert.Null(ShopRules.Deposit(_owner, _shop, new ItemRef(Sword), 1));
        Assert.Null(ShopRules.Deposit(_owner, _shop, new ItemRef(Fang), 4));
        Assert.Same(sword, _shop.Stock[0].Item);                         // the piece itself, +3 kept
        Assert.DoesNotContain(_owner.Inventory.Items, i => i.Id == Sword);
        Assert.Equal((4, 6), (_shop.Stock[1].Item.StackSize, Held(_owner, Fang)));

        Assert.Null(ShopRules.SetPrice(_shop, 1, Fang, 25));
        Assert.Null(ShopRules.Deposit(_owner, _shop, new ItemRef(Fang), 6));
        Assert.Equal(2, _shop.Stock.Count);                              // restocked onto the line
        Assert.Equal((10, 25L), (_shop.Stock[1].Item.StackSize, _shop.Stock[1].Price));

        Assert.Equal(ShopRules.NotOwned, ShopRules.Deposit(_owner, _shop, new ItemRef(Fang), 1));
    }

    [Fact]
    public void Stocking_MoreThanHeld_OrPastTheLineLimit_IsRefused()
    {
        _owner.Inventory.AddItem(New(Fang, 3), _owner);
        Assert.Equal(ShopRules.NotEnough, ShopRules.Deposit(_owner, _shop, new ItemRef(Fang), 4));
        Assert.Equal(3, Held(_owner, Fang));

        for (int i = 0; i < ShopRules.MaxLines; i++) _shop.Stock.Add(new ShopLine(new MaterialItem { Id = $"x{i}", Name = "X" }));
        Assert.Equal(ShopRules.StorageFull, ShopRules.Deposit(_owner, _shop, new ItemRef(Fang), 1));
    }

    [Fact]
    public void Prices_MustBeInRange_AndTheSealIsNeverForSale()
    {
        _shop.Stock.Add(new ShopLine(New(Fang, 2)));
        _shop.Stock.Add(new ShopLine(New(ShopRules.SealItemId, 1)));
        Assert.Equal(ShopRules.InvalidPrice, ShopRules.SetPrice(_shop, 0, Fang, 0));
        Assert.Equal(ShopRules.InvalidPrice, ShopRules.SetPrice(_shop, 0, Fang, ShopRules.MaxUnitPrice + 1));
        Assert.Equal(ShopRules.NotInStock, ShopRules.SetPrice(_shop, 0, Sword, 10));   // the line moved on
        Assert.Equal(ShopRules.SealNotListed, ShopRules.SetPrice(_shop, 1, ShopRules.SealItemId, 10));
        Assert.Null(ShopRules.SetPrice(_shop, 0, Fang, 10));
        Assert.Null(ShopRules.SetPrice(_shop, 0, Fang, null));
        Assert.Null(_shop.Stock[0].Price);
    }

    [Fact]
    public void Buying_PaysTheOwner_MovesTheGoods_AndAwayFromTheShopKeepsAFee()
    {
        _shop.Stock.Add(new ShopLine(New(Fang, 10), price: 1_000));
        _shop.Stock.Add(new ShopLine(NewSword(upgrade: 2), price: 50_000));
        _buyer.Money.TryAdd(100_000);

        var (sale, error) = ShopRules.Buy(_buyer, _owner, _shop, 0, Fang, 4, remote: false);
        Assert.Null(error);
        Assert.Equal((4_000L, 0L), (sale!.Total, sale.Fee));
        Assert.Equal(4, Held(_buyer, Fang));
        Assert.Equal(6, _shop.Stock[0].Item.StackSize);
        Assert.Equal(96_000, _buyer.Money.Balance.BronzeTotal);
        Assert.Equal(4_000, _owner.Money.Balance.BronzeTotal);

        (sale, error) = ShopRules.Buy(_buyer, _owner, _shop, 1, Sword, 1, remote: true);
        Assert.Null(error);
        Assert.Equal(1_000, sale!.Fee);                                    // 2 % kept back
        Assert.Equal(4_000 + 49_000, _owner.Money.Balance.BronzeTotal);
        var bought = Assert.Single(_buyer.Inventory.Items.OfType<EquipmentItem>());
        Assert.Equal(2, bought.UpgradeLevel);
        Assert.Single(_shop.Stock);                                        // the sword's line is gone
    }

    [Fact]
    public void Buying_IsRefused_WithoutListingMoneyOrRoom_AndChangesNothing()
    {
        _shop.Stock.Add(new ShopLine(New(Fang, 5), price: 1_000));
        _shop.Stock.Add(new ShopLine(New(ShopRules.SealItemId, 1)));
        _buyer.Money.TryAdd(2_000);

        Assert.Equal(ShopRules.NoListing, ShopRules.Buy(_buyer, _owner, _shop, 1, ShopRules.SealItemId, 1, false).Error);
        Assert.Equal(ShopRules.NotInStock, ShopRules.Buy(_buyer, _owner, _shop, 0, Fang, 6, false).Error);
        Assert.Equal(ShopRules.NotEnoughGold, ShopRules.Buy(_buyer, _owner, _shop, 0, Fang, 3, false).Error);
        Assert.Equal(ShopRules.OwnShop, ShopRules.Buy(_owner, _owner, _shop, 0, Fang, 1, false).Error);
        Fill(_buyer);
        Assert.Equal(ShopRules.InventoryFull, ShopRules.Buy(_buyer, _owner, _shop, 0, Fang, 1, false).Error);

        Assert.Equal(2_000, _buyer.Money.Balance.BronzeTotal);
        Assert.Equal(5, _shop.Stock[0].Item.StackSize);
        Assert.Equal(0, _owner.Money.Balance.BronzeTotal);
    }

    [Fact]
    public void TakingBack_AndClosing_NeedRoom_ClosingAllOrNothing()
    {
        _shop.Stock.Add(new ShopLine(New(Fang, 5)));
        _shop.Stock.Add(new ShopLine(NewSword()));
        Assert.Null(ShopRules.Withdraw(_owner, _shop, 0, Fang, 2));
        Assert.Equal((2, 3), (Held(_owner, Fang), _shop.Stock[0].Item.StackSize));

        Fill(_owner);
        Assert.Equal(ShopRules.InventoryFull, ShopRules.Close(_owner, _shop));
        Assert.Equal(2, _shop.Stock.Count);                              // nothing moved

        _owner.Inventory.Items.RemoveAll(i => i.Id.StartsWith("filler_"));
        Assert.Null(ShopRules.Close(_owner, _shop));
        Assert.Empty(_shop.Stock);
        Assert.Equal(5, Held(_owner, Fang));
        Assert.Single(_owner.Inventory.Items.OfType<EquipmentItem>());
    }

    [Fact]
    public void AShop_IsOpenInItsRoom_OrWithASeal_AndRemoteAway()
    {
        Assert.True(ShopRules.IsOpen(_shop, ownerRoomId: 1));
        Assert.False(ShopRules.IsOpen(_shop, ownerRoomId: 2));
        Assert.False(ShopRules.IsRemote(_shop, 1));
        _shop.Stock.Add(new ShopLine(New(ShopRules.SealItemId, 1)));
        Assert.True(ShopRules.IsOpen(_shop, 2));
        Assert.True(ShopRules.IsRemote(_shop, 2));
    }

    [Fact]
    public void ShopsOpen_InCityRoomsOnly()
    {
        var city = RoomService.AllRooms.First(r => Myria.Lib.Core.Services.Regestries.CityRegistry.GetCityByRoom(r) is not null);
        var wild = RoomService.AllRooms.First(r => Myria.Lib.Core.Services.Regestries.CityRegistry.GetCityByRoom(r) is null);
        Assert.True(ShopRules.CanOpenIn(city));
        Assert.False(ShopRules.CanOpenIn(wild));
        Assert.False(ShopRules.CanOpenIn(null));
    }

    [Fact]
    public void AShop_SurvivesStorage_WithPricesAndUpgrades()
    {
        _shop.Stock.Add(new ShopLine(NewSword(upgrade: 4), price: 7_500));
        _shop.Stock.Add(new ShopLine(New(Fang, 12)));

        var back = ShopRules.Deserialize(ShopRules.Serialize(_shop))!;
        Assert.Equal((1, new Vector2(5, 5)), (back.RoomId, back.Position));
        var sword = Assert.IsAssignableFrom<EquipmentItem>(back.Stock[0].Item);
        Assert.Equal((Sword, 4, 7_500L), (sword.Id, sword.UpgradeLevel, back.Stock[0].Price));
        Assert.Equal((Fang, 12, (long?)null), (back.Stock[1].Item.Id, back.Stock[1].Item.StackSize, back.Stock[1].Price));
        Assert.Null(ShopRules.Deserialize(null));
        Assert.Null(ShopRules.Deserialize("not json"));
    }
}
