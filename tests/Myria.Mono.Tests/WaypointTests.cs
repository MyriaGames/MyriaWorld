using System.Numerics;
using Myria.Lib.Core.Entities;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.Maps;
using Myria.Lib.Core.Systems.Enums;
using Myria.Mono.Lib.Navigation;
using Myria.Mono.Lib.Simulation;
using Myria.Mono.Lib.Spawning;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// Waypoint shrines in the shared simulation: discovery, fast travel and respawn. The Mono realm
/// runs these rules for online players and stores what they discovered, so the client can't fake
/// a discovery or a trip.
/// </summary>
[Collection("GameData")]
public class WaypointTests
{
    // Face 0: Royas (room 1), x 0..100. Face 1: a road (room 50), x 100..200. Face 2: Hydea (room 9), x 200..300.
    private static readonly NavMesh Mesh = new(
        [new(0, 0), new(100, 0), new(200, 0), new(300, 0), new(0, 100), new(100, 100), new(200, 100), new(300, 100)],
        [
            new NavFace { VertexIndices = [0, 1, 5, 4], RoomId = 1,  Terrain = "city" },
            new NavFace { VertexIndices = [1, 2, 6, 5], RoomId = 50, Terrain = "road" },
            new NavFace { VertexIndices = [2, 3, 7, 6], RoomId = 9,  Terrain = "city" },
        ]);

    private static WorldSim NewSim() => new(Mesh, SpawnZoneLayout.Build(Mesh, _ => false),
        roomById: _ => null, canEnter: (_, _) => true, isNight: () => false, rng: new Random(1),
        waypoints: Waypoints.Build(Mesh));

    private static Character Knight()
    {
        var c = new Character("WpTest", new Stats { Strength = 10 }) { Class = CharacterClass.Knight };
        c.CurrentHealth = c.MaxHealth;
        return c;
    }

    [Fact]
    public void Build_PutsOneShrinePerCity_AtTheCentreOfItsFace()
    {
        var wps = Waypoints.Build(Mesh);
        Assert.Equal([1, 9], wps.Select(w => w.RoomId).Order());
        Assert.Equal(new Vector2(50, 50), wps.Single(w => w.RoomId == 1).Position);
        Assert.NotNull(Waypoints.TravelSpot(Mesh, wps[0]));
    }

    [Fact]
    public void EnteringACity_DiscoversItsShrine_Once()
    {
        var sim = NewSim();
        var p = sim.AddPlayer(1, Knight(), new Vector2(150, 50));    // on the road
        Assert.Empty(p.DiscoveredWaypoints);

        sim.SetMoveDirection(1, new Vector2(1, 0));
        for (int i = 0; i < 20; i++) sim.Tick(0.5f);                // walks into Hydea

        Assert.Equal([9], p.DiscoveredWaypoints);
        Assert.Single(sim.DrainEvents().OfType<WaypointDiscoveredEvent>(), e => e.Waypoint.RoomId == 9);
    }

    [Fact]
    public void SavedDiscoveries_AreRestored_UnknownRoomsIgnored()
    {
        var p = NewSim().AddPlayer(1, Knight(), new Vector2(150, 50), discoveredWaypoints: [9, 12345]);
        Assert.Equal([9], p.DiscoveredWaypoints);
    }

    [Fact]
    public void Travel_NeedsToStandAtAShrine_AndToKnowTheDestination()
    {
        var sim = NewSim();
        var p = sim.AddPlayer(1, Knight(), new Vector2(150, 50));
        Assert.Equal(TravelResult.NotAtWaypoint, sim.TravelTo(1, 9));

        sim.Teleport(1, new Vector2(52, 50));                        // at the Royas shrine
        Assert.Equal(TravelResult.NotDiscovered, sim.TravelTo(1, 9)); // never been to Hydea
        Assert.Contains(1, p.DiscoveredWaypoints);                    // standing in Royas found it

        sim.Teleport(1, new Vector2(252, 50));                        // Hydea
        sim.Teleport(1, new Vector2(52, 50));
        sim.DrainEvents();
        Assert.Equal(TravelResult.Travelled, sim.TravelTo(1, 9));
        Assert.Equal(2, p.Face);
        Assert.Contains(sim.DrainEvents(), e => e is TravelledEvent t && t.Waypoint.RoomId == 9);
    }

    [Fact]
    public void Respawn_AtTheNearestDiscoveredShrine()
    {
        var sim = NewSim();
        var c = Knight();
        var p = sim.AddPlayer(1, c, new Vector2(250, 50), discoveredWaypoints: [1]);   // in Hydea: finds 9 too
        sim.Teleport(1, new Vector2(190, 50));                         // dies on the road, near Hydea
        c.CurrentHealth = 0;
        p.IsDead = true;

        sim.RespawnAtNearestWaypoint(1);

        Assert.False(p.IsDead);
        Assert.Equal(c.MaxHealth, c.CurrentHealth);
        Assert.Equal(2, p.Face);                                        // Hydea, the nearer one
        Assert.True(Vector2.Distance(p.Position, new Vector2(250, 50)) < 3f);
    }
}
