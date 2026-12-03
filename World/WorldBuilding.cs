using Microsoft.Xna.Framework;

namespace Myria.Mono.World;

/// <summary>A building in a town: its NPC (empty: a plain house) stands at (CenterX, CenterZ), in
/// front of the door; <paramref name="House"/> is the building's own centre (null: set back from
/// the NPC, away from its face's centre).</summary>
public sealed record WorldBuilding(string Name, string NpcId, float CenterX, float CenterZ, Vector2? House = null);
