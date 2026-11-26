using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Myria.Mono.Screens;

public abstract class Screen
{
    public bool IsLoaded { get; set; }

    public virtual void Initialize()   { }
    public abstract void LoadContent();
    /// <summary>Becomes the active screen: first time and on every return.</summary>
    public virtual void OnEnter()      { }
    /// <summary>Stops being the active screen, either for good or only covered (e.g. Settings
    /// opened on top, pushed onto the back stack). Don't release resources here; see <see cref="Unload"/>.</summary>
    public virtual void OnExit()       { }
    /// <summary>Discarded for good (GoBack past it, NavigateReplace, ClearHistory). Release GPU
    /// resources and event subscriptions here. Runs after <see cref="OnExit"/>; if the same
    /// instance is ever navigated to again, LoadContent runs again.</summary>
    public virtual void Unload()       { }

    public abstract void Update(GameTime gameTime);
    public abstract void Draw(SpriteBatch sb);

    public virtual void OnTextInput(char c) { }

    /// <summary>The game window is closing. Last chance to persist state; must not throw.</summary>
    public virtual void OnAppExiting() { }
}
