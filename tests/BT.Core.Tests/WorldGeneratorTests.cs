using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using BT.Core.Domain;
using Xunit;

namespace BT.Core.Tests;

/// <summary>Whole-world generation: reproducibility, versioning, name registry and canonical serialization (GDD 20.7, 20.8).</summary>
[Collection(HeavyWorldgenCollection.Name)]
public sealed class WorldGeneratorTests
{
    [Theory]
    [InlineData(10)]
    [InlineData(20)]
    [InlineData(40)]
    public void SameSeedAndVersionProduceTheSameBytes(int clubs)
    {
        var first = WorldSerializer.CanonicalBytes(WorldTestSupport.Generate(clubs, 2026));
        var second = WorldSerializer.CanonicalBytes(WorldTestSupport.Generate(clubs, 2026));
        Assert.Equal(first, second);
    }

    [Fact]
    public void ChangingSeedOrVersionChangesTheHash()
    {
        var baseline = WorldSerializer.ComputeHash(WorldTestSupport.Generate(10, 7));
        Assert.NotEqual(baseline, WorldSerializer.ComputeHash(WorldTestSupport.Generate(10, 8)));
        var otherVersion = WorldTestSupport.ProductionParamsJson.Replace("\"generatorVersion\": \"1.6.0\"", "\"generatorVersion\": \"9.9.9\"", StringComparison.Ordinal);
        Assert.NotEqual(WorldTestSupport.ProductionParamsJson, otherVersion);
        Assert.NotEqual(baseline, WorldSerializer.ComputeHash(WorldTestSupport.Generate(10, 7, otherVersion)));
    }

    [Fact]
    public void RejectsVersionMismatchAndUnsupportedClubCounts()
    {
        var parameters = WorldTestSupport.ProductionParams;
        var wrongVersion = new WorldGenerator(1, parameters.WorldGeneration.GeneratorVersion + ".x");
        Assert.Throws<ArgumentException>(() => GenerateWith(wrongVersion, 10));
        var generator = new WorldGenerator(1, parameters.WorldGeneration.GeneratorVersion);
        foreach (var count in new[] { 0, 9, 15, 30, 41 })
            Assert.Throws<ArgumentOutOfRangeException>(() => GenerateWith(generator, count));
    }

    [Fact]
    public void FirstTenClubsOfATwentyClubWorldMatchTheTenClubWorld()
    {
        var ten = WorldTestSupport.Generate(10, 99);
        var twenty = WorldTestSupport.Generate(20, 99);
        for (var i = 0; i < 10; i++)
        {
            var a = ten.Clubs[i].Club;
            var b = twenty.Clubs[i].Club;
            Assert.Equal(a.Id, b.Id);
            Assert.Equal((a.Name, a.PrimaryColor, a.SecondaryColor, a.Reputation, a.StadiumCapacity, a.TransferBudget, a.Staff[0].Name),
                (b.Name, b.PrimaryColor, b.SecondaryColor, b.Reputation, b.StadiumCapacity, b.TransferBudget, b.Staff[0].Name));
        }
    }

    [Fact]
    public void ManagersGetPoolNamesAndStableIds()
    {
        var world = WorldTestSupport.Generate(10, 5);
        foreach (var worldClub in world.Clubs)
        {
            var staff = Assert.Single(worldClub.Club.Staff);
            Assert.Equal($"{worldClub.Club.Id}-MGR-01", staff.Id);
            Assert.Equal(StaffRole.Manager, staff.Role);
            Assert.False(staff.Name.StartsWith("Manager ", StringComparison.Ordinal));
            Assert.Contains(' ', staff.Name);
        }
    }

