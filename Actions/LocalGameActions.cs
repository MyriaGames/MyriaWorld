using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Models.Dto;
using Myria.Mono.Lib.Actions;

namespace Myria.Mono.Actions;

/// <summary>
/// Offline backend: the shared rules (<see cref="CharacterActions"/>, Myria.Mono.Lib, the same
/// ones the Mono realm runs online) applied to the local character, completing at once.
/// </summary>
/// <param name="isNpcHere">Offline, Mono's interaction range around the NPC, which WorldScreen knows.</param>
/// <param name="isInCombat">Whether a monster is after the player. Defaults to never.</param>
public sealed class LocalGameActions(Character player, Func<int?> currentRoomId, Func<string, bool> isNpcHere,
                                     Func<bool>? isInCombat = null, Func<DateTime>? clock = null)
    : IGameActions
{
    private readonly CharacterActions _rules = new(player, currentRoomId, isNpcHere, isInCombat, clock);

    /// <summary>Same cap as GameHub.MaxCraftBatch (A06 F3: unbounded batches overflowed).</summary>
    public const int MaxCraftBatch = CharacterActions.MaxCraftBatch;

    public Task<GatherActionResult>  GatherAsync(int roomId) => Done(_rules.Gather(roomId));
    public Task<CraftActionResult>   CraftAsync(string npcId, string recipeOutputId, int quantity) => Done(_rules.Craft(npcId, recipeOutputId, quantity));
    public Task<UpgradeActionResult> UpgradeAsync(string npcId, ItemRef item) => Done(_rules.Upgrade(npcId, item));
    public Task<NpcShopBuyResult>    BuyAsync(string npcId, string itemId, int quantity) => Done(_rules.Buy(npcId, itemId, quantity));
    public Task<NpcSellResult>       SellAsync(string npcId, ItemRef item, int quantity) => Done(_rules.Sell(npcId, item, quantity));
    public Task<GameActionResult>    AcceptQuestAsync(string questId) => Done(_rules.AcceptQuest(questId));
    public Task<GameActionResult>    TurnInQuestAsync(string questId) => Done(_rules.TurnInQuest(questId));
    public Task<GameActionResult>    AbandonQuestAsync(string questId) => Done(_rules.AbandonQuest(questId));
    public Task<EquipItemResult>     EquipAsync(ItemRef item, string? slot = null) => Done(_rules.Equip(item, slot));
    public Task<GameActionResult>    UseItemAsync(ItemRef item) => Done(_rules.UseItem(item));
    public Task<GameActionResult>    UnequipAsync(string slot) => Done(_rules.Unequip(slot));
    public Task<GameActionResult>    ChangeClassAsync(string npcId, string classId) => Done(_rules.ChangeClass(npcId, classId));
    public Task<GameActionResult>    SetActiveJobAsync(string npcId, string jobId) => Done(_rules.SetActiveJob(npcId, jobId));
    public Task<GameActionResult>    ChooseJobAsync(string? jobId) => Done(_rules.ChooseJob(jobId));
    public Task<GameActionResult>    AllocateStatAsync(string stat, int delta) => Done(_rules.AllocateStat(stat, delta));
    public Task<HealActionResult>    HealAsync(string npcId) => Done(_rules.Heal(npcId));

    private static Task<T> Done<T>(T result) => Task.FromResult(result);
}
