using Myria.Mono.Services;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// List() is called from CharacterSelectScreen before any game data is loaded, so it can't go
/// through CharacterService — it peeks at the raw JSON instead, and has to understand two shapes:
/// the bare format LocalSaveService.Save() itself writes, and the "{ Character: {...} }" wrapper
/// CharacterService.SaveCharacter() (used by the server-backed save path Character sharing this
/// file format may take later) produces. Losing either branch means a save silently disappears
/// from the character-select list — not a crash, just a character a player can no longer see or
/// load, which reads as data loss.
/// </summary>
public class LocalSaveServiceListTests
{
    private static string SaveDir => Path.Combine("Data", "saves");

    private static string WriteSave(string fileNameWithoutExt, string json)
    {
        Directory.CreateDirectory(SaveDir);
        var path = Path.Combine(SaveDir, $"{fileNameWithoutExt}.json");
        File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    public void ReadsANameFromTheBareFormat()
    {
        var path = WriteSave("local-list-bare-test",
            """{ "Name": "BareHero", "Race": "Human", "Class": "Warrior", "Level": 4 }""");
        try
        {
            var summary = LocalSaveService.List().SingleOrDefault(s => s.Name == "BareHero");
            Assert.NotNull(summary);
            Assert.Equal("Human", summary!.Race);
            Assert.Equal("Warrior", summary.Class);
            Assert.Equal(4, summary.Level);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ReadsANameFromTheCharacterWrapperFormat()
    {
        var path = WriteSave("local-list-wrapped-test",
            """{ "Character": { "Name": "WrappedHero", "Race": "Elf", "Class": "Mage", "Level": 7 } }""");
        try
        {
            var summary = LocalSaveService.List().SingleOrDefault(s => s.Name == "WrappedHero");
            Assert.NotNull(summary);
            Assert.Equal("Elf", summary!.Race);
            Assert.Equal("Mage", summary.Class);
            Assert.Equal(7, summary.Level);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void SkipsACorruptSaveInsteadOfThrowing()
    {
        var path = WriteSave("local-list-corrupt-test", "{ not valid json");
        try
        {
            // Must not throw, and must not surface a bogus entry for the corrupt file.
            var result = LocalSaveService.List();
            Assert.DoesNotContain(result, s => s.Name == "");
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ALeftoverTempFile_FromAnInterruptedSave_IsNotACharacter()
    {
        // Saves are written atomically (AtomicFile: temp file, then one move); a crash between the
        // two can leave "local-X.json.<guid>.tmp" behind, which must not show up in the list.
        Directory.CreateDirectory(SaveDir);
        var tmp = Path.Combine(SaveDir, $"local-list-tmp-test.json.{Guid.NewGuid():N}.tmp");
        File.WriteAllText(tmp, """{ "Name": "TempGhost", "Race": "Human", "Class": "Warrior", "Level": 1 }""");
        try { Assert.DoesNotContain(LocalSaveService.List(), s => s.Name == "TempGhost"); }
        finally { File.Delete(tmp); }
    }

    [Fact]
    public void Settings_AreWrittenWholeOrNotAtAll_LeavingNoTempFiles()
    {
        SettingsService.Save();
        Assert.Empty(Directory.GetFiles("Data", "settings.json.*.tmp"));
        Assert.True(File.Exists(Path.Combine("Data", "settings.json")));
    }

    [Fact]
    public void OmitsASaveWithNoName()
    {
        var path = WriteSave("local-list-noname-test",
            """{ "Race": "Human", "Class": "Warrior", "Level": 1 }""");
        try
        {
            Assert.DoesNotContain(LocalSaveService.List(), s => s.Race == "Human" && s.Class == "Warrior");
        }
        finally { File.Delete(path); }
    }
}
