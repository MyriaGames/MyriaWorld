using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;

namespace Myria.Mono.Screens;

public class ScreenManager
{
    public static ScreenManager Instance { get; private set; } = null!;

    private Screen? _current;
    private Screen? _pending;
    private readonly Stack<Screen> _history = new();

    public GraphicsDevice GraphicsDevice { get; }
    public ContentManager Content        { get; }
    public GameWindow     Window         { get; }
    /// <summary>The screen being shown.</summary>
    public Screen?        Current        => _current;

    public ScreenManager(GraphicsDevice gd, ContentManager content, GameWindow window)
    {
        GraphicsDevice = gd;
        Content        = content;
        Window         = window;
        Instance       = this;
    }

    /// <summary>Navigate forward, pushing current screen onto the back stack.</summary>
    public void Navigate(Screen screen)
    {
        if (_current != null) _history.Push(_current);
        _pending = screen;
    }

    /// <summary>Replace current screen without adding it to the back stack.</summary>
    public void NavigateReplace(Screen screen)
    {
        _pending = screen;
    }

    public void GoBack()
    {
        if (_history.Count > 0) _pending = _history.Pop();
    }

    public void ClearHistory()
    {
        while (_history.Count > 0)
        {
            var s = _history.Pop();
            if (s != _current && s != _pending) Discard(s);
        }
    }

    public void Update(GameTime gameTime)
    {
        if (_pending != null)
        {
            var previous = _current;
            previous?.OnExit();
            _current = _pending;
            _pending = null;

            // Navigate pushed the previous screen onto the back stack (it'll be returned to);
            // GoBack and NavigateReplace didn't, so it's gone for good.
            if (previous != null && previous != _current && !_history.Contains(previous))
                Discard(previous);

            if (!_current.IsLoaded)
            {
                _current.Initialize();
                _current.LoadContent();
                _current.IsLoaded = true;
            }
            _current.OnEnter();
        }
        _current?.Update(gameTime);
    }

    private static void Discard(Screen s)
    {
        if (!s.IsLoaded) return;
        s.Unload();
        s.IsLoaded = false;
    }

    public void Draw(SpriteBatch sb)
    {
        _current?.Draw(sb);
    }

    public void OnTextInput(char c)
    {
        _current?.OnTextInput(c);
    }

    public void OnAppExiting()
    {
        try { _current?.OnAppExiting(); }
        catch { /* shutting down — nothing useful left to do with the error */ }
    }
}
