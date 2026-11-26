using Microsoft.Xna.Framework.Input;

namespace Myria.Mono.Services;

/// <summary>
/// Resolves a MonoKeybindings entry (a stored Keys enum name) against live keyboard state.
/// Parses the name fresh on every call rather than caching a Keys value, the same trade-off
/// Wpf's per-screen MatchKey helpers make — simple, and cheap enough at input polling rates.
/// </summary>
public static class KeyBinding
{
    public static bool TryParse(string keyName, out Keys key) => Enum.TryParse(keyName, out key);

    public static bool IsDown(KeyboardState current, string keyName)
        => TryParse(keyName, out var key) && current.IsKeyDown(key);

    public static bool WasJustPressed(KeyboardState current, KeyboardState previous, string keyName)
        => TryParse(keyName, out var key) && current.IsKeyDown(key) && !previous.IsKeyDown(key);
}
