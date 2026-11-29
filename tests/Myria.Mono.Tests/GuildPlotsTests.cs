using System.Numerics;
using Myria.Lib.Core.Entities;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.Maps;
using Myria.Lib.Core.Systems.Enums;
using Myria.Mono.Lib.Guilds;
using Myria.Mono.Lib.Navigation;
using Myria.Mono.Lib.Net;
using Myria.Mono.Lib.Simulation;
using Myria.Mono.Lib.Spawning;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>MP7 slice 3: the guild interior plots baked into world.json, and the face gate.</summary>
[Collection("GameData")]
public class GuildPlotsTests
{
    private static readonly NavMesh Mesh = WorldData.LoadNavMesh();
    private static readonly GuildPlots Plots = GuildPlots.From(Mesh);

    [Fact]
    public void TheWorld_Has32Plots_AfterEveryOverworldFace()
    {
        Assert.Equal(32, Plots.Count);
        Assert.Equal(Mesh.Faces.Length, Plots.FirstFace + Plots.Count * GuildPlots.RoomsPerPlot);
        Assert.All(Mesh.Faces.Take(Plots.FirstFace), f => Assert.False(GuildPlots.IsInterior(f)));   // old indices unchanged
        Assert.All(Mesh.Faces.Skip(Plots.FirstFace), f => Assert.True(GuildPlots.IsInterior(f) && f.RoomId is null));
    }

    [Fact]
    public void EachPlot_IsCutOffFromTheOverworld_AndItsRoomsConnectThroughTheHall()
    {
        for (int plot = 0; plot < Plots.Count; plot++)
        {
            int Face(GuildRoomType r) => Plots.FaceOf(plot, r);
            HashSet<int> Neighbours(GuildRoomType r) => Mesh.Faces[Face(r)].Portals.Select(p => p.Face).ToHashSet();

            foreach (var room in Enum.GetValues<GuildRoomType>())
            {
                Assert.Equal((plot, room), Plots.RoomAt(Face(room)));
                Assert.All(Neighbours(room), n => Assert.Equal(plot, Plots.RoomAt(n)?.Plot));   // never leads outside
            }
            Assert.Equal([Face(GuildRoomType.Deposit), Face(GuildRoomType.Treasury), Face(GuildRoomType.OfficersHall)],
                         Neighbours(GuildRoomType.GatheringPlace).Order());
            Assert.Equal([Face(GuildRoomType.OfficersHall)], Neighbours(GuildRoomType.LeaderOffice));

            Assert.Equal(Face(GuildRoomType.GatheringPlace), Mesh.FindFaceIndex(Plots.EntrySpot(plot)));
            Assert.Equal(Face(GuildRoomType.GatheringPlace), Mesh.FindFaceIndex(Plots.ExitDoor(plot)));
            Assert.True(Vector2.Distance(Plots.EntrySpot(plot), Plots.ExitDoor(plot)) > GuildHallRules.DoorRange);
        }
        Assert.Null(Plots.RoomAt(0));
    }

    [Fact]
    public void TheFaceGate_StopsWalkingIntoALockedRoom()
    {
        var sim = new WorldSim(Mesh, SpawnZoneLayout.Build(Mesh, _ => false), _ => null, (_, _) => true, () => false);
        var p = sim.AddPlayer(1, new Character("Gate", new Stats()) { Class = CharacterClass.Knight }, Plots.EntrySpot(0));
        int deposit = Plots.FaceOf(0, GuildRoomType.Deposit);
        sim.CanEnterFace = (_, face) => face != deposit;

        sim.SetMoveDirection(1, new Vector2(-1, 0));                     // west, toward the deposit
        for (int i = 0; i < 200; i++) sim.Tick(0.05f);
        Assert.Equal(Plots.FaceOf(0, GuildRoomType.GatheringPlace), p.Face);

        sim.CanEnterFace = null;
        for (int i = 0; i < 100; i++) sim.Tick(0.05f);
        Assert.Equal(deposit, p.Face);
    }
}
