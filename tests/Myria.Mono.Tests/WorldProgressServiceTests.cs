using Myria.Mono.Services;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// Discovered waypoints are what make fast travel usable across sessions — without persistence a
/// player would have to re-walk to every waypoint each launch. Also pins that the file can never be
/// mistaken for a character save (LocalSaveService.List globs "local-*.json") and that a corrupt
/// file degrades to "nothing explored" instead of blocking entry to the world.
/// </summary>
public class WorldProgressServiceTests
{
    private const string Name = "ProgressTestChar";

    [Fact]
    public void RoundTripsDiscoveredWaypointsAndVisitedFaces()
    {
        try
        {
            WorldProgressService.Save(Name, new[] { 3, 7, 3 }, new[] { 0, 1, 2 });
            var p = WorldProgressService.Load(Name);
            Assert.Equal(new[] { 3, 7 }, p.DiscoveredWaypointRooms);
            Assert.Equal(new[] { 0, 1, 2 }, p.VisitedFaces);
        }
        finally { WorldProgressService.Delete(Name); }
    }

    [Fact]
    public void MissingFileLoadsAsEmpty()
    {
        var p = WorldProgressService.Load("definitely_no_such_character");
        Assert.Empty(p.DiscoveredWaypointRooms);
        Assert.Empty(p.VisitedFaces);
    }

    [Fact]
    public void CorruptFileLoadsAsEmptyInsteadOfThrowing()
    {
        Directory.CreateDirectory(Path.Combine("Data", "saves"));
        string path = Path.Combine("Data", "saves", $"world-{Name}.json");
        File.WriteAllText(path, "{ not json");
        try
        {
            var p = WorldProgressService.Load(Name);
            Assert.Empty(p.DiscoveredWaypointRooms);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void RoundTripsSavedPosition()
    {
        try
        {
            WorldProgressService.Save(Name, new[] { 1 }, new[] { 1 }, (12.5f, -40.25f));
            var p = WorldProgressService.Load(Name);
            Assert.Equal(12.5f, p.PosX);
            Assert.Equal(-40.25f, p.PosZ);
        }
        finally { WorldProgressService.Delete(Name); }
    }

    [Fact]
    public void FileWrittenBeforePositionsExistedLoadsWithoutPosition()
    {
        Directory.CreateDirectory(Path.Combine("Data", "saves"));
        string path = Path.Combine("Data", "saves", $"world-{Name}.json");
        File.WriteAllText(path, """{"DiscoveredWaypointRooms":[4],"VisitedFaces":[2]}""");
        try
        {
            var p = WorldProgressService.Load(Name);
            Assert.Equal(new[] { 4 }, p.DiscoveredWaypointRooms);
            Assert.Null(p.PosX);
            Assert.Null(p.PosZ);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("""{"DiscoveredWaypointRooms":[],"VisitedFaces":[],"PosX":5}""")]             // half a position
    [InlineData("""{"DiscoveredWaypointRooms":[],"VisitedFaces":[],"PosX":"NaN","PosZ":1}""")] // not finite
    public void IncompleteOrInvalidPositionIsDropped(string json)
    {
        Directory.CreateDirectory(Path.Combine("Data", "saves"));
        string path = Path.Combine("Data", "saves", $"world-{Name}.json");
        File.WriteAllText(path, json);
        try
        {
            var p = WorldProgressService.Load(Name);
            Assert.Null(p.PosX);
            Assert.Null(p.PosZ);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ProgressFileIsNotListedAsACharacter()
    {
        try
        {
            WorldProgressService.Save(Name, new[] { 1 }, new[] { 1 });
            Assert.DoesNotContain(LocalSaveService.List(), c => c.Name == Name);
        }
        finally { WorldProgressService.Delete(Name); }
    }
}
