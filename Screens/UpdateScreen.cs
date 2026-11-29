using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Myria.Mono.Services;
using Myria.Mono.Services.Update;
using Myria.Mono.UI;

namespace Myria.Mono.Screens;

/// <summary>
/// The first screen (FG7): checks for a newer Mono client and installs it, else opens the main
/// menu. Only one running client checks (<see cref="UpdateCoordinator"/>); the others wait for it.
/// A release that changes the compat tier asks first, with its notes; a patch installs on its own.
/// Any failure just goes on to the main menu (details in Data/Misc/update.log).
/// </summary>
public sealed class UpdateScreen : Screen
{
    private volatile UpdateProgress _progress = new(UpdateStatus.Checking);
    private TaskCompletionSource<bool>? _answer;
    private UiButton _yes = null!, _no = null!;
    private int _sw, _sh;
    private bool _leaving;
    private float _spinner;

    public override void LoadContent()
    {
        var vp = ScreenManager.Instance.GraphicsDevice.Viewport;
        _sw = vp.Width;
        _sh = vp.Height;
        _yes = new UiButton(new Rectangle(_sw / 2 - 210, _sh / 2 + 110, 200, 46), L("mono.update.install"), Assets.FontNormal, () => _answer?.TrySetResult(true));
        _no  = new UiButton(new Rectangle(_sw / 2 + 10,  _sh / 2 + 110, 200, 46), L("mono.update.later"), Assets.FontNormal, () => _answer?.TrySetResult(false));
        _ = RunAsync();
    }

    private async Task RunAsync()
    {
        bool launched = false;
        try
        {
            if (!UpdateService.Enabled) return;
            if (!UpdateCoordinator.TryBecomeLeader())
            {
                await UpdateCoordinator.WaitForLeaderAsync();   // another client is already updating
                return;
            }
            try
            {
                var progress = new Progress<UpdateProgress>(p => _progress = p);
                launched = await UpdateService.CheckAndInstallAsync(progress, (_, _) =>
                {
                    _answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    return _answer.Task;
                });
            }
            finally { UpdateCoordinator.Release(); }
        }
        catch (Exception ex) { CrashLogService.Write("Update check", ex); }
        finally
        {
            _leaving = true;
            _launched = launched;
        }
    }

    private volatile bool _launched;

    public override void Update(GameTime gameTime)
    {
        _spinner += (float)gameTime.ElapsedGameTime.TotalSeconds * 4f;
        if (_progress.Status == UpdateStatus.PendingConfirmation && _answer is { Task.IsCompleted: false })
        {
            _yes.Update();
            _no.Update();
        }
        if (!_leaving) return;
        _leaving = false;
        if (_launched) Game1.Instance.Exit();   // the installer starts the new version
        else ScreenManager.Instance.NavigateReplace(new MainMenuScreen());
    }

    public override void Draw(SpriteBatch sb)
    {
        var p = _progress;
        string text = p.Status switch
        {
            UpdateStatus.PendingConfirmation => LF("mono.update.confirm", p.PendingVersion ?? ""),
            UpdateStatus.Downloading         => p.Percent is double pct ? LF("mono.update.downloading_pct", (int)pct) : L("mono.update.downloading"),
            UpdateStatus.LaunchingInstaller  => L("mono.update.installing"),
            _                                => L("mono.update.checking"),
        };
        var font = Assets.FontNormal;
        var size = font.MeasureString(text);
        Gfx.Text(sb, font, Assets.SafeString(text), new Vector2((_sw - size.X) / 2f, _sh / 2f - 40), Theme.GoldSoft);

        if (p.Status == UpdateStatus.PendingConfirmation)
        {
            if (!string.IsNullOrWhiteSpace(p.PendingNotes))
            {
                int y = _sh / 2;
                foreach (var line in p.PendingNotes.Split('\n').Take(5))
                {
                    var s = Assets.SafeString(line.Trim());
                    var ls = Assets.FontSmall.MeasureString(s);
                    Gfx.Text(sb, Assets.FontSmall, s, new Vector2((_sw - ls.X) / 2f, y), Theme.Foreground);
                    y += 20;
                }
            }
            _yes.Draw(sb);
            _no.Draw(sb);
        }
        else if (p.Status == UpdateStatus.Downloading && p.Percent is double pct)
        {
            var bar = new Rectangle(_sw / 2 - 200, _sh / 2, 400, 14);
            Gfx.Rect(sb, bar, Theme.PanelDark);
            Gfx.Rect(sb, bar.X, bar.Y, (int)(bar.Width * Math.Clamp(pct / 100.0, 0, 1)), bar.Height, Theme.Gold);
            Gfx.Border(sb, bar, Theme.Gold * 0.6f);
        }
        else
        {
            // A few dots going round: still working.
            for (int i = 0; i < 8; i++)
            {
                float a = _spinner + i * MathF.PI / 4f;
                var at = new Vector2(_sw / 2f + MathF.Cos(a) * 16f, _sh / 2f + 10 + MathF.Sin(a) * 16f);
                Gfx.Rect(sb, (int)at.X - 2, (int)at.Y - 2, 4, 4, Theme.Gold * (0.2f + 0.1f * i));
            }
        }
    }

    private static string L(string key) => WorldDataService.Localize(key);
    private static string LF(string key, params object[] args) => WorldDataService.LocalizeFormat(key, args);
}
