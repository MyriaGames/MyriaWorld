using Microsoft.Xna.Framework.Audio;

namespace Myria.Mono.Services;

/// <summary>
/// Background music: a playlist per context (menu, town, field, dungeon, interior, battle, death;
/// Data/audio/audio.json), streamed from OGG/MP3 through a DynamicSoundEffectInstance. Changing the
/// context fades the current track out and the new one in; a playlist plays its tracks in turn
/// ("death" plays once). <see cref="Update"/> runs every frame on the main thread. Silent if the
/// files are missing or audio fails.
/// </summary>
public static class MusicPlayer
{
    private const float FadeOut = 1.2f, FadeIn = 1.5f;
    private const int ChunkFrames = 4096;

    private static AudioConfig _cfg = new();
    private static bool _ready;
    private static string? _context;          // wanted
    private static string? _playingContext;   // what the current track belongs to
    private static readonly Dictionary<string, int> _next = new(StringComparer.OrdinalIgnoreCase);

    private static ISampleSource? _src;
    private static DynamicSoundEffectInstance? _inst;
    private static float _gain;               // 0..1 fade
    private static bool _fadingOut;
    private static float[] _floats = [];
    private static byte[] _bytes = [];

    /// <summary>Music volume (0..1) on top of the master volume; from settings.</summary>
    public static float Volume { get; set; } = 1f;

    public static string? Context => _context;

    public static void Init(AudioConfig cfg)
    {
        _cfg = cfg;
        _ready = cfg.Music.Count > 0;
    }

    /// <summary>Asks for a context's music; nothing happens if it's already the one playing.</summary>
    public static void SetContext(string context)
    {
        if (!_ready || context == _context) return;
        _context = context;
        if (_inst != null) _fadingOut = true; else StartNext();
    }

    public static void Update(float dt)
    {
        if (!_ready) return;
        try
        {
            if (_fadingOut)
            {
                _gain -= dt / FadeOut;
                if (_gain <= 0f) { Stop(); _fadingOut = false; StartNext(); }
            }
            else if (_inst != null && _gain < 1f) _gain = Math.Min(1f, _gain + dt / FadeIn);

            if (_inst == null) return;
            _inst.Volume = Math.Clamp(_cfg.MusicVolume * Volume * AudioService.EffectiveVolume(1f) * _gain, 0f, 1f);

            while (_inst != null && _inst.PendingBufferCount < 3)
            {
                int n = _src!.Read(_floats, _floats.Length);
                if (n <= 0)
                {
                    // End of the track: the next one of the same playlist (death plays once).
                    if (_inst.PendingBufferCount > 0) break;
                    bool once = string.Equals(_playingContext, "death", StringComparison.OrdinalIgnoreCase);
                    Stop();
                    if (!once) StartNext(fadeIn: false);
                    return;
                }
                AudioDecoders.ToPcm16(_floats, n, _bytes);
                _inst.SubmitBuffer(_bytes, 0, n * 2);
            }
        }
        catch { Stop(); }
    }

    private static void StartNext(bool fadeIn = true)
    {
        if (_context is null || !_cfg.Music.TryGetValue(_context, out var list) || list.Count == 0) return;
        int i = _next.GetValueOrDefault(_context);
        _next[_context] = (i + 1) % list.Count;
        string path = Path.Combine(AudioConfig.Root, "music", list[i % list.Count]);
        if (!File.Exists(path)) return;
        try
        {
            _src = AudioDecoders.Open(path);
            _inst = new DynamicSoundEffectInstance(_src.SampleRate, _src.Channels == 1 ? AudioChannels.Mono : AudioChannels.Stereo);
            _floats = new float[ChunkFrames * _src.Channels];
            _bytes = new byte[_floats.Length * 2];
            _playingContext = _context;
            _gain = fadeIn ? 0f : 1f;
            _inst.Volume = 0f;
            _inst.Play();
        }
        catch { Stop(); }
    }

    private static void Stop()
    {
        try { _inst?.Stop(); } catch { }
        _inst?.Dispose(); _inst = null;
        _src?.Dispose(); _src = null;
        _playingContext = null;
    }

    public static void Dispose() { Stop(); _ready = false; }
}
