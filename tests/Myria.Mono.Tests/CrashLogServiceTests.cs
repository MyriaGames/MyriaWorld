using Myria.Mono.Services;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// CrashLogService is the last line of diagnosis for a crash the player can't screenshot their
/// way around (a startup failure before any window exists, or a double-fault inside ErrorScreen
/// itself) — if Write() itself throws instead of degrading to "", the crash-reporting path
/// becomes the thing that crashes the process a second time, wiping out the original exception's
/// details in the process.
/// </summary>
public class CrashLogServiceTests
{
    [Fact]
    public void WritesAFileContainingTheStepAndException()
    {
        var ex = new InvalidOperationException("boom");

        string path = CrashLogService.Write("UnitTest", ex);

        Assert.False(string.IsNullOrEmpty(path));
        Assert.True(File.Exists(path));
        string content = File.ReadAllText(path);
        Assert.Contains("Step: UnitTest", content);
        Assert.Contains("InvalidOperationException", content);
        Assert.Contains("boom", content);

        File.Delete(path);
    }

    [Fact]
    public void EachCallProducesADistinctFile()
    {
        var ex = new Exception("first");
        string a = CrashLogService.Write("A", ex);
        string b = CrashLogService.Write("B", ex);

        Assert.NotEqual(a, b);

        File.Delete(a);
        File.Delete(b);
    }
}
