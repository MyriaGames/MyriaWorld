namespace Myria.Mono.Services;

/// <summary>
/// Rebindable primary keys, stored as <see cref="Microsoft.Xna.Framework.Input.Keys"/> enum
/// names (e.g. "W", "Escape") — human-readable and robust to the enum being renumbered, matching
/// the convention Myria.Wpf's KeybindingSettings already established.
///
/// A few keys are intentionally NOT here and stay hardcoded in WorldScreen: Escape (back/pause,
/// always needs to work no matter what a player rebinds), Enter/PageUp/PageDown (contextual
/// inventory paging + equip), and the arrow-key movement alternates (kept as an always-on
/// fallback so a fresh install is never left with no way to move). E and B are likewise kept as
/// permanent alternates for Interact/ToggleInventory alongside the rebindable primary below.
/// </summary>
public class MonoKeybindings
{
    // Movement
    public string MoveForward  { get; set; } = "W";
    public string MoveBackward { get; set; } = "S";
    public string MoveLeft     { get; set; } = "A";
    public string MoveRight    { get; set; } = "D";

    // World actions
    public string Interact       { get; set; } = "F";
    public string Gather         { get; set; } = "G";
    public string ToggleInventory { get; set; } = "I";
    public string QuickSave       { get; set; } = "F5";
    public string Respawn         { get; set; } = "R";
    public string SelectTarget    { get; set; } = "Tab";
    public string OpenQuestLog    { get; set; } = "J";
    public string OpenMap         { get; set; } = "M";

    // Skill bar
    public string SkillSlot1 { get; set; } = "D1";
    public string SkillSlot2 { get; set; } = "D2";
    public string SkillSlot3 { get; set; } = "D3";
    public string SkillSlot4 { get; set; } = "D4";
    public string SkillSlot5 { get; set; } = "D5";
    public string SkillSlot6 { get; set; } = "D6";
    public string SkillSlot7 { get; set; } = "D7";
    public string SkillSlot8 { get; set; } = "D8";
    public string SkillSlot9 { get; set; } = "D9";
}
