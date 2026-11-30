using Myria.Lib.Core.Models.Dto;
using Myria.Mono.Lib.Actions;
namespace Myria.Mono.Actions;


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
    Task<GameActionResult>    AbandonQuestAsync(string questId);

    /// <param name="slot">A chosen slot (dropped on it), or null for the item's own.</param>
    Task<EquipItemResult>     EquipAsync(ItemRef item, string? slot = null);
    Task<GameActionResult>    UseItemAsync(ItemRef item);
    /// <param name="slot">An <c>EquipmentType</c> slot name: "Weapon", "Armor" or "Accessory".</param>
    Task<GameActionResult>    UnequipAsync(string slot);

    Task<GameActionResult>    ChangeClassAsync(string npcId, string classId);
    Task<GameActionResult>    SetActiveJobAsync(string npcId, string jobId);
    /// <summary>Jobs window: work as <paramref name="jobId"/>, or stop working (null).</summary>
    Task<GameActionResult>    ChooseJobAsync(string? jobId);
    /// <summary>Character window: +1 or −1 point on "STR", "DEX", "END", "INT" or "SPR".</summary>
    Task<GameActionResult>    AllocateStatAsync(string stat, int delta);

    /// <summary>Full HP/MP restore at a healer NPC. Refused mid-fight, as on the server (A06 F8:
    /// a free full restore during combat made dying practically impossible).</summary>
    Task<HealActionResult>    HealAsync(string npcId);
}
