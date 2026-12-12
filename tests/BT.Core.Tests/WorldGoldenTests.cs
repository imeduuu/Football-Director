using System;
using System.IO;
using System.Linq;
using System.Text;
using BT.Core.Domain;
using Xunit;

namespace BT.Core.Tests;

/// <summary>Golden world hashes (GDD 20.5, 20.7): the same seed and generator version must reproduce the same bytes.</summary>
[Collection(HeavyWorldgenCollection.Name)]
public sealed class WorldGoldenTests
{
    // goldenSeed (GDD 20.5): the fixture seed whose 10- and 20-club worlds are pinned by tests/golden/world_{10,20}.hash.
    // 42 was kept because its 20-club world has 0 players with OVR 85+, inside the required 0-2 interval.
    // Changing the generator version, parameters, pools or algorithm changes these hashes on purpose.
    private const ulong GoldenSeed = 42;

    [Theory]
    [InlineData(10)]
    [InlineData(20)]
    public void GoldenSeedWorldHashMatchesCommittedHash(int clubs)
    {
        var expected = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "golden", $"world_{clubs}.hash"), Encoding.ASCII).Trim();
        Assert.Equal(expected, WorldSerializer.ComputeHash(WorldTestSupport.Generate(clubs, GoldenSeed)));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(20)]
    public void TwoGenerationsOfTheGoldenSeedGiveTheSameHash(int clubs)
    {
        var first = WorldSerializer.ComputeHash(WorldTestSupport.Generate(clubs, GoldenSeed));
        var second = WorldSerializer.ComputeHash(WorldTestSupport.Generate(clubs, GoldenSeed));
        Assert.Equal(first, second);
        Assert.Matches("^[0-9a-f]{16}$", first);
    }

    [Fact]
    public void GoldenTwentyClubWorldHasZeroToTwoPlayersWithOvr85Plus()
    {
        var world = WorldTestSupport.Generate(20, GoldenSeed);
        Assert.InRange(world.Players.Count(p => p.Ovr >= 85), 0, 2);
    }
}
