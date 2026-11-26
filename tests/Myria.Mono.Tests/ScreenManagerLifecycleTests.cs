using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Myria.Mono.Screens;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// OnExit vs Unload. A screen that's only covered (Navigate pushes it onto the back stack, e.g.
/// Settings opened from the world's pause menu) must keep its resources. WorldScreen used to
/// dispose its GPU buffers in OnExit, so returning from Settings showed an invisible world.
/// Only a screen that's discarded for good gets Unload.
/// </summary>
public class ScreenManagerLifecycleTests
{
    private sealed class StubScreen(string name, List<string> log) : Screen
    {
        public override void LoadContent() => log.Add($"{name}.Load");
        public override void OnEnter()     => log.Add($"{name}.Enter");
        public override void OnExit()      => log.Add($"{name}.Exit");
        public override void Unload()      => log.Add($"{name}.Unload");
        public override void Update(GameTime gameTime) { }
        public override void Draw(SpriteBatch sb) { }
    }

    private readonly List<string> _log = new();
    // ScreenManager only stores these; Update never touches them.
    private readonly ScreenManager _sm = new(null!, null!, null!);
    private static readonly GameTime T = new();

    private StubScreen S(string name) => new(name, _log);

    [Fact]
    public void Navigate_CoversButKeepsPreviousScreen_AndGoBackDoesNotReload()
    {
        var world = S("World");
        _sm.NavigateReplace(world); _sm.Update(T);
        _sm.Navigate(S("Settings")); _sm.Update(T);

        Assert.Contains("World.Exit", _log);
        Assert.DoesNotContain("World.Unload", _log);
        Assert.True(world.IsLoaded);

        _log.Clear();
        _sm.GoBack(); _sm.Update(T);

        Assert.Equal(["Settings.Exit", "Settings.Unload", "World.Enter"], _log); // no World.Load
    }

    [Fact]
    public void GoBack_UnloadsTheScreenBeingLeft()
    {
        var menu = S("Menu");
        var world = S("World");
        _sm.NavigateReplace(menu); _sm.Update(T);
        _sm.Navigate(world); _sm.Update(T);
        _log.Clear();

        _sm.GoBack(); _sm.Update(T);

        Assert.Equal(["World.Exit", "World.Unload", "Menu.Enter"], _log);
        Assert.False(world.IsLoaded);
        Assert.True(menu.IsLoaded);
    }

    [Fact]
    public void NavigateReplace_UnloadsTheReplacedScreen()
    {
        _sm.NavigateReplace(S("Login")); _sm.Update(T);
        _log.Clear();

        _sm.NavigateReplace(S("Realm")); _sm.Update(T);

        Assert.Equal(["Login.Exit", "Login.Unload", "Realm.Load", "Realm.Enter"], _log);
    }

    [Fact]
    public void ClearHistory_UnloadsEverythingOnTheBackStack()
    {
        _sm.NavigateReplace(S("A")); _sm.Update(T);
        _sm.Navigate(S("B")); _sm.Update(T);
        _sm.Navigate(S("C")); _sm.Update(T);
        _log.Clear();

        _sm.ClearHistory();

        Assert.Equal(["B.Unload", "A.Unload"], _log);
    }

    [Fact]
    public void UnloadedScreen_ReloadsIfNavigatedToAgain()
    {
        var world = S("World");
        _sm.NavigateReplace(world); _sm.Update(T);
        _sm.NavigateReplace(S("Menu")); _sm.Update(T);
        _log.Clear();

        _sm.NavigateReplace(world); _sm.Update(T);

        Assert.Equal(["Menu.Exit", "Menu.Unload", "World.Load", "World.Enter"], _log);
    }
}
