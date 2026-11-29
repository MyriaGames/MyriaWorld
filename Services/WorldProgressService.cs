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
    /// <param name="PosX">Last saved world X (navmesh plane). Null in files written before positions were saved.</param>
    /// <param name="PosZ">Last saved world Z (navmesh plane).</param>
    public sealed record Progress(List<int> DiscoveredWaypointRooms, List<int> VisitedFaces,
                                  float? PosX = null, float? PosZ = null);

    private static string PathFor(string name) => Path.Combine("Data", "saves", $"world-{name}.json");

    public static void Save(string name, IEnumerable<int> discoveredWaypointRooms, IEnumerable<int> visitedFaces,
                            (float X, float Z)? position = null)
    {
        Directory.CreateDirectory(Path.Combine("Data", "saves"));
        Myria.Lib.Core.Utils.AtomicFile.WriteAllText(PathFor(name), JsonSerializer.Serialize(
            new Progress(discoveredWaypointRooms.Distinct().ToList(), visitedFaces.Distinct().ToList(),
                         position?.X, position?.Z)));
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
                if (p != null)
                {
                    // Reject NaN/Infinity from a hand-edited or damaged file; the caller falls back.
                    bool posOk = p.PosX is { } x && p.PosZ is { } z && float.IsFinite(x) && float.IsFinite(z);
                    return new Progress(p.DiscoveredWaypointRooms ?? new(), p.VisitedFaces ?? new(),
                                        posOk ? p.PosX : null, posOk ? p.PosZ : null);
                }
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
