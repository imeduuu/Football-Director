using System;
using System.Collections.Generic;
using System.Linq;
using BT.Core.Competition;
using BT.Tests.Shared;
using Xunit;

namespace BT.Core.Tests;

// E04-03 — Annual calendar by weeks (GDD 3.3): 38 rounds placed; no club plays with < 3 days of rest;
// no league round during the winter break; league on weekends, cup on Wednesdays; exceptions recorded.
public sealed class SeasonCalendarTests
{
    // Monday 1 July 2030 is the season's week-one anchor used by NationalCup.WednesdayOfWeek.
    private static readonly DateTime WeekOneMonday = new(2030, 7, 1);

    private static string[] Clubs(string prefix, int count) =>
        Enumerable.Range(1, count).Select(i => $"{prefix}{i:D2}").ToArray();

    [Fact]
    public void CompleteLeaguePlacesThirtyEightRoundsInWeeksSevenToTwentyFiveAndTwentyEightToFortySix()
    {
        var weeks = Enumerable.Range(1, 38).Select(SeasonCalendar.CompleteLeagueWeek).ToArray();

        Assert.Equal(38, weeks.Distinct().Count());
        Assert.Equal(Enumerable.Range(7, 19), weeks.Take(19));
        Assert.Equal(Enumerable.Range(28, 19), weeks.Skip(19));
        Assert.True(weeks.Zip(weeks.Skip(1)).All(pair => pair.First < pair.Second));
        Assert.DoesNotContain(26, weeks);
        Assert.DoesNotContain(27, weeks);
    }

