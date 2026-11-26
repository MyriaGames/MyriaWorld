using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Myria.Lib.Core.Entities.NPCs;
using Myria.Mono.Services;

namespace Myria.Mono.UI;

/// <summary>
/// The "talking screen" — walks a List&lt;DialogLine&gt; one line at a time with its own distinct
/// visual treatment (a docked speaker-tag + text box, not another centered modal panel), instead
/// of collapsing a whole conversation into a single summary the way the old version of this class
/// did. Used for quest accept/return dialogue today; generic enough to reuse for a plain NPC
/// "talk" flavor-text conversation later (see Open's audioContextId parameter).
///
/// Each line optionally plays a voice clip via AudioService.PlayVoiceClip — if
/// Data/voice/{audioContextId}/{lineIndex}.wav doesn't exist, the line is silently text-only, so
/// nothing needs to know in advance whether a given line is voiced.
/// </summary>
public sealed class DialogueOverlay
{
    public bool IsOpen { get; private set; }
    public bool IsLastLine => _index >= _lines.Count - 1;

    private List<DialogLine> _lines = new();
    private int    _index;
    private string _speakerDisplayName = "";
    private string _audioContextId = "";
    private Action? _onFinished;
    private Action? _onCancelled;

    private const int BoxH  = 150;
    private const int PadX  = 28;
    private const int PadY  = 22;

    // ── Open / advance / cancel ──────────────────────────────────────────────

    /// <summary>
    /// Opens the talking screen over <paramref name="lines"/>. An empty list is treated as "this
    /// conversation has nothing authored" — it still opens with a single "..." line rather than
    /// silently skipping straight to <paramref name="onFinished"/>, so the caller's post-dialogue
    /// step (e.g. the quest accept/turn-in panel) never appears with zero transition.
    /// </summary>
    public void Open(string npcDisplayName, IReadOnlyList<DialogLine> lines, string audioContextId,
                      Action? onFinished = null, Action? onCancelled = null)
    {
        _speakerDisplayName = npcDisplayName;
        _lines       = lines.Count > 0 ? new List<DialogLine>(lines) : new List<DialogLine> { new() { Speaker = "npc", Text = "..." } };
        _index       = 0;
        _audioContextId = audioContextId;
        _onFinished  = onFinished;
        _onCancelled = onCancelled;
        IsOpen       = true;
        PlayCurrentLineAudio();
    }

    /// <summary>Advances to the next line, or — from the last line — closes and runs onFinished.</summary>
    public void Advance()
    {
        if (!IsOpen) return;
        if (IsLastLine)
        {
            IsOpen = false;
            _onFinished?.Invoke();
        }
        else
        {
            _index++;
            PlayCurrentLineAudio();
        }
    }

    /// <summary>Closes without running onFinished — the whole interaction is abandoned, not just
    /// the dialogue-reading step (matches Wpf's Decline being available throughout the reader).</summary>
    public void Cancel()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _onCancelled?.Invoke();
    }

    private void PlayCurrentLineAudio()
    {
        if (string.IsNullOrEmpty(_audioContextId)) return;
        string path = Path.Combine("Data", "voice", _audioContextId, $"{_index}.wav");
        AudioService.PlayVoiceClip(path);
    }

    // ── Speaker resolution ────────────────────────────────────────────────────

    private string ResolveSpeaker(DialogLine line)
    {
        string s = line.Speaker ?? "";
        if (s.Length == 0 || s.Equals("npc", StringComparison.OrdinalIgnoreCase))
            return _speakerDisplayName;
        if (s.Equals("player", StringComparison.OrdinalIgnoreCase) || s.Equals("Character", StringComparison.OrdinalIgnoreCase))
            return WorldDataService.Localize("mono.dialogue.you");
        if (s.StartsWith("npc:", StringComparison.OrdinalIgnoreCase))
            return s[4..]; // a specific other NPC id — no name registry lookup needed yet, id reads fine as a fallback
        return s; // literal speaker name authored directly in the data
    }

    // ── Draw ─────────────────────────────────────────────────────────────────

    public void Draw(SpriteBatch sb, int sw, int sh)
    {
        if (!IsOpen) return;
        var line = _lines[_index];
        string speaker = ResolveSpeaker(line);
        string text    = WorldDataService.Localize(line.Text);

        // Dim the scene so this reads as a focused conversation rather than another panel.
        Gfx.Rect(sb, 0, 0, sw, sh, new Color(0, 0, 0, 100));

        int boxW = Math.Min(sw - 160, 820);
        int bx   = (sw - boxW) / 2;
        int by   = sh - BoxH - 48;

        Gfx.Rect(sb, bx, by, boxW, BoxH, Theme.PanelBg);
        Gfx.Border(sb, new Rectangle(bx, by, boxW, BoxH), Theme.Gold, 2);

        // Speaker nameplate, overlapping the box's top edge like a name tag on a portrait frame —
        // the one deliberately different touch from the boxy centered sub-panels used elsewhere.
        var  spSz = Assets.FontNormal.MeasureString(speaker);
        var  tagR = new Rectangle(bx + 24, by - 18, (int)spSz.X + 32, 34);
        Gfx.Rect(sb, tagR, Theme.BlueActive);
        Gfx.Border(sb, tagR, Theme.Gold, 2);
        Gfx.TextCentered(sb, Assets.FontNormal, speaker, tagR, Theme.GoldSoft);

        DrawWrapped(sb, Assets.FontNormal, text, bx + PadX, by + PadY + 14, boxW - PadX * 2, Theme.Foreground);

        string continueHint = IsLastLine
            ? WorldDataService.Localize("mono.dialogue.continue")
            : WorldDataService.Localize("mono.dialogue.next");
        var hSz = Assets.FontSmall.MeasureString(continueHint);
        Gfx.Text(sb, Assets.FontSmall, continueHint,
            new Vector2(bx + boxW - hSz.X - 20, by + BoxH - 24), Theme.ForegroundDim);

        Gfx.Text(sb, Assets.FontSmall, WorldDataService.Localize("mono.dialogue.cancel"),
            new Vector2(bx + 20, by + BoxH - 24), Theme.ForegroundDim * 0.8f);
    }

    private static void DrawWrapped(SpriteBatch sb, SpriteFont font, string text, int x, int y, int maxW, Color color)
    {
        var words = text.Split(' ');
        var line  = new System.Text.StringBuilder();
        float lineW = 0f;
        float lineH = font.MeasureString("A").Y;

        foreach (var word in words)
        {
            float ww = font.MeasureString(word + " ").X;
            if (lineW + ww > maxW && line.Length > 0)
            {
                Gfx.Text(sb, font, line.ToString().TrimEnd(), new Vector2(x, y), color);
                y += (int)lineH + 4;
                line.Clear();
                lineW = 0f;
            }
            line.Append(word).Append(' ');
            lineW += ww;
        }
        if (line.Length > 0)
            Gfx.Text(sb, font, line.ToString().TrimEnd(), new Vector2(x, y), color);
    }
}
