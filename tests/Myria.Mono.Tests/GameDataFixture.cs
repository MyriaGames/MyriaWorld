using Myria.Lib.Core.Services;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// Loads the real Data/common/*.json content once for the whole test run via
/// GameService.InitializeGame(), exactly as Myria.Lib.Tests and Myria.Wpf.Tests do. Must run
/// exactly once per process and be shared — never re-initialized per test class.
/// </summary>
public sealed class GameDataFixture
{
    public GameDataFixture()
    {
        GameService.InitializeGame();
    }
}

/// <summary>
/// Apply <c>[Collection("GameData")]</c> to any test class whose tests rely on loaded content
/// (items, quests, ...). Tests that construct everything by hand don't need this collection.
/// </summary>
[CollectionDefinition("GameData")]
public sealed class GameDataCollection : ICollectionFixture<GameDataFixture>
{
}
