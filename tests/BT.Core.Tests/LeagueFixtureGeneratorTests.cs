using System.Collections.Generic;
using System.Linq;
using BT.Core.Competition;
using Xunit;

namespace BT.Core.Tests;

// E04-02 — Berger circle double round-robin (GDD 3.3: 20 clubs → 38 rounds; Vertical Slice 10 clubs → 18 rounds).
public sealed class LeagueFixtureGeneratorTests
{
    public static readonly TheoryData<int> TeamCounts = new() { 4, 6, 10, 20 };

    private static string[] Clubs(int count) =>
        Enumerable.Range(1, count).Select(i => $"club-{i:D2}").ToArray();

    [Theory]
    [InlineData(10, 18)]
    [InlineData(20, 38)]
    [InlineData(6, 10)]
    [InlineData(4, 6)]
    public void ProducesTwoTimesNMinusOneRoundsWithSequentialNumbering(int teamCount, int expectedRounds)
    {
        var rounds = LeagueFixtureGenerator.Generate(Clubs(teamCount));

        Assert.Equal(expectedRounds, rounds.Count);
        for (var r = 0; r < rounds.Count; r++)
        {
            Assert.Equal(teamCount / 2, rounds[r].Count);
            Assert.All(rounds[r], fixture => Assert.Equal(r + 1, fixture.Round));
        }
    }

    [Theory]
    [MemberData(nameof(TeamCounts))]
    public void EveryClubPlaysExactlyOncePerRound(int teamCount)
    {
        var clubs = Clubs(teamCount);
        var rounds = LeagueFixtureGenerator.Generate(clubs);

        foreach (var round in rounds)
        {
            var playing = round.SelectMany(f => new[] { f.HomeClubId, f.AwayClubId }).OrderBy(c => c, System.StringComparer.Ordinal);
            Assert.Equal(clubs, playing);
        }
    }

    [Theory]
    [MemberData(nameof(TeamCounts))]
    public void EveryOrderedPairMeetsExactlyOnce(int teamCount)
    {
        var clubs = Clubs(teamCount);
        var fixtures = LeagueFixtureGenerator.Generate(clubs).SelectMany(r => r).ToList();

        var counts = fixtures
            .GroupBy(f => (f.HomeClubId, f.AwayClubId))
            .ToDictionary(g => g.Key, g => g.Count());

        Assert.Equal(teamCount * (teamCount - 1), fixtures.Count);
        foreach (var home in clubs)
            foreach (var away in clubs)
            {
                if (home == away)
                {
                    Assert.False(counts.ContainsKey((home, away)));
                    continue;
                }
                Assert.True(counts.TryGetValue((home, away), out var n) && n == 1,
                    $"{home} vs {away} expected exactly once at home, found {(counts.TryGetValue((home, away), out var m) ? m : 0)}.");
            }
    }

    [Theory]
    [MemberData(nameof(TeamCounts))]
    public void SecondLegMirrorsFirstLegWithVenuesSwapped(int teamCount)
    {
        var rounds = LeagueFixtureGenerator.Generate(Clubs(teamCount));
        var legLength = teamCount - 1;

        for (var r = 0; r < legLength; r++)
        {
            var first = rounds[r];
            var second = rounds[r + legLength];
            Assert.Equal(first.Count, second.Count);
            for (var i = 0; i < first.Count; i++)
            {
                Assert.Equal(first[i].HomeClubId, second[i].AwayClubId);
                Assert.Equal(first[i].AwayClubId, second[i].HomeClubId);
            }
        }
    }

    // Interpretation of "diferencia local/visitante ≤1 en rachas": within each leg (vuelta)
    // every club's home and away counts differ by at most one; over the season they are equal.
    [Theory]
    [MemberData(nameof(TeamCounts))]
    public void HomeAwayDifferenceIsAtMostOnePerLegAndZeroPerSeason(int teamCount)
    {
        var clubs = Clubs(teamCount);
        var rounds = LeagueFixtureGenerator.Generate(clubs);
        var legLength = teamCount - 1;

        foreach (var club in clubs)
        {
            var venues = VenueSequence(rounds, club);
            var firstLegDiff = venues.Take(legLength).Sum();
            var secondLegDiff = venues.Skip(legLength).Sum();

            Assert.True(System.Math.Abs(firstLegDiff) <= 1,
                $"{club} first-leg home−away = {firstLegDiff} ({Describe(venues.Take(legLength))}).");
            Assert.True(System.Math.Abs(secondLegDiff) <= 1,
                $"{club} second-leg home−away = {secondLegDiff} ({Describe(venues.Skip(legLength))}).");
            Assert.Equal(0, venues.Sum());
        }
    }

