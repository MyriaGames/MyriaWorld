using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.Items;
using Myria.Lib.Core.Entities.Skills;

namespace Myria.Mono.UI;

public enum HotbarKind { Skill, Item }

/// <summary>What sits in a hotbar slot: a skill or an item, by id.</summary>
public readonly record struct HotbarEntry(HotbarKind Kind, string Id)
{
    public static HotbarEntry Skill(string id) => new(HotbarKind.Skill, id);
    public static HotbarEntry Item(string id)  => new(HotbarKind.Item, id);

    /// <summary>"skill:id" / "item:id", as the settings file keeps it.</summary>
    public string Encode() => (Kind == HotbarKind.Skill ? "skill:" : "item:") + Id;

    public static HotbarEntry? Decode(string? text) => text switch
    {
        null => null,
        _ when text.StartsWith("skill:", StringComparison.Ordinal) && text.Length > 6 => Skill(text[6..]),
        _ when text.StartsWith("item:", StringComparison.Ordinal) && text.Length > 5  => Item(text[5..]),
        _ => null,
    };
}

/// <summary>A hotbar as the settings file keeps it per character: the slots, and the skills the
/// character had when it was last seen (so a newly learned skill can be put on the bar once, and a
/// skill the player took off stays off).</summary>
public sealed class HotbarLayout
{
    public List<string> Slots { get; set; } = new();
    public List<string> KnownSkills { get; set; } = new();
}

/// <summary>
/// The hotbar: <see cref="Size"/> slots, each empty or holding a skill or an item. Skills are cast
/// from it; items show how many the inventory holds, and usable ones (potions) are used from it.
/// The bar only points at things: an item stays in the inventory. Each thing sits in one slot at
/// most. Pure, so the rules are tested; the screen draws it and runs what a slot asks for.
/// </summary>
public sealed class Hotbar
{
    public const int Size = 12;

    private readonly HotbarEntry?[] _slots = new HotbarEntry?[Size];
    private readonly HashSet<string> _knownSkills = new(StringComparer.OrdinalIgnoreCase);

    public HotbarEntry? this[int slot] => slot is >= 0 and < Size ? _slots[slot] : null;

    /// <summary>A fresh bar: the character's skills in the order learned, the rest empty (the old skill bar).</summary>
    public static Hotbar For(Character c)
    {
        var bar = new Hotbar();
        foreach (var skill in c.Skills) bar._knownSkills.Add(skill.Id);
        for (int i = 0; i < Math.Min(Size, c.Skills.Count); i++) bar._slots[i] = HotbarEntry.Skill(c.Skills[i].Id);
        return bar;
    }

    /// <summary>The saved bar, or a fresh one if there is none; then <see cref="Sync"/>.</summary>
    public static Hotbar Load(HotbarLayout? saved, Character c)
    {
        if (saved is null) return For(c);
        var bar = new Hotbar();
        for (int i = 0; i < Math.Min(Size, saved.Slots.Count); i++)
            if (HotbarEntry.Decode(saved.Slots[i]) is { } e && bar.IndexOf(e) < 0) bar._slots[i] = e;
        foreach (var id in saved.KnownSkills) bar._knownSkills.Add(id);
        bar.Sync(c);
        return bar;
    }

    public HotbarLayout Save() => new()
    {
        Slots = _slots.Select(e => e?.Encode() ?? "").ToList(),
        KnownSkills = _knownSkills.OrderBy(s => s, StringComparer.Ordinal).ToList(),
    };

    public int IndexOf(HotbarEntry entry) => Array.IndexOf(_slots, entry);

    /// <summary>Puts <paramref name="entry"/> in <paramref name="slot"/>; if it sat in another slot it
    /// moves (one slot per thing), and what was in <paramref name="slot"/> goes where it came from.</summary>
    public void Set(int slot, HotbarEntry entry)
    {
        if (slot is < 0 or >= Size) return;
        int from = IndexOf(entry);
        if (from == slot) return;
        if (from >= 0) _slots[from] = _slots[slot];
        _slots[slot] = entry;
    }

    public void Swap(int a, int b)
    {
        if (a is < 0 or >= Size || b is < 0 or >= Size) return;
        (_slots[a], _slots[b]) = (_slots[b], _slots[a]);
    }

    public void Clear(int slot)
    {
        if (slot is >= 0 and < Size) _slots[slot] = null;
    }

    /// <summary>Puts <paramref name="entry"/> in the first empty slot unless it is on the bar already.
    /// False: the bar is full.</summary>
    public bool Add(HotbarEntry entry)
    {
        if (IndexOf(entry) >= 0) return true;
        int free = Array.IndexOf(_slots, null);
        if (free < 0) return false;
        _slots[free] = entry;
        return true;
    }

    /// <summary>Follows the character's skills: skills it no longer has (a class change) leave the
    /// bar, skills learned since the bar last saw it go in the first empty slots. True if it changed.</summary>
    public bool Sync(Character c)
    {
        bool changed = false;
        for (int i = 0; i < Size; i++)
            if (_slots[i] is { Kind: HotbarKind.Skill } e && !c.Skills.Any(s => s.Id == e.Id))
            { _slots[i] = null; changed = true; }
        // Forget skills it lost, so they come back to the bar if it learns them again (changing back).
        if (_knownSkills.RemoveWhere(id => !c.Skills.Any(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase))) > 0) changed = true;
        foreach (var skill in c.Skills)
        {
            if (!_knownSkills.Add(skill.Id)) continue;
            Add(HotbarEntry.Skill(skill.Id));
            changed = true;
        }
        return changed;
    }

    /// <summary>The skill a slot holds, if the character knows it.</summary>
    public Skill? SkillIn(int slot, Character c) =>
        this[slot] is { Kind: HotbarKind.Skill } e ? c.Skills.FirstOrDefault(s => s.Id == e.Id) : null;

    /// <summary>How many of an item the inventory holds (every stack).</summary>
    public static int CountOf(Character c, string itemId) =>
        c.Inventory.Items.Where(i => i.Id == itemId).Sum(i => i.StackSize);

    /// <summary>Where a usable copy of the item sits in the inventory, or -1 (none left, or not usable).</summary>
    public static int UsableIndex(Character c, string itemId) =>
        c.Inventory.Items.FindIndex(i => i.Id == itemId && i is ConsumableItem);
}
