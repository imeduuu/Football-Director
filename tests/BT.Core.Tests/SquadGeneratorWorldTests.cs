using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BT.Core;
using BT.Core.Domain;
using BT.Core.Rng;
using Xunit;

namespace BT.Core.Tests;

/// <summary>Squad generation as composed by worldgen, the best-attempt fallback and per-attempt RNG streams (GDD 20.3-20.8).</summary>
[Collection(HeavyWorldgenCollection.Name)]
public sealed class SquadGeneratorWorldTests
{
    private const int SeedsPerWorldSize = 200;
    private static readonly string ParamsPath = Path.Combine(AppContext.BaseDirectory, "config", "params.json");
    private static readonly string RolesPath = Path.Combine(AppContext.BaseDirectory, "config", "roles.json");
    private static readonly string ClubsPath = Path.Combine(AppContext.BaseDirectory, "data", "clubs", "lumenia.v1.json");
    private static readonly string NamesPath = Path.Combine(AppContext.BaseDirectory, "data", "names", "lumenia.v2.json");

    private sealed record ClubSquadResult(string ClubId, SquadProfile Profile, int Division, int Reputation,
        GeneratedSquad? Squad, string? Error);

    [Trait("Category", "Slow")]
    [Theory]
    [InlineData(10)]
    [InlineData(20)]
    [InlineData(40)]
    public void WorldgenSquadsHonourHardInvariantsAndRarelyFallBack(int clubCount)
    {
        var json = File.ReadAllText(ParamsPath);
        var parameters = ParamsConfig.LoadJson(json);
        var squadSize = parameters.WorldGeneration.SquadSize;
        var composition = parameters.SquadGeneration.Compositions[squadSize];
        var results = new ClubSquadResult[SeedsPerWorldSize][];
        var clubPool = ClubPool.Load(ClubsPath);
        var namePool = NamePool.Load(NamesPath);

        // Parallel by seed; every iteration writes only its own slot and assertions run afterwards in seed order.
        Parallel.For(0, SeedsPerWorldSize, index =>
            results[index] = GenerateWorldSquads(json, 0x7E57_0000UL + (ulong)index, clubCount, clubPool, namePool));

        var failures = new List<string>();
        var total = 0;
        var fallbacks = new List<string>();
        for (var index = 0; index < results.Length; index++)
        {
            var seed = 0x7E57_0000UL + (ulong)index;
            if (results[index].Length == 1 && results[index][0].Squad == null)
            {
                total += clubCount;
                failures.Add($"seed {seed}: world generation failed: {results[index][0].Error}");
                continue;
            }
            Assert.Equal(clubCount, results[index].Length);
            foreach (var result in results[index])
            {
                total++;
                var label = string.Create(CultureInfo.InvariantCulture, $"seed {seed} {result.ClubId} ({result.Profile})");
                if (result.Squad == null) { failures.Add($"{label}: exception {result.Error}"); continue; }
                var squad = result.Squad;
                if (clubCount == 10 && result.Division != 1) failures.Add($"{label}: division {result.Division} in a 10-club world");
                if (squad.Players.Count != squadSize) failures.Add($"{label}: size {squad.Players.Count}");
                var meanAge = squad.Players.Average(p => p.Age);
                if (meanAge < 25 || meanAge > 27) failures.Add(string.Create(CultureInfo.InvariantCulture, $"{label}: mean age {meanAge}"));
                var primary = squad.Players.GroupBy(p => p.Positions[0]).ToDictionary(g => g.Key, g => g.Count());
                int Count(Position p) => primary.TryGetValue(p, out var c) ? c : 0;
                if (Count(Position.Goalkeeper) != composition.Goalkeepers ||
                    Count(Position.LeftBack) + Count(Position.RightBack) + Count(Position.CentreBack) != composition.Defenders ||
                    Count(Position.CentralMidfielder) + Count(Position.LeftWinger) + Count(Position.RightWinger) +
                        Count(Position.DefensiveMidfielder) + Count(Position.AttackingMidfielder) != composition.Midfielders ||
                    Count(Position.Striker) != composition.Forwards)
                    failures.Add($"{label}: composition mismatch");
                if (squad.StarterIds.Count != 11 || squad.StarterIds.Distinct(StringComparer.Ordinal).Count() != 11 ||
                    squad.StarterIds.Any(id => squad.Players.All(p => p.Id != id)))
                    failures.Add($"{label}: starters are not 11 distinct squad members");
                if (squad.Formation != "4-4-2" && squad.Formation != "4-3-3") failures.Add($"{label}: formation {squad.Formation}");
                if (squad.UsedBestAttemptFallback)
                    fallbacks.Add(string.Create(CultureInfo.InvariantCulture,
                        $"{label} attempts {squad.Attempts} selected {squad.SelectedAttempt} mean {squad.MeanOvr:F2} cov {squad.StarterBandCoverage:F2}/{squad.BenchBandCoverage:F2}"));
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(20)));
        Assert.True(fallbacks.Count <= total * 0.01,
            string.Create(CultureInfo.InvariantCulture, $"{fallbacks.Count} of {total} squads used the fallback: ") +
            string.Join("; ", fallbacks.Take(10)));
    }