    [Fact]
    public void FirstTenClubsPlayersOfATwentyClubWorldKeepTheirRatingsAndContracts()
    {
        var ten = WorldTestSupport.Generate(10, 99).Players.ToDictionary(p => p.Player.Id);
        var fromTwenty = WorldTestSupport.Generate(20, 99).Players.Where(p => ten.ContainsKey(p.Player.Id)).ToList();
        Assert.Equal(ten.Count, fromTwenty.Count);
        foreach (var b in fromTwenty)
        {
            var a = ten[b.Player.Id];
            Assert.Equal(a.ClubId, b.ClubId);
            Assert.Equal((a.Ovr, a.Potential, a.Player.Age, a.Contract.WeeklyWage), (b.Ovr, b.Potential, b.Player.Age, b.Contract.WeeklyWage));
            Assert.Equal(a.Player.VisibleAttributes.OrderBy(kv => kv.Key).Select(kv => kv.Value), b.Player.VisibleAttributes.OrderBy(kv => kv.Key).Select(kv => kv.Value));
        }
    }

    [Fact]
    public void ManagerNamesAreBuiltFromTheNamePool()
    {
        var pool = NamePool.Load(System.IO.Path.Combine(AppContext.BaseDirectory, "data", "names", "lumenia.v2.json"));
        var given = pool.GivenNames["LUM"].Values.SelectMany(e => e).Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
        var surnames = pool.Surnames["LUM"].Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var worldClub in WorldTestSupport.Generate(10, 5).Clubs)
        {
            var name = worldClub.Club.Staff[0].Name;
            var split = name.IndexOf(' ', StringComparison.Ordinal);
            Assert.Contains(name[..split], given);
            Assert.Contains(name[(split + 1)..], surnames);
        }
    }

    [Trait("Category", "Slow")]
    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(2026UL)]
    [InlineData(18446744073709551615UL)]
    public void FortyClubWorldsAssignUniqueNamesWithoutExhaustingThePool(ulong seed)
    {
        var world = WorldTestSupport.Generate(40, seed);
        var names = world.Players.Select(p => p.Name).Concat(world.Clubs.SelectMany(c => c.Club.Staff.Select(s => s.Name))).ToArray();
        Assert.Equal(1040, names.Length);
        Assert.Equal(1040, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void CanonicalBytesAreLfOnlySortedAndCultureIndependent()
    {
        var world = WorldTestSupport.Generate(10, 11);
        var bytes = WorldSerializer.CanonicalBytes(world);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        var text = new UTF8Encoding(false).GetString(bytes);
        Assert.DoesNotContain('\r', text);
        Assert.StartsWith("seed=11;generatorVersion=1.6.0;", text, StringComparison.Ordinal);
        Assert.Contains("\n[clubs.csv]\n", text, StringComparison.Ordinal);
        Assert.Contains("\n[players.csv]\n", text, StringComparison.Ordinal);
        Assert.Contains("\n[staff.csv]\n", text, StringComparison.Ordinal);

        AssertSortedIds(WorldSerializer.ClubsCsv(world));
        AssertSortedIds(WorldSerializer.PlayersCsv(world));
        AssertSortedIds(WorldSerializer.StaffCsv(world));
        Assert.True(world.Players.Select(p => p.Player.Id).SequenceEqual(world.Players.Select(p => p.Player.Id).OrderBy(x => x, StringComparer.Ordinal)));

        var original = CultureInfo.CurrentCulture;
        try
        {
            foreach (var culture in new[] { "es-CL", "de-DE" })
            {
                CultureInfo.CurrentCulture = new CultureInfo(culture);
                Assert.Equal(bytes, WorldSerializer.CanonicalBytes(WorldTestSupport.Generate(10, 11)));
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    private static GeneratedWorld GenerateWith(WorldGenerator generator, int clubs)
    {
        var parameters = WorldTestSupport.ProductionParams;
        var roles = RoleProfiles.Load(System.IO.Path.Combine(AppContext.BaseDirectory, "config", "roles.json"));
        var clubPool = ClubPool.Load(System.IO.Path.Combine(AppContext.BaseDirectory, "data", "clubs", "lumenia.v1.json"));
        var namePool = NamePool.Load(System.IO.Path.Combine(AppContext.BaseDirectory, "data", "names", "lumenia.v2.json"));
        return generator.Generate(clubs, parameters, roles, clubPool, namePool);
    }

    private static void AssertSortedIds(string csv)
    {
        var ids = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(line => line.Split(',')[0]).ToList();
        Assert.True(ids.Count > 0);
        Assert.True(ids.SequenceEqual(ids.OrderBy(x => x, StringComparer.Ordinal)));
    }
}