    // Streak reading of the same criterion: inside a leg no club plays more than two
    // consecutive rounds at the same venue (at most a single break HH/AA in a row).
    [Theory]
    [MemberData(nameof(TeamCounts))]
    public void NoClubHasAVenueStreakLongerThanTwoWithinALeg(int teamCount)
    {
        var clubs = Clubs(teamCount);
        var rounds = LeagueFixtureGenerator.Generate(clubs);
        var legLength = teamCount - 1;

        foreach (var club in clubs)
        {
            var venues = VenueSequence(rounds, club);
            foreach (var leg in new[] { venues.Take(legLength).ToArray(), venues.Skip(legLength).ToArray() })
            {
                var longest = LongestStreak(leg);
                Assert.True(longest <= 2, $"{club} has a venue streak of {longest} ({Describe(leg)}).");
            }
        }
    }

    // A single round-robin of N clubs needs at least N−2 breaks (de Werra); the generator reaches it in each leg.
    [Theory]
    [MemberData(nameof(TeamCounts))]
    public void EachLegHasTheTheoreticalMinimumOfNMinusTwoDoubles(int teamCount)
    {
        var clubs = Clubs(teamCount);
        var rounds = LeagueFixtureGenerator.Generate(clubs);
        var legLength = teamCount - 1;

        foreach (var legStart in new[] { 0, legLength })
        {
            var doubles = clubs.Sum(club =>
            {
                var leg = VenueSequence(rounds, club).Skip(legStart).Take(legLength).ToArray();
                return Enumerable.Range(1, leg.Length - 1).Count(i => leg[i] == leg[i - 1]);
            });
            Assert.Equal(teamCount - 2, doubles);
        }
    }

    // Characterisation of the leg boundary (pure mirror second leg), measured for E04-02:
    // N−2 clubs repeat venue between rounds N−1 and N, and exactly two of them (club-02 and
    // club-03) end up with a three-round streak across the boundary. Accepted: the boundary falls on the
    // winter break (weeks 26–27, GDD 3.3); see DECISIONES.md.
    [Theory]
    [MemberData(nameof(TeamCounts))]
    public void LegBoundaryHasNMinusTwoDoublesAndTwoThreeRoundStreaks(int teamCount)
    {
        var clubs = Clubs(teamCount);
        var rounds = LeagueFixtureGenerator.Generate(clubs);
        var legLength = teamCount - 1;

        var boundaryDoubles = new List<string>();
        var threeStreaks = new List<string>();
        foreach (var club in clubs)
        {
            var venues = VenueSequence(rounds, club);
            if (venues[legLength - 1] != venues[legLength]) continue;
            boundaryDoubles.Add(club);
            var start = legLength - 1;
            while (start > 0 && venues[start - 1] == venues[legLength]) start--;
            var end = legLength;
            while (end < venues.Length - 1 && venues[end + 1] == venues[legLength]) end++;
            var length = end - start + 1;
            Assert.True(length <= 3, $"{club} has a boundary streak of {length} ({Describe(venues)}).");
            if (length == 3) threeStreaks.Add(club);
        }

        Assert.Equal(teamCount - 2, boundaryDoubles.Count);
        Assert.Equal(new[] { "club-02", "club-03" }, threeStreaks);
    }

    [Fact]
    public void SameInputProducesIdenticalFixtures()
    {
        var clubs = Clubs(20);
        var a = Flatten(LeagueFixtureGenerator.Generate(clubs));
        var b = Flatten(LeagueFixtureGenerator.Generate(clubs.ToArray()));

        Assert.Equal(a, b);
    }

    private static List<(int Round, string Home, string Away)> Flatten(IReadOnlyList<IReadOnlyList<LeagueFixture>> rounds) =>
        rounds.SelectMany(r => r).Select(f => (f.Round, f.HomeClubId, f.AwayClubId)).ToList();

    // +1 home, −1 away, in round order.
    private static int[] VenueSequence(IReadOnlyList<IReadOnlyList<LeagueFixture>> rounds, string club) =>
        rounds.Select(r => r.Single(f => f.HomeClubId == club || f.AwayClubId == club))
            .Select(f => f.HomeClubId == club ? 1 : -1)
            .ToArray();

    private static int LongestStreak(IReadOnlyList<int> venues)
    {
        var longest = 0;
        var current = 0;
        for (var i = 0; i < venues.Count; i++)
        {
            current = i > 0 && venues[i] == venues[i - 1] ? current + 1 : 1;
            if (current > longest) longest = current;
        }
        return longest;
    }

    private static string Describe(IEnumerable<int> venues) =>
        string.Concat(venues.Select(v => v > 0 ? 'H' : 'A'));
}