    [Fact]
    public void ForcedBestAttemptFallbackReportsMetadataAndIsDeterministic()
    {
        const int maxAttempts = 3;
        var generator = CreateGenerator(UnreachableBandsJson(maxAttempts), out var parameters);
        var minimum = parameters.SquadGeneration.MinimumBandCoverage;
        var bands = parameters.SquadGeneration.Profiles[SquadProfile.LowerHalf];

        var first = generator.GenerateDetailed(25, "club-fb", 2, 45, "Lumenia", SquadProfile.LowerHalf, 424242, 5);
        var second = generator.GenerateDetailed(25, "club-fb", 2, 45, "Lumenia", SquadProfile.LowerHalf, 424242, 5);

        Assert.True(first.UsedBestAttemptFallback);
        Assert.Equal(maxAttempts, first.Attempts);
        Assert.InRange(first.SelectedAttempt, 1, maxAttempts);
        Assert.False(first.MeanWithinProfile);
        Assert.False(first.StarterBandCoverage >= minimum && first.BenchBandCoverage >= minimum);
        Assert.Equal(first.MeanWithinProfile, first.MeanOvr >= bands.MeanMinimum && first.MeanOvr <= bands.MeanMaximum);
        Assert.InRange(first.Players.Average(p => p.Age), 25, 27);

        // Returned metadata must describe the returned players, not a different attempt.
        Assert.Equal(25, first.Players.Count);
        Assert.Equal(11, first.StarterIds.Count);
        var starters = first.Players.Where(p => first.StarterIds.Contains(p.Id)).ToArray();
        Assert.Equal(11, starters.Length);
        var coverageUnits = first.StarterBandCoverage * 11;
        Assert.Equal(Math.Round(coverageUnits), coverageUnits, 9);
        var benchUnits = first.BenchBandCoverage * 14;
        Assert.Equal(Math.Round(benchUnits), benchUnits, 9);

        Assert.Equal(first.SelectedAttempt, second.SelectedAttempt);
        Assert.Equal(first.Attempts, second.Attempts);
        Assert.Equal(first.MeanOvr, second.MeanOvr);
        Assert.Equal(first.StarterBandCoverage, second.StarterBandCoverage);
        Assert.Equal(first.BenchBandCoverage, second.BenchBandCoverage);
        Assert.Equal(first.StarterIds, second.StarterIds);
        AssertSamePlayers(first.Players, second.Players);
    }

