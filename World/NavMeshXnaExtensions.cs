using Microsoft.Xna.Framework;

namespace Myria.Mono.World;

/// <summary>
/// MonoGame-typed overloads for the graphics-free <see cref="NavMesh"/> in Myria.Mono.Lib, which
/// works in System.Numerics. MonoGame converts System.Numerics vectors to its own implicitly, but
/// not the other way, so these keep client call sites like <c>FindFaceIndex(new Vector2(x, z))</c>
/// compiling unchanged. (C# picks an extension method only when no instance method fits, which is
/// exactly the case for an XNA argument.)
/// </summary>
public static class NavMeshXnaExtensions
{
    public static int FindFaceIndex(this NavMesh mesh, Vector2 xz) => mesh.FindFaceIndex(xz.ToNumerics());

    public static NavFace? FaceAt(this NavMesh mesh, Vector2 xz) => mesh.FaceAt(xz.ToNumerics());

    public static bool Encloses(this Wall wall, Vector2 p) => wall.Encloses(p.ToNumerics());

    public static float DistanceTo(this WallSet walls, Vector2 p) => walls.DistanceTo(p.ToNumerics());

    public static float DistanceTo(this Brook brook, Vector2 p) => brook.DistanceTo(p.ToNumerics());

    public static bool Contains(this Lake lake, Vector2 p) => lake.Contains(p.ToNumerics());

    public static float DistanceTo(this Trail trail, Vector2 p) => trail.DistanceTo(p.ToNumerics());

    /// <summary><see cref="WallSet.DistanceToSegment"/> for MonoGame vectors.</summary>
    public static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b) =>
        WallSet.DistanceToSegment(p.ToNumerics(), a.ToNumerics(), b.ToNumerics());
}
