using System;
using System.IO;
using System.Linq;
using BT.Core.Domain;
using BT.Core.Rng;
using Xunit;

namespace BT.Core.Tests;

public sealed class NameGeneratorTests
{
    private static NameGenerator CreateGenerator()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "data", "names", "lumenia.v2.json");
        return new NameGenerator(NamePool.Load(path));
    }

    [Fact]
    public void GeneratesRepeatableNamesAndKeepsCompetitionNamesUnique()
    {
        var firstGenerator = CreateGenerator();
        var secondGenerator = CreateGenerator();
        var firstCompetition = new CompetitionNameRegistry();
        var secondCompetition = new CompetitionNameRegistry();
        var firstRng = new Pcg32(2026, 31);
        var secondRng = new Pcg32(2026, 31);
        var firstNames = Enumerable.Range(0, 200).Select(_ => firstGenerator.Generate("LUM", "modern", firstCompetition, ref firstRng)).ToArray();
        var secondNames = Enumerable.Range(0, 200).Select(_ => secondGenerator.Generate("LUM", "modern", secondCompetition, ref secondRng)).ToArray();

        Assert.Equal(firstNames, secondNames);
        Assert.Equal(firstNames.Length, firstNames.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(200, firstCompetition.Count);
    }

    [Fact]
    public void SeparateCompetitionsCanReuseNamesAndUnsupportedErasFail()
    {
        var generator = CreateGenerator();
        var rng = new Pcg32(8, 3);
        var first = generator.Generate("LUM", "classic", new CompetitionNameRegistry(), ref rng);
        var other = generator.Generate("LUM", "classic", new CompetitionNameRegistry(), ref rng);
        Assert.NotNull(first);
        Assert.NotNull(other);
        Assert.Throws<ArgumentException>(() => generator.Generate("LUM", "future", new CompetitionNameRegistry(), ref rng));
    }

    [Fact]
    public void ProductionPoolHasEnoughCombinationsPerEra()
    {
        var pool = NamePool.Load(Path.Combine(AppContext.BaseDirectory, "data", "names", "lumenia.v2.json"));
        Assert.Equal("2.0.0", pool.Version);
        var surnames = pool.Surnames["LUM"].Length;
        foreach (var era in new[] { "classic", "modern" })
            Assert.True(pool.GivenNames["LUM"][era].Length * surnames >= 3120, era);
    }

    [Fact]
    public void FirstDrawIsIndependentOfUnrelatedRegisteredNames()
    {
        var generator = CreateGenerator();
        var emptyRng = new Pcg32(555, 9);
        var busyRng = new Pcg32(555, 9);
        var busy = new CompetitionNameRegistry();
        var noiseRng = new Pcg32(1, 1);
        var noise = Enumerable.Range(0, 20).Select(_ => generator.Generate("LUM", "classic", busy, ref noiseRng)).ToArray();
        var withoutNoise = generator.Generate("LUM", "classic", new CompetitionNameRegistry(), ref emptyRng);
        var withNoise = generator.Generate("LUM", "classic", busy, ref busyRng);
        // Same stream: identical unless the independent first draw collides with one of the registered names.
        if (!noise.Contains(withoutNoise, StringComparer.OrdinalIgnoreCase)) Assert.Equal(withoutNoise, withNoise);
        Assert.DoesNotContain(withNoise, noise, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void CollisionFallsBackToAnUnusedNameAndExhaustionStillThrows()
    {
        var pool = NamePool.LoadJson("""
        {"version":"t","countries":{"X":{"eras":{"e":[{"name":"A","weight":1},{"name":"B","weight":1}]},"surnames":[{"name":"C","weight":1},{"name":"D","weight":1}]}}}
        """);
        var generator = new NameGenerator(pool);
        var registry = new CompetitionNameRegistry();
        var rng = new Pcg32(3, 3);
        var names = Enumerable.Range(0, 4).Select(_ => generator.Generate("X", "e", registry, ref rng)).ToArray();
        Assert.Equal(4, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Throws<InvalidOperationException>(() => generator.Generate("X", "e", registry, ref rng));
    }
}