    [Fact]
    public void BestAttemptFallbackIsLexicographicallyMonotonicAcrossAttemptBudgets()
    {
        const int budget = 8;
        var results = new GeneratedSquad[budget + 1];
        for (var k = 1; k <= budget; k++)
        {
            var generator = CreateGenerator(UnreachableBandsJson(k), out _);
            results[k] = generator.GenerateDetailed(25, "club-fb", 2, 45, "Lumenia", SquadProfile.LowerHalf, 777, 2);
            Assert.True(results[k].UsedBestAttemptFallback);
            Assert.Equal(k, results[k].Attempts);
            Assert.InRange(results[k].SelectedAttempt, 1, k);
        }
        Assert.Equal(1, results[1].SelectedAttempt);

        for (var k = 2; k <= budget; k++)
        {
            // Attempts are independent of the budget, so a larger budget can only return an equal or better candidate...
            Assert.True(Key(results[k]).CompareTo(Key(results[k - 1])) >= 0, $"budget {k} returned a worse squad than budget {k - 1}");
            // ...and a budget that stops exactly at the chosen attempt reproduces the same squad.
            var selected = results[k].SelectedAttempt;
            Assert.Equal(selected, results[selected].SelectedAttempt);
            AssertSamePlayers(results[k].Players, results[selected].Players);
            // Strict improvement: an unchanged choice keeps the earliest attempt.
            if (Key(results[k]).CompareTo(Key(results[k - 1])) == 0)
                Assert.Equal(results[k - 1].SelectedAttempt, results[k].SelectedAttempt);
        }
    }

    [Theory]
    [InlineData(95)]
    [InlineData(75)]
    public void HighReputationFavouriteWithFullSquadNeverNeedsTheFallback(int reputation)
    {
        var generator = CreateGenerator(File.ReadAllText(ParamsPath), out var parameters);
        var bands = parameters.SquadGeneration.Profiles[SquadProfile.Favorite];
        var minimum = parameters.SquadGeneration.MinimumBandCoverage;
        for (var i = 0; i < 40; i++)
        {
            var seed = 0xFA70_0000UL + (ulong)(reputation * 1000 + i);
            var squad = generator.GenerateDetailed(25, $"CLUB-{i + 1:000}", 1, reputation, "Lumenia",
                SquadProfile.Favorite, seed);
            var label = string.Create(CultureInfo.InvariantCulture, $"rep {reputation} seed {seed}");
            Assert.False(squad.UsedBestAttemptFallback, label);
            Assert.True(squad.MeanWithinProfile, label);
            Assert.InRange(squad.MeanOvr, bands.MeanMinimum, bands.MeanMaximum);
            Assert.True(squad.StarterBandCoverage >= minimum, label);
            Assert.True(squad.BenchBandCoverage >= minimum, label);
        }
    }

    [Theory]
    [InlineData(SquadProfile.Favorite, 90, 1, 0UL)]
    [InlineData(SquadProfile.UpperHalf, 65, 1, 3UL)]
    [InlineData(SquadProfile.LowerHalf, 45, 2, 10UL)]
    [InlineData(SquadProfile.RelegationCandidate, 25, 2, 100UL)]
    public void AdjacentSequencesProduceDifferentSquads(SquadProfile profile, int reputation, int division, ulong sequence)
    {
        var generator = CreateGenerator(File.ReadAllText(ParamsPath), out _);
        foreach (var seed in new ulong[] { 1, 2024, 0xABCDEF })
        {
            var a = generator.GenerateDetailed(25, "club-x", division, reputation, "Lumenia", profile, seed, sequence);
            var b = generator.GenerateDetailed(25, "club-x", division, reputation, "Lumenia", profile, seed, sequence + 1);
            Assert.False(SamePlayers(a.Players, b.Players), $"seed {seed} sequences {sequence}/{sequence + 1} gave identical squads");
        }
    }

    private static string UnreachableBandsJson(int maxAttempts)
    {
        var json = File.ReadAllText(ParamsPath);
        Assert.Contains("\"maxAttempts\": 40", json);
        json = json.Replace("\"maxAttempts\": 40", $"\"maxAttempts\": {maxAttempts}", StringComparison.Ordinal);
        const string lower = "{ \"name\": \"LowerHalf\", \"meanMinimum\": 58, \"meanMaximum\": 63, \"starterMinimum\": 60, \"starterMaximum\": 66, \"benchMinimum\": 53, \"benchMaximum\": 62 }";
        Assert.Contains(lower, json);
        // Valid for the validator but far above anything a LowerHalf club can reach.
        return json.Replace(lower,
            "{ \"name\": \"LowerHalf\", \"meanMinimum\": 97, \"meanMaximum\": 99, \"starterMinimum\": 97, \"starterMaximum\": 99, \"benchMinimum\": 97, \"benchMaximum\": 99 }",
            StringComparison.Ordinal);
    }

