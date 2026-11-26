using Myria.Lib.Core.Models.Dto;

namespace Myria.Mono.Actions;

/// <summary>Result for actions the server answers with a plain bool (quests, unequip, class/job).</summary>
public sealed record GameActionResult(bool Success, string? Reason = null)
{
    public static readonly GameActionResult Ok = new(true);
    public static GameActionResult Fail(string reason) => new(false, reason);
}

/// <summary>
/// An item the player picked in the UI: its id (what the server's hub methods take) plus where it
/// sat in the inventory. Ids aren't unique — e.g. two copies of a sword at different upgrade
/// levels share one — so the local backend uses <see cref="InventoryIndex"/> when the item there
/// still has this id, and only falls back to the first item with the id otherwise.
/// </summary>
public readonly record struct ItemRef(string Id, int InventoryIndex = -1);

/// <summary>
/// Every non-combat action that changes the character's persistent state (TODO / SERVER_MODEL.md:
/// the WorldScreen split). <see cref="WorldScreen"/> only asks for an action and presents the
/// result; the backend decides it. <see cref="LocalGameActions"/> is offline play; an online
/// backend will forward the same calls to the realm's hub, whose method names and result types
/// (Myria.Lib.Core.Models.Dto) these mirror, so the server stays the one deciding outcomes.
///
/// Async on purpose, even though the local backend always completes synchronously: online calls
/// can't, and changing every call site later is exactly what this seam exists to avoid. Run
/// calls through <see cref="ActionRunner"/>, which hands results back on the game thread.
///
/// Failure reasons are the server's codes ("npc_not_here", "inventory_full", "missing_ingredients", ...).
/// </summary>
public interface IGameActions
{
    /// <summary>Gather in <paramref name="roomId"/> (the server checks it's the character's room).</summary>
    Task<GatherActionResult>  GatherAsync(int roomId);

    Task<CraftActionResult>   CraftAsync(string npcId, string recipeOutputId, int quantity);
    Task<UpgradeActionResult> UpgradeAsync(string npcId, ItemRef item);

    Task<NpcShopBuyResult>    BuyAsync(string npcId, string itemId, int quantity);
    Task<NpcSellResult>       SellAsync(string npcId, ItemRef item, int quantity);

    Task<GameActionResult>    AcceptQuestAsync(string questId);
    Task<GameActionResult>    TurnInQuestAsync(string questId);

    Task<EquipItemResult>     EquipAsync(ItemRef item);
    /// <param name="slot">An <c>EquipmentType</c> slot name: "Weapon", "Armor" or "Accessory".</param>
    Task<GameActionResult>    UnequipAsync(string slot);

    Task<GameActionResult>    ChangeClassAsync(string npcId, string classId);
    Task<GameActionResult>    SetActiveJobAsync(string npcId, string jobId);

    /// <summary>Full HP/MP restore at a healer NPC. Refused mid-fight, as on the server (A06 F8:
    /// a free full restore during combat made dying practically impossible).</summary>
    Task<HealActionResult>    HealAsync(string npcId);
}
