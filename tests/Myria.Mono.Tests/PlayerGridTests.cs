using System.Numerics;
using Myria.Lib.Core.Entities;
using Myria.Lib.Core.Entities.Characters;
using Myria.Mono.Lib.Navigation;
using Myria.Mono.Lib.Simulation;
using Myria.Mono.Lib.Spawning;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>NA4: the player grid finds exactly who a plain scan would, also after moves.</summary>
public class PlayerGridTests
{
    private static readonly NavMesh Big = new(
        [new(-1000, -1000), new(1000, -1000), new(1000, 1000), new(-1000, 1000)],
        [new NavFace { VertexIndices = [0, 1, 2, 3] }]);

    private static WorldSim NewSim() => new(Big, SpawnZoneLayout.Build(Big, _ => false), _ => null, (_, _) => true, () => false);

    [Fact]
    public void PlayersWithin_MatchesAPlainScan_ForAnyRadius_AndAfterMoves()
    {
        var sim = NewSim();
        var rng = new Random(7);
        for (int i = 1; i <= 300; i++)
            sim.AddPlayer(i, new Character($"P{i}", new Stats()), new Vector2(rng.Next(-900, 900), rng.Next(-900, 900)));

        void Check()
        {
            for (int q = 0; q < 50; q++)
            {
                var at = new Vector2(rng.Next(-950, 950), rng.Next(-950, 950));
                float radius = rng.Next(1, 250);                 // also more than one 80-unit cell
                var expected = sim.Players.Where(p => Vector2.Distance(p.Position, at) <= radius).Select(p => p.Id).Order();
                Assert.Equal(expected, sim.PlayersWithin(at, radius).Select(p => p.Id).Order());
            }
        }

        Check();
        foreach (var p in sim.Players.Take(100).ToList()) sim.Teleport(p.Id, new Vector2(rng.Next(-900, 900), rng.Next(-900, 900)));
        foreach (int id in Enumerable.Range(150, 50)) sim.RemovePlayer(id);
        foreach (var p in sim.Players.Skip(20).Take(60)) sim.SetMoveDirection(p.Id, new Vector2(1, 0.5f));
        for (int t = 0; t < 40; t++) sim.Tick(0.1f);
        Check();
    }
}
