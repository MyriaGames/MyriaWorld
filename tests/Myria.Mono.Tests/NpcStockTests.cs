using Myria.Lib.Core.Entities;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.Items;
using Myria.Lib.Core.Services;
using Myria.Lib.Core.Services.Builder;
using Myria.Lib.Core.Services.Regestries;
using Myria.Lib.Core.Systems.Enums;
using Myria.Mono.Actions;
using Myria.Mono.Lib.Actions;
using Myria.Mono.Lib.Trading;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>NPC shop stock as in Wpf: a general trader also sells the gear of the class vendors its
/// settlement lacks, and buying goes by that same list. Potions refuse below their level.</summary>
[Collection("GameData")]
public class NpcStockTests
{
    private const string Trader = "trader_default";
    private const string Smith  = "smith_default";

    private static IEnumerable<int> SettlementNpcRooms(Myria.Lib.Core.Entities.Maps.Room room) =>
        CityRegistry.GetCityByRoom(room) is { } city ? city.RoomIds : [room.Id];

    private static bool SmithInSettlement(Myria.Lib.Core.Entities.Maps.Room room) =>
        SettlementNpcRooms(room).Select(RoomService.GetRoomById).Any(r => r?.Npcs.Contains(Smith, StringComparer.OrdinalIgnoreCase) == true);

    private static (Myria.Lib.Core.Entities.Maps.Room Room, Item Item) TraderWithoutSmith()
    {
        var room = RoomService.AllRooms.First(r => r.Npcs.Contains(Trader) && !SmithInSettlement(r));
        var trader = NpcService.Get(Trader);
        var item = NpcService.Get(Smith).ItemRefs.First(i => !trader.ItemNames.Contains(i.Id, StringComparer.OrdinalIgnoreCase));
        return (room, item);
    }

    [Fact]
    public void ATrader_SellsTheSmithsGear_WhereThereIsNoSmith_ButNotWhereThereIsOne()
    {
        var trader = NpcService.Get(Trader);
        var (lonely, item) = TraderWithoutSmith();
        Assert.Contains(NpcStock.For(trader, lonely.Id), i => i.Id == item.Id);

        var withSmith = RoomService.AllRooms.FirstOrDefault(r => r.Npcs.Contains(Trader) && SmithInSettlement(r));
        if (withSmith != null) Assert.DoesNotContain(NpcStock.For(trader, withSmith.Id), i => i.Id == item.Id);

        // Not standing in the trader's room: only its own list.
        Assert.Equal(trader.ItemRefs.Count, NpcStock.For(trader, null).Count);
    }

    [Fact]
    public void OtherNpcs_SellOnlyTheirOwnList()
    {
        var smith = NpcService.Get(Smith);
        var room = RoomService.AllRooms.First(r => r.Npcs.Contains(Smith));
        Assert.Equal(smith.ItemRefs.Select(i => i.Id), NpcStock.For(smith, room.Id).Select(i => i.Id));
    }

    [Fact]
    public async Task BuyingAFillIn_FromTheTrader_Works_WhereTheSettlementHasNoSmith()
    {
        var (room, item) = TraderWithoutSmith();
        var player = new Character("StockTest", new Stats()) { Class = CharacterClass.Knight };
        player.Money.TryAdd(item.BuyPrice + 10);
        var actions = new LocalGameActions(player, () => room.Id, _ => true, () => false);
        var r = await actions.BuyAsync(Trader, item.Id, 1);
        Assert.True(r.Success, r.Reason);
        Assert.Contains(player.Inventory.Items, i => i.Id == item.Id);
    }

    [Fact]
    public void TheShopWindow_ListsGearForTheCharactersClass_AndEverythingElse()
    {
        var (room, _) = TraderWithoutSmith();
        var mage = new Character("Mage", new Stats()) { Class = "ElementalMage" };
        var shown = NpcStock.Shown(NpcStock.For(NpcService.Get(Trader), room.Id), mage);
        Assert.NotEmpty(shown);
        Assert.All(shown, i => Assert.True(i.IsTool || i.AllowedClasses.Count == 0 || i.AllowedClasses.Contains("ElementalMage")));
    }

    [Fact]
    public async Task APotion_IsRefusedBelowItsLevel()
    {
        var potion = (ConsumableItem)ItemFactory.CreateItem("t2_healing_potion")!;
        Assert.True(potion.RequiredLevel > 1);
        var player = new Character("PotionTest", new Stats());
        player.Inventory.AddItem(potion, player);
        var actions = new LocalGameActions(player, () => 1, _ => true, () => false);
        Assert.Equal("level_too_low", (await actions.UseItemAsync(new ItemRef(potion.Id))).Reason);
        Assert.Contains(player.Inventory.Items, i => i.Id == potion.Id);
    }
}
