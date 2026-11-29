using Myria.Mono.Screens;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>The credits text players see: markup gone, links written out, names spelt right.</summary>
public class CreditsScreenTests
{
    [Fact]
    public void Plain_WritesLinksOut_DropsMarkup_AndKeepsPolishLetters()
    {
        Assert.Equal("Fantasy RPG Icons, OpenGameArt (https://opengameart.org/content/x)",
            CreditsScreen.Plain("**Fantasy RPG Icons**, [OpenGameArt](https://opengameart.org/content/x)"));
        Assert.Equal("www.jwbjerk.com/art", CreditsScreen.Plain("[www.jwbjerk.com/art](http://www.jwbjerk.com/art)"));
        Assert.Equal("Pan długa ryba", CreditsScreen.Plain("Pan długa ryba"));
        Assert.Equal("Data/art/skills", CreditsScreen.Plain("`Data/art/skills`"));
    }

    [Fact]
    public void TheCreditsFile_NamesEveryArtistWhoseWorkShips()
    {
        string md = File.ReadAllText(Path.Combine("..", "..", "..", "..", "..", "CREDITS.md"));
        foreach (var who in new[] { "J. W. Bjerk", "CC-BY 3.0", "Drummyfish", "Pan długa ryba", "Kay Lousberg", "Kenney",
                                    "Aureolus_Omicron", "cynicmusic", "iamoneabe", "Gelasio", "Cinzel" })
            Assert.Contains(who, md);
    }
}
