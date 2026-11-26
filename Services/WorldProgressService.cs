using System.Text.Json;

namespace Myria.Mono.Services;

/// <summary>
/// Per-character world-exploration progress that Myria.Lib's Character has no field for:
/// which waypoints were discovered (needed for fast travel to mean anything across sessions)
/// and which navmesh faces were visited (the world map's revealed labels). Stored beside the
/// character as Data/saves/world-{name}.json — deliberately NOT named local-*.json, which
/// LocalSaveService.List() would list as a character.
/// </summary>
public static class WorldProgressService
{
    public sealed record Progress(List<int> DiscoveredWaypointRooms, List<int> VisitedFaces);

    private static string PathFor(string name) => Path.Combine("Data", "saves", $"world-{name}.json");

    public static void Save(string name, IEnumerable<int> discoveredWaypointRooms, IEnumerable<int> visitedFaces)
    {
        Directory.CreateDirectory(Path.Combine("Data", "saves"));
        File.WriteAllText(PathFor(name), JsonSerializer.Serialize(
            new Progress(discoveredWaypointRooms.Distinct().ToList(), visitedFaces.Distinct().ToList())));
    }

    /// <summary>Missing or corrupt files degrade to "nothing explored yet" rather than throwing —
    /// losing map progress is an annoyance, failing to enter the world would be a bug.</summary>
    public static Progress Load(string name)
    {
        try
        {
            string path = PathFor(name);
            if (File.Exists(path))
            {
                var p = JsonSerializer.Deserialize<Progress>(File.ReadAllText(path));
                if (p != null) return new Progress(p.DiscoveredWaypointRooms ?? new(), p.VisitedFaces ?? new());
            }
        }
        catch { /* fall through to empty */ }
        return new Progress(new(), new());
    }

    public static void Delete(string name)
    {
        string path = PathFor(name);
        if (File.Exists(path)) File.Delete(path);
    }
}