    [Fact]
    public void SliceLeaguePlacesEighteenRoundsInWeeksSevenToTwentyFourAndTwentyNineToFortySix()
    {
        var weeks = Enumerable.Range(1, 18).Select(SeasonCalendar.SliceLeagueWeek).ToArray();

        Assert.Equal(18, weeks.Distinct().Count());
        Assert.All(weeks.Take(9), week => Assert.InRange(week, 7, 24));
        Assert.All(weeks.Skip(9), week => Assert.InRange(week, 29, 46));
        Assert.True(weeks.Zip(weeks.Skip(1)).All(pair => pair.First < pair.Second));
        Assert.DoesNotContain(weeks, week => week is >= 25 and <= 28);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(39)]
    public void CompleteLeagueRejectsRoundsOutsideOneToThirtyEight(int round) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => SeasonCalendar.CompleteLeagueWeek(round));

    [Theory]
    [InlineData(0)]
    [InlineData(19)]
    public void SliceLeagueRejectsRoundsOutsideOneToEighteen(int round) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => SeasonCalendar.SliceLeagueWeek(round));

    [Theory]
    [InlineData(DayOfWeek.Saturday)]
    [InlineData(DayOfWeek.Sunday)]
    public void TwentyClubLeagueWithFullNationalCupHasNoRestOrWeekdayExceptions(DayOfWeek leagueDay)
    {
        var leagueClubs = Clubs("F", 20); // matches NationalCupSimulation.FortyClubs() first division
        var rounds = LeagueFixtureGenerator.Generate(leagueClubs);
        Assert.Equal(38, rounds.Count);

        var league = LeagueMatches(rounds, SeasonCalendar.CompleteLeagueWeek, leagueDay).ToArray();
        var cupRounds = FullCup(worldSeed: 42, season: 1);
        var cup = cupRounds.SelectMany(round => round.Matches)
            .Select(m => new ScheduledMatch(m.MatchId, NationalCup.WednesdayOfWeek(WeekOneMonday, m.Week), m.Home.ClubId, m.Away.ClubId, MatchCompetition.Cup))
            .ToArray();

        // Every first-division club plays the cup from the round of 32, so cup and league overlap for real.
        Assert.Subset(cupRounds[1].Matches.SelectMany(m => new[] { m.Home.ClubId, m.Away.ClubId }).ToHashSet(), leagueClubs.ToHashSet());
        Assert.Equal(380, league.Length);
        Assert.Equal(new[] { 9, 14, 20, 32, 38, 45 }, cupRounds.Select(round => round.Week));

        // Winter break: neither league nor cup in weeks 26–27.
        var usedWeeks = Enumerable.Range(1, 38).Select(SeasonCalendar.CompleteLeagueWeek).Concat(cupRounds.Select(r => r.Week));
        Assert.DoesNotContain(usedWeeks, week => week is 26 or 27);

        Assert.Empty(SeasonCalendar.FindRestExceptions(league.Concat(cup)));
    }

    [Fact]
    public void TenClubSliceLeagueWithoutCupHasNoExceptions()
    {
        var rounds = LeagueFixtureGenerator.Generate(Clubs("V", 10));
        Assert.Equal(18, rounds.Count);

        var league = LeagueMatches(rounds, SeasonCalendar.SliceLeagueWeek, DayOfWeek.Saturday).ToArray();

        Assert.Equal(90, league.Length);
        Assert.Empty(SeasonCalendar.FindRestExceptions(league));
    }

    [Fact]
    public void RecordsShortRestAndWrongWeekdayExceptions()
    {
        var saturday = NationalCup.WednesdayOfWeek(WeekOneMonday, 10).AddDays(3);
        var matches = new[]
        {
            new ScheduledMatch("league-sat", saturday, "A", "B", MatchCompetition.League),
            new ScheduledMatch("cup-mon", saturday.AddDays(2), "A", "C", MatchCompetition.Cup),
            new ScheduledMatch("league-tue", saturday.AddDays(3), "D", "E", MatchCompetition.League),
        };

        var exceptions = SeasonCalendar.FindRestExceptions(matches);

        var rest = Assert.Single(exceptions, e => e.RestDays > 0);
        Assert.Equal(("A", "league-sat", "cup-mon", 2), (rest.ClubId, rest.PreviousMatchId, rest.NextMatchId, rest.RestDays));
        Assert.Equal(new[] { "A", "C" }, exceptions.Where(e => e.NextMatchId == "cup-mon" && e.RestDays == 0).Select(e => e.ClubId));
        Assert.Equal(new[] { "D", "E" }, exceptions.Where(e => e.NextMatchId == "league-tue").Select(e => e.ClubId));
        Assert.Equal(5, exceptions.Count);
    }

    private static IEnumerable<ScheduledMatch> LeagueMatches(IReadOnlyList<IReadOnlyList<LeagueFixture>> rounds, Func<int, int> weekOf, DayOfWeek day)
    {
        var offsetFromWednesday = day == DayOfWeek.Saturday ? 3 : 4;
        return rounds.SelectMany(round => round).Select((fixture, index) => new ScheduledMatch(
            $"league-{fixture.Round:D2}-{index:D3}",
            NationalCup.WednesdayOfWeek(WeekOneMonday, weekOf(fixture.Round)).AddDays(offsetFromWednesday),
            fixture.HomeClubId, fixture.AwayClubId, MatchCompetition.League));
    }

    // Draws every cup round; the home club advances (results are irrelevant to the calendar).
    private static CupRound[] FullCup(ulong worldSeed, int season)
    {
        var clubs = NationalCupSimulation.FortyClubs();
        var byId = clubs.ToDictionary(c => c.ClubId, StringComparer.Ordinal);
        var preliminary = NationalCup.CreatePreliminary(clubs, false, worldSeed, season);
        var result = new List<CupRound> { preliminary };
        var current = NationalCup.CreateRoundOf32(clubs, preliminary.Matches.Select(m => m.Home.ClubId), worldSeed, season);
        result.Add(current);
        foreach (var kind in new[] { CupRoundKind.RoundOf16, CupRoundKind.QuarterFinal, CupRoundKind.SemiFinal, CupRoundKind.Final })
        {
            current = NationalCup.Draw(kind, current.Matches.Select(m => byId[m.Home.ClubId]), worldSeed, season);
            result.Add(current);
        }
        return result.ToArray();
    }
}
