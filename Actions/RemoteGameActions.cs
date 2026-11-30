using Myria.Lib.Core.Models.Dto;
using Myria.Mono.Lib.Actions;
using Myria.Mono.Lib.Net;
using Myria.Mono.World;

namespace Myria.Mono.Actions;

/// <summary>
/// Online backend (P4): every action goes to the Mono realm, which runs the same shared rules
/// (<see cref="CharacterActions"/>) on the character it holds and answers with the outcome and the
/// changed character. Results arrive later; <see cref="ActionRunner"/> hands them back on the game
/// thread. A lost connection answers <see cref="Unreachable"/>.
/// </summary>
public sealed class RemoteGameActions(RemoteWorldHost host) : IGameActions
{
    public const string Unreachable = "realm_unreachable";

    public Task<GatherActionResult> GatherAsync(int roomId)
        => host.ActAsync(WorldHubNames.Gather, new GatherActionResult(false, Unreachable, null, 0, 0, null), roomId);

    public Task<CraftActionResult> CraftAsync(string npcId, string recipeOutputId, int quantity)
        => host.ActAsync(WorldHubNames.Craft, new CraftActionResult(false, Unreachable, null, 0, 0, null), npcId, recipeOutputId, quantity);

    public Task<UpgradeActionResult> UpgradeAsync(string npcId, ItemRef item)
        => host.ActAsync(WorldHubNames.Upgrade, new UpgradeActionResult(false, Unreachable, null, 0, 0, null), npcId, item);

    public Task<NpcShopBuyResult> BuyAsync(string npcId, string itemId, int quantity)
        => host.ActAsync(WorldHubNames.Buy, new NpcShopBuyResult(false, Unreachable, 0, 0), npcId, itemId, quantity);

    public Task<NpcSellResult> SellAsync(string npcId, ItemRef item, int quantity)
        => host.ActAsync(WorldHubNames.Sell, new NpcSellResult(false, Unreachable, 0, 0), npcId, item, quantity);

    public Task<GameActionResult> AcceptQuestAsync(string questId)
        => host.ActAsync(WorldHubNames.AcceptQuest, GameActionResult.Fail(Unreachable), questId);

    public Task<GameActionResult> TurnInQuestAsync(string questId)
        => host.ActAsync(WorldHubNames.TurnInQuest, GameActionResult.Fail(Unreachable), questId);

    public Task<GameActionResult> AbandonQuestAsync(string questId)
        => host.ActAsync(WorldHubNames.AbandonQuest, GameActionResult.Fail(Unreachable), questId);

    public Task<EquipItemResult> EquipAsync(ItemRef item, string? slot = null)
        => host.ActAsync(WorldHubNames.Equip, new EquipItemResult(false, Unreachable), item, slot);

    public Task<GameActionResult> UseItemAsync(ItemRef item)
        => host.ActAsync(WorldHubNames.UseItem, GameActionResult.Fail(Unreachable), item);

    public Task<GameActionResult> UnequipAsync(string slot)
        => host.ActAsync(WorldHubNames.Unequip, GameActionResult.Fail(Unreachable), slot);

    public Task<GameActionResult> ChangeClassAsync(string npcId, string classId)
        => host.ActAsync(WorldHubNames.ChangeClass, GameActionResult.Fail(Unreachable), npcId, classId);

    public Task<GameActionResult> SetActiveJobAsync(string npcId, string jobId)
        => host.ActAsync(WorldHubNames.SetActiveJob, GameActionResult.Fail(Unreachable), npcId, jobId);

    public Task<GameActionResult> ChooseJobAsync(string? jobId)
        => host.ActAsync(WorldHubNames.ChooseJob, GameActionResult.Fail(Unreachable), jobId);

    public Task<GameActionResult> AllocateStatAsync(string stat, int delta)
        => host.ActAsync(WorldHubNames.AllocateStat, GameActionResult.Fail(Unreachable), stat, delta);

    public Task<HealActionResult> HealAsync(string npcId)
        => host.ActAsync(WorldHubNames.Heal, new HealActionResult(false, Unreachable, 0, 0, 0, 0), npcId);
}