    private static (int Met, double Min, double Sum, double NegDistance) KeyParts(GeneratedSquad s, SquadGenerationParams p)
    {
        var bands = p.Profiles[s.Profile];
        var met = (s.MeanWithinProfile ? 1 : 0) + (s.StarterBandCoverage >= p.MinimumBandCoverage ? 1 : 0) +
                  (s.BenchBandCoverage >= p.MinimumBandCoverage ? 1 : 0);
        var distance = Math.Max(0, Math.Max(bands.MeanMinimum - s.MeanOvr, s.MeanOvr - bands.MeanMaximum));
        return (met, Math.Min(s.StarterBandCoverage, s.BenchBandCoverage), s.StarterBandCoverage + s.BenchBandCoverage, -distance);
    }

    private static Ranking Key(GeneratedSquad s)
    {
        // Only the profile bands of LowerHalf are replaced in the forced tests; the minimum coverage is unchanged.
        var parts = KeyParts(s, ForcedParameters.Value);
        return new Ranking(parts.Met, parts.Min, parts.Sum, parts.NegDistance);
    }

    private static readonly Lazy<SquadGenerationParams> ForcedParameters =
        new(() => ParamsConfig.LoadJson(UnreachableBandsJson(3)).SquadGeneration);

    private readonly record struct Ranking(int Met, double Min, double Sum, double NegDistance)
    {
        public int CompareTo(Ranking other)
        {
            var c = Met.CompareTo(other.Met);
            if (c != 0) return c;
            c = Min.CompareTo(other.Min);
            if (c != 0) return c;
            c = Sum.CompareTo(other.Sum);
            return c != 0 ? c : NegDistance.CompareTo(other.NegDistance);
        }
    }

    private static SquadGenerator CreateGenerator(string json, out ParamsConfig parameters)
    {
        parameters = ParamsConfig.LoadJson(json);
        var ovr = new OvrCalculator(RoleProfiles.Load(RolesPath), parameters.PositionalFamiliarity);
        return new SquadGenerator(new AttributeGenerator(parameters.AttributeGeneration, ovr), ovr, parameters.SquadGeneration);
    }

    private static void AssertSamePlayers(IReadOnlyList<Player> a, IReadOnlyList<Player> b) =>
        Assert.True(SamePlayers(a, b), "squads differ");

    private static bool SamePlayers(IReadOnlyList<Player> a, IReadOnlyList<Player> b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
        {
            if (a[i].Id != b[i].Id || a[i].Age != b[i].Age || !a[i].Positions.SequenceEqual(b[i].Positions)) return false;
            if (!a[i].VisibleAttributes.OrderBy(x => x.Key).SequenceEqual(b[i].VisibleAttributes.OrderBy(x => x.Key))) return false;
            if (!a[i].HiddenAttributes.OrderBy(x => x.Key).SequenceEqual(b[i].HiddenAttributes.OrderBy(x => x.Key))) return false;
        }
        return true;
    }

    // Squads come from the production WorldGenerator; a world that cannot be generated is reported as a single failing
    // entry instead of aborting the whole sweep. Names are generated too (the v2 pool holds every 40-club world).
    private static ClubSquadResult[] GenerateWorldSquads(string json, ulong seed, int clubs, ClubPool clubPool, NamePool namePool)
    {
        var parameters = ParamsConfig.LoadJson(json);
        try
        {
            var world = new WorldGenerator(seed, parameters.WorldGeneration.GeneratorVersion)
                .Generate(clubs, parameters, RoleProfiles.Load(RolesPath), clubPool, namePool);
            return world.Clubs.Select(c => new ClubSquadResult(c.Club.Id, c.Club.Profile, c.Division, c.Club.Reputation, c.Squad, null)).ToArray();
        }
        catch (Exception exception)
        {
            return new[] { new ClubSquadResult("world", SquadProfile.Favorite, 0, 0, null, exception.Message) };
        }
    }
}
