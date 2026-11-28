using Myria.Lib.Core.Models.Dto;

namespace Myria.Mono.Actions;

/// <summary>
/// The action backend while playing online in P2: the Mono realm owns the character, and its hub
/// doesn't take non-combat actions (shop, craft, quests, equipment, gathering, healer) until P4.
/// Doing them locally would be undone by the realm's next character update, so every one is
/// refused with <see cref="Reason"/>. <see cref="Screens.WorldScreen"/> also tells the player
/// before even asking; this is the safety net.
/// </summary>
public sealed class OnlineUnavailableActions : IGameActions
{
    public const string Reason = "online_unavailable";

    private static Task<T> No<T>(T result) => Task.FromResult(result);

    public Task<GatherActionResult>  GatherAsync(int roomId) => No(new GatherActionResult(false, Reason, null, 0, 0, null));
    public Task<CraftActionResult>   CraftAsync(string npcId, string recipeOutputId, int quantity) => No(new CraftActionResult(false, Reason, null, 0, 0, null));
    public Task<UpgradeActionResult> UpgradeAsync(string npcId, ItemRef item) => No(new UpgradeActionResult(false, Reason, null, 0, 0, null));
    public Task<NpcShopBuyResult>    BuyAsync(string npcId, string itemId, int quantity) => No(new NpcShopBuyResult(false, Reason, 0, 0));
    public Task<NpcSellResult>       SellAsync(string npcId, ItemRef item, int quantity) => No(new NpcSellResult(false, Reason, 0, 0));
    public Task<GameActionResult>    AcceptQuestAsync(string questId) => No(GameActionResult.Fail(Reason));
    public Task<GameActionResult>    TurnInQuestAsync(string questId) => No(GameActionResult.Fail(Reason));
    public Task<EquipItemResult>     EquipAsync(ItemRef item) => No(new EquipItemResult(false, Reason));
    public Task<GameActionResult>    UnequipAsync(string slot) => No(GameActionResult.Fail(Reason));
    public Task<GameActionResult>    ChangeClassAsync(string npcId, string classId) => No(GameActionResult.Fail(Reason));
    public Task<GameActionResult>    SetActiveJobAsync(string npcId, string jobId) => No(GameActionResult.Fail(Reason));
    public Task<HealActionResult>    HealAsync(string npcId) => No(new HealActionResult(false, Reason, 0, 0, 0, 0));
}
