using Microsoft.Xna.Framework.Input;
using Myria.Mono.Services;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// KeyBinding parses a MonoKeybindings entry (a Keys enum name persisted as a plain string) back
/// into a live Keys value every time it's checked, rather than caching it. A malformed or
/// hand-edited settings.json (e.g. a typo'd key name, or a name from a future MonoGame version
/// that no longer exists) must be treated as "unbound" and not throw — an unhandled exception
/// here would crash WorldScreen.Update every frame, since it calls this for ~19 actions on every
/// tick.
/// </summary>
public class KeyBindingTests
{
    [Fact]
    public void ParsesAValidKeyName()
    {
        Assert.True(KeyBinding.TryParse("F5", out var key));
        Assert.Equal(Keys.F5, key);
    }

    [Fact]
    public void RejectsAMalformedKeyNameWithoutThrowing()
    {
        Assert.False(KeyBinding.TryParse("NotAKey", out _));
    }

    [Fact]
    public void RejectsAnEmptyKeyName()
    {
        Assert.False(KeyBinding.TryParse("", out _));
    }

    [Fact]
    public void IsDownReflectsCurrentKeyboardState()
    {
        var down = new KeyboardState(Keys.G);
        var up   = new KeyboardState();

        Assert.True(KeyBinding.IsDown(down, "G"));
        Assert.False(KeyBinding.IsDown(up, "G"));
    }

    [Fact]
    public void IsDownIsFalseForAnUnparsableBindingRatherThanThrowing()
    {
        var down = new KeyboardState(Keys.G);
        Assert.False(KeyBinding.IsDown(down, "NotAKey"));
    }

    [Fact]
    public void WasJustPressedOnlyFiresOnTheFrameTheKeyGoesDown()
    {
        var up   = new KeyboardState();
        var down = new KeyboardState(Keys.Tab);

        Assert.True(KeyBinding.WasJustPressed(down, up, "Tab"));
        Assert.False(KeyBinding.WasJustPressed(down, down, "Tab"));
        Assert.False(KeyBinding.WasJustPressed(up, down, "Tab"));
    }
}
