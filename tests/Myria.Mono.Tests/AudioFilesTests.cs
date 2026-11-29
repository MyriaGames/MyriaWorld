using Myria.Mono.Services;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>Data/audio/audio.json against the shipped files: every sound and track exists and decodes.</summary>
public class AudioFilesTests
{
    private static readonly AudioConfig Config = AudioConfig.Load();

    [Fact]
    public void EverySoundNamesAKnownSfx_AndItsFilesDecode()
    {
        Assert.NotEmpty(Config.Sfx);
        foreach (var (name, files) in Config.Sfx)
        {
            Assert.True(Enum.TryParse<AudioService.Sfx>(name, true, out _), name);
            foreach (var f in files)
            {
                using var src = AudioDecoders.Open(Path.Combine(AudioConfig.Root, "sfx", f));
                var buf = new float[1024 * src.Channels];
                Assert.True(src.Read(buf, buf.Length) > 0, f);
            }
        }
    }

    [Fact]
    public void EverySoundFile_DecodesToPcm_OffTheMainThread()
    {
        // AudioService decodes these on a background thread at start-up (no audio device involved).
        var files = Config.Sfx.Values.SelectMany(v => v).Distinct().ToList();
        var results = new System.Collections.Concurrent.ConcurrentBag<AudioDecoders.Pcm>();
        Parallel.ForEach(files, f => results.Add(AudioDecoders.DecodePcm(Path.Combine(AudioConfig.Root, "sfx", f))));
        Assert.Equal(files.Count, results.Count);
        Assert.All(results, p =>
        {
            Assert.True(p.Bytes.Length > 0 && p.Bytes.Length % 2 == 0);   // whole 16-bit samples
            Assert.InRange(p.SampleRate, 8000, 96000);
        });
    }

    [Theory]
    [InlineData("menu")] [InlineData("town")] [InlineData("field")] [InlineData("dungeon")]
    [InlineData("interior")] [InlineData("battle")] [InlineData("death")]
    public void EveryMusicContext_HasTracksThatDecode_OggAndMp3(string context)
    {
        Assert.True(Config.Music.TryGetValue(context, out var tracks) && tracks.Count > 0, context);
        foreach (var t in tracks)
        {
            using var src = AudioDecoders.Open(Path.Combine(AudioConfig.Root, "music", t));
            Assert.InRange(src.SampleRate, 8000, 96000);
            Assert.InRange(src.Channels, 1, 2);
            var buf = new float[4096 * src.Channels];
            Assert.True(src.Read(buf, buf.Length) > 0, t);
        }
    }
}
