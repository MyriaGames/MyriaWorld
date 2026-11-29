using System.Text.Json;
using Microsoft.Xna.Framework.Audio;

namespace Myria.Mono.Services;

/// <summary>Data/audio/audio.json: sound variants per <see cref="AudioService.Sfx"/> and music playlists.</summary>
public sealed class AudioConfig
{
    public float MusicVolume { get; init; } = 0.45f;
    public Dictionary<string, List<string>> Sfx   { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, List<string>> Music { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public const string Root = "Data/audio";

    public static AudioConfig Load(string root = Root)
    {
        try
        {
            string path = Path.Combine(root, "audio.json");
            if (!File.Exists(path)) return new AudioConfig();
            return JsonSerializer.Deserialize<AudioConfig>(File.ReadAllText(path),
                       new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip })
                   ?? new AudioConfig();
        }
        catch { return new AudioConfig(); }
    }
}

/// <summary>A decoder handing out interleaved float samples (-1..1): OGG Vorbis or MP3.</summary>
public interface ISampleSource : IDisposable
{
    int Channels   { get; }
    int SampleRate { get; }
    /// <summary>Reads up to <paramref name="count"/> samples; 0 at the end.</summary>
    int Read(float[] buffer, int count);
}

public static class AudioDecoders
{
    public static ISampleSource Open(string path) =>
        Path.GetExtension(path).Equals(".mp3", StringComparison.OrdinalIgnoreCase) ? new Mp3Source(path) : new VorbisSource(path);

    /// <summary>A whole file as 16-bit PCM, ready for a SoundEffect. Pure CPU work: safe on any thread.</summary>
    public sealed record Pcm(byte[] Bytes, int SampleRate, AudioChannels Channels);

    public static Pcm DecodePcm(string path)
    {
        using var src = Open(path);
        var bytes = new List<byte>();
        var floats = new float[4096 * src.Channels];
        var chunk = new byte[floats.Length * 2];
        int n;
        while ((n = src.Read(floats, floats.Length)) > 0)
        {
            ToPcm16(floats, n, chunk);
            bytes.AddRange(new ArraySegment<byte>(chunk, 0, n * 2));
        }
        return new Pcm(bytes.ToArray(), src.SampleRate, src.Channels == 1 ? AudioChannels.Mono : AudioChannels.Stereo);
    }

    /// <summary>A whole file decoded into a SoundEffect (short effects only; main thread).</summary>
    public static SoundEffect LoadEffect(string path)
    {
        var pcm = DecodePcm(path);
        return new SoundEffect(pcm.Bytes, pcm.SampleRate, pcm.Channels);
    }

    /// <summary>Floats to little-endian 16-bit PCM.</summary>
    public static void ToPcm16(float[] src, int count, byte[] dst)
    {
        for (int i = 0; i < count; i++)
        {
            short s = (short)(Math.Clamp(src[i], -1f, 1f) * short.MaxValue);
            dst[2 * i] = (byte)(s & 0xFF); dst[2 * i + 1] = (byte)((s >> 8) & 0xFF);
        }
    }

    private sealed class VorbisSource : ISampleSource
    {
        private readonly NVorbis.VorbisReader _r;
        public VorbisSource(string path) => _r = new NVorbis.VorbisReader(path);
        public int Channels => _r.Channels;
        public int SampleRate => _r.SampleRate;
        public int Read(float[] buffer, int count) => _r.ReadSamples(buffer, 0, count - count % Channels);
        public void Dispose() => _r.Dispose();
    }

    private sealed class Mp3Source : ISampleSource
    {
        private readonly NLayer.MpegFile _f;
        public Mp3Source(string path) => _f = new NLayer.MpegFile(path);
        public int Channels => _f.Channels;
        public int SampleRate => _f.SampleRate;
        public int Read(float[] buffer, int count) => _f.ReadSamples(buffer, 0, count - count % Channels);
        public void Dispose() => _f.Dispose();
    }
}
