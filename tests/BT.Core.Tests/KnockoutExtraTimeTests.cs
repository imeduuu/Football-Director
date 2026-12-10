using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BT.Core;
using BT.Core.Domain;
using BT.Core.Sim;
using Xunit;
using PlayerAttribute = BT.Core.Domain.Attribute;

namespace BT.Core.Tests;

/// <summary>E05-11 (GDD 10.3): extra time and penalty shootout of tied knockout matches, end to end through the simulator.</summary>
public sealed class KnockoutExtraTimeTests
{
    private static readonly string Config = Path.Combine(AppContext.BaseDirectory, "config");

    public static IEnumerable<object[]> Versions => new[]
    {
        new object[] { EngineVersion.V10_11 },
        new object[] { EngineVersion.V10_12 }
    };

    [Theory]
    [MemberData(nameof(Versions))]
    public void TiedKnockoutAfterRegulationDoesNotThrowAndIsResolved(EngineVersion version)
    {
        var simulator = CreateSimulator();
        var seed = TiedSeeds(simulator, version, 1).Single();
        var report = simulator.SimulateFull(KnockoutInput(seed, version));
        Assert.True(report.Score.HomeGoals != report.Score.AwayGoals || report.Shootout is not null);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void TiedKnockoutNeverEndsTiedAndKeepsRegulationScoreAndTimings(EngineVersion version)
    {
        var simulator = CreateSimulator();
        foreach (var seed in TiedSeeds(simulator, version, 12))
        {
            var regular = simulator.SimulateFull(LeagueInput(seed, version));
            var report = simulator.SimulateFull(KnockoutInput(seed, version));

            Assert.Equal(regular.Score.HomeGoals, report.RegulationScore.HomeGoals);
            Assert.Equal(regular.Score.AwayGoals, report.RegulationScore.AwayGoals);
            Assert.Equal(regular.DurationMinutes + 30, report.DurationMinutes);
            AssertResolved(report);
            AssertChronological(report);
            AssertStartersPlayedWholeMatch(report);
            AssertShootoutStatisticsExcluded(report);
        }
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void ExtraTimeWearScalesWithMinutesPlayedAgainstTheNinetyMinuteFormula(EngineVersion version)
    {
        // SqliteMatchdayStore.SaveForm: fitDelta = MinutesPlayed / 90 * (28 - RES / 6) * FitnessIntensity (linear in minutes,
        // no cap), so a full 120+ minute starter wears (duration / 90) times the regular-time wear.
        var simulator = CreateSimulator();
        var seed = TiedSeeds(simulator, version, 1).Single();
        var regular = simulator.SimulateFull(LeagueInput(seed, version));
        var report = simulator.SimulateFull(KnockoutInput(seed, version));
        const double resistanceTerm = 28 - 60 / 6.0;
        var starter = report.Home.Ratings.First(r => r.Started && r.MinutesPlayed == report.DurationMinutes);
        var regularStarter = regular.Home.Ratings.Single(r => r.PlayerId == starter.PlayerId);
        Assert.Equal(regular.DurationMinutes, regularStarter.MinutesPlayed);
        var knockoutWear = starter.MinutesPlayed / 90.0 * resistanceTerm * report.FitnessIntensity;
        var regularWear = regularStarter.MinutesPlayed / 90.0 * resistanceTerm * regular.FitnessIntensity;
        Assert.Equal((double)report.DurationMinutes / regular.DurationMinutes, knockoutWear / regularWear, 9);
        Assert.True(report.DurationMinutes >= 120 && report.DurationMinutes <= 150);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void KnockoutResolutionIsDeterministicAndFullMatchesHeadless(EngineVersion version)
    {
        var simulator = CreateSimulator();
        foreach (var seed in TiedSeeds(simulator, version, 6))
        {
            var input = KnockoutInput(seed, version);
            var first = simulator.SimulateFull(input);
            var second = simulator.SimulateFull(input);
            var headless = simulator.SimulateHeadless(input);
            AssertSame(first, second);
            AssertSame(first, headless.Report);
            Assert.Equal(first.Score.HomeGoals, headless.Score.HomeGoals);
            Assert.Equal(first.Score.AwayGoals, headless.Score.AwayGoals);
        }
    }

    [Fact]
    public void ShootoutSimulationsCoverSuddenDeathAndFollowTheKickRules()
    {
        var simulator = CreateSimulator();
        var suddenDeath = 0;
        var early = 0;
        foreach (var seed in TiedSeeds(simulator, EngineVersion.V10_11, 60))
        {
            var shootout = simulator.SimulateFull(KnockoutInput(seed, EngineVersion.V10_11)).Shootout;
            if (shootout is null) continue;
            AssertShootoutRules(shootout, "home", "away");
            if (shootout.HomeKicks > 5) suddenDeath++;
            if (shootout.HomeKicks < 5 || shootout.AwayKicks < 5) early++;
        }
        Assert.True(suddenDeath > 0, "No sudden death shootout found among the fixed seeds.");
        Assert.True(early > 0, "No early-decided shootout found among the fixed seeds.");
    }

    [Fact]
    public void EmergencyGoalkeeperTakesPartInTheShootoutAfterAGoalkeeperRedCard()
    {
        var simulator = CreateSimulator();
        var script = new[] { new MatchEvent(30, MatchEventType.RedCard, "home", "home-0") };
        var found = 0;
        for (ulong seed = 1; seed <= 400 && found < 6; seed++)
        {
            var regular = simulator.SimulateFull(LeagueInput(seed, EngineVersion.V10_12), script);
            if (regular.Score.HomeGoals != regular.Score.AwayGoals) continue;
            var report = simulator.SimulateFull(KnockoutInput(seed, EngineVersion.V10_12), script);
            found++;
            AssertResolved(report);
            AssertChronological(report);
            Assert.Equal(regular.Score.HomeGoals, report.RegulationScore.HomeGoals);
            Assert.Equal(1, report.Events.Count(e => e.Type == MatchEventType.EmergencyGoalkeeper && e.TeamId == "home"));
            var emergency = report.Events.Single(e => e.Type == MatchEventType.EmergencyGoalkeeper && e.TeamId == "home");
            Assert.NotEqual("home-0", emergency.PlayerId);
            Assert.DoesNotContain(report.Events, e => e.Minute > 30 && e.PlayerId == "home-0" && e.Type == MatchEventType.PenaltyMiss);
            if (report.Shootout is not null)
            {
                AssertShootoutRules(report.Shootout, "home", "away");
                AssertShootoutStatisticsExcluded(report);
            }
        }
        Assert.Equal(6, found);
    }

    [Fact]
    public void ShootoutWithGoalkeeperRedCardUsesTheEmergencyKeeperAgainstTakers()
    {
        // The emergency keeper (attributes x EmergencyGoalkeeperSaveFactor) concedes more than a real one over many shootouts.
        var simulator = CreateSimulator();
        var script = new[] { new MatchEvent(30, MatchEventType.RedCard, "home", "home-0") };
        int awayKicks = 0, awayGoals = 0, normalKicks = 0, normalGoals = 0;
        for (ulong seed = 1; seed <= 600; seed++)
        {
            var scripted = simulator.SimulateFull(LeagueInput(seed, EngineVersion.V10_12), script);
            if (scripted.Score.HomeGoals == scripted.Score.AwayGoals)
            {
                var shootout = simulator.SimulateFull(KnockoutInput(seed, EngineVersion.V10_12), script).Shootout;
                if (shootout is not null) { awayKicks += shootout.AwayKicks; awayGoals += shootout.AwayGoals; }
            }
            var plain = simulator.SimulateFull(LeagueInput(seed, EngineVersion.V10_12));
            if (plain.Score.HomeGoals == plain.Score.AwayGoals)
            {
                var shootout = simulator.SimulateFull(KnockoutInput(seed, EngineVersion.V10_12)).Shootout;
                if (shootout is not null) { normalKicks += shootout.AwayKicks; normalGoals += shootout.AwayGoals; }
            }
        }
        Assert.True(awayKicks > 0 && normalKicks > 0);
        Assert.True((double)awayGoals / awayKicks > (double)normalGoals / normalKicks);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void LateEndingRegulationCompressesExtraTimeEventsWithoutGoingBackwardsOrPast120(EngineVersion version)
    {
        // Regulation can end well after 105' (added time). The nominal 91-120 clock then compresses into the last minutes.
        var simulator = CreateSimulator();
        var found = 0;
        for (ulong seed = 1; seed <= 5000 && found < 5; seed++)
        {
            var regular = simulator.SimulateFull(LeagueInput(seed, version));
            if (regular.Score.HomeGoals != regular.Score.AwayGoals) continue;
            var lastRegular = regular.Events.Max(e => e.Minute);
            if (lastRegular <= 105) continue;
            found++;
            var report = simulator.SimulateFull(KnockoutInput(seed, version));
            AssertResolved(report);
            AssertShootoutStatisticsExcluded(report);
            var extra = report.Events.Where(e => e.Type != MatchEventType.PenaltyMiss).ToList();
            foreach (var key in regular.Events.Select(Key))
            {
                var index = extra.FindIndex(e => Key(e) == key);
                Assert.True(index >= 0, "Regulation events must be a prefix of the knockout events.");
                extra.RemoveAt(index);
            }
            Assert.All(extra, e => Assert.InRange(e.Minute, lastRegular, 120));
            Assert.Equal(regular.DurationMinutes + 30, report.DurationMinutes);
            Assert.All(report.Home.Ratings.Concat(report.Away.Ratings), r => Assert.InRange(r.MinutesPlayed, 0, report.DurationMinutes));
        }
        Assert.True(found >= 3, "Fixed seeds must include knockouts whose regulation ends after minute 105.");
    }

    [Fact]
    public void EmergencyKeeperNotTheRedCardedOneFacesTheShootoutKicks()
    {
        // Identical matches except for the sent-off goalkeeper's own Goalkeeping/Agility (99 vs 1): when everything up to the
        // shootout is identical, the shootout must be identical too, so the expelled keeper never faces a kick.
        var simulator = CreateSimulator();
        var script = new[] { new MatchEvent(5, MatchEventType.RedCard, "home", "home-0") };
        var equalPrefix = 0;
        for (ulong seed = 1; seed <= 3000 && equalPrefix < 6; seed++)
        {
            var strong = simulator.SimulateFull(KnockoutInput(seed, EngineVersion.V10_12, 99), script);
            var weak = simulator.SimulateFull(KnockoutInput(seed, EngineVersion.V10_12, 1), script);
            if (strong.Shootout is null || weak.Shootout is null) continue;
            var strongKeys = strong.Events.Where(e => e.Type != MatchEventType.PenaltyMiss).Select(Key).ToArray();
            var weakKeys = weak.Events.Where(e => e.Type != MatchEventType.PenaltyMiss).Select(Key).ToArray();
            if (!strongKeys.SequenceEqual(weakKeys)) continue;
            equalPrefix++;
            Assert.Equal(1, strong.Events.Count(e => e.Type == MatchEventType.EmergencyGoalkeeper));
            Assert.Equal(strong.Shootout!.HomeKicks, weak.Shootout!.HomeKicks);
            Assert.Equal(strong.Shootout.AwayKicks, weak.Shootout.AwayKicks);
            Assert.Equal(strong.Shootout.HomeGoals, weak.Shootout.HomeGoals);
            Assert.Equal(strong.Shootout.AwayGoals, weak.Shootout.AwayGoals);
            Assert.Equal(strong.Events.Select(Key), weak.Events.Select(Key));
        }
        Assert.True(equalPrefix >= 4, "Fixed seeds must produce identical pre-shootout play with both dead-keeper strengths.");

        // Sensitivity control: with a real (not expelled) keeper the same attribute change does move penalty outcomes.
        int strongGoals = 0, weakGoals = 0, kicks = 0;
        for (ulong seed = 1; seed <= 600; seed++)
        {
            var strong = simulator.SimulateFull(KnockoutInput(seed, EngineVersion.V10_12, 99)).Shootout;
            var weak = simulator.SimulateFull(KnockoutInput(seed, EngineVersion.V10_12, 1)).Shootout;
            if (strong is not null) { strongGoals += strong.AwayGoals; kicks += strong.AwayKicks; }
            if (weak is not null) weakGoals += weak.AwayGoals;
        }
        Assert.True(kicks > 0);
        Assert.True(weakGoals > strongGoals, "A 1-rated real keeper must concede more shootout goals than a 99-rated one.");
    }

    [Fact]
    public void MatchStateWalksSixExtraTimeIntervalsToFinished()
    {
        var parameters = ParamsConfig.Load(Path.Combine(Config, "params.json")).MatchSimulation;
        var state = new MatchState("home", "away", parameters, isKnockout: true);
        for (var half = 0; half < 2; half++)
        {
            for (var i = 0; i < 9; i++) state.AdvanceInterval();
            state.CompleteRegularPeriod();
            state.CompleteAddedTime();
            if (half == 0) state.StartSecondHalf();
        }
        Assert.Equal(MatchPhase.Finished, state.Phase);

        state.StartExtraTime();
        var minutes = new List<int>();
        for (var i = 0; i < 6; i++)
        {
            if (state.Phase == MatchPhase.ExtraTimeHalfTime) state.StartExtraTimeSecondHalf();
            state.AdvanceExtraTimeInterval();
            minutes.Add(state.CurrentMinute);
        }
        Assert.Equal(new[] { 95, 100, 105, 110, 115, 120 }, minutes);
        Assert.Equal(MatchPhase.Finished, state.Phase);
        Assert.Throws<InvalidOperationException>(() => state.AdvanceExtraTimeInterval());
        state.StartPenaltyShootout();
        Assert.Equal(MatchPhase.PenaltyShootout, state.Phase);
    }

    [Fact]
    public void MatchStateAcceptsLateRegulationEventMinutesInBothExtraTimeHalves()
    {
        var parameters = ParamsConfig.Load(Path.Combine(Config, "params.json")).MatchSimulation;
        var state = new MatchState("home", "away", parameters, isKnockout: true);
        for (var half = 0; half < 2; half++)
        {
            for (var i = 0; i < 9; i++) state.AdvanceInterval();
            state.CompleteRegularPeriod();
            state.CompleteAddedTime();
            if (half == 0) state.StartSecondHalf();
        }
        state.StartExtraTime();
        state.RecordEvent(new MatchEvent(110, MatchEventType.Foul, "home", "home-1"));
        for (var i = 0; i < 3; i++) state.AdvanceExtraTimeInterval();
        state.StartExtraTimeSecondHalf();
        state.RecordEvent(new MatchEvent(120, MatchEventType.Foul, "away", "away-1"));
        Assert.Throws<ArgumentException>(() => state.RecordEvent(new MatchEvent(115, MatchEventType.Foul, "away", "away-1")));
    }

    [Fact]
    public void PenaltyShootoutStateFollowsFiveKicksEarlyClosureAndSuddenDeath()
    {
        var sudden = new PenaltyShootoutState();
        for (var i = 0; i < 5; i++)
        {
            sudden.RecordKick("h", true, "h", "a");
            sudden.RecordKick("a", true, "h", "a");
        }
        Assert.False(sudden.IsComplete);
        sudden.RecordKick("h", true, "h", "a");
        Assert.False(sudden.IsComplete);
        sudden.RecordKick("a", false, "h", "a");
        Assert.True(sudden.IsComplete);
        Assert.Equal("h", sudden.WinnerTeamId);
        Assert.Equal((6, 6), (sudden.HomeKicks, sudden.AwayKicks));

        var early = new PenaltyShootoutState();
        foreach (var (team, scored) in new[] { ("h", true), ("a", false), ("h", true), ("a", false), ("h", true), ("a", false) })
            early.RecordKick(team, scored, "h", "a");
        Assert.True(early.IsComplete);
        Assert.Equal("h", early.WinnerTeamId);
        Assert.Equal((3, 3), (early.HomeKicks, early.AwayKicks));
    }

    private static IEnumerable<ulong> TiedSeeds(MatchdaySimulator simulator, EngineVersion version, int count)
    {
        var seeds = new List<ulong>();
        for (ulong seed = 1; seeds.Count < count && seed <= 5000; seed++)
        {
            var report = simulator.SimulateFull(LeagueInput(seed, version));
            if (report.Score.HomeGoals == report.Score.AwayGoals) seeds.Add(seed);
        }
        Assert.Equal(count, seeds.Count);
        return seeds;
    }

    private static void AssertResolved(MatchReport report)
    {
        if (report.Score.HomeGoals != report.Score.AwayGoals)
        {
            Assert.Null(report.Shootout);
            return;
        }
        Assert.NotNull(report.Shootout);
        Assert.True(report.Shootout!.IsComplete);
        Assert.Contains(report.Shootout.WinnerTeamId, new[] { "home", "away" });
        Assert.NotEqual(report.Shootout.HomeGoals, report.Shootout.AwayGoals);
        AssertShootoutRules(report.Shootout, "home", "away");
    }

    private static void AssertShootoutRules(PenaltyShootoutResult shootout, string home, string away)
    {
        Assert.True(shootout.IsComplete);
        Assert.NotEqual(shootout.HomeGoals, shootout.AwayGoals);
        Assert.Equal(shootout.HomeGoals > shootout.AwayGoals ? home : away, shootout.WinnerTeamId);
        Assert.InRange(shootout.HomeKicks - shootout.AwayKicks, 0, 1);
        if (shootout.HomeKicks > 5 || shootout.AwayKicks > 5)
        {
            // Sudden death: five kicks each were level, and it ends after a complete pair of kicks.
            Assert.Equal(shootout.HomeKicks, shootout.AwayKicks);
            return;
        }
        if (shootout.HomeKicks == 5 && shootout.AwayKicks == 5) return;
        // Decided early: the leader cannot be caught with the kicks the trailing side still has.
        var homeLeads = shootout.HomeGoals > shootout.AwayGoals;
        var trailingRemaining = 5 - (homeLeads ? shootout.AwayKicks : shootout.HomeKicks);
        var lead = homeLeads ? shootout.HomeGoals - shootout.AwayGoals : shootout.AwayGoals - shootout.HomeGoals;
        Assert.True(lead > trailingRemaining);
    }

    private static void AssertChronological(MatchReport report)
    {
        var previous = 0;
        foreach (var matchEvent in report.Events)
        {
            Assert.InRange(matchEvent.Minute, 0, 120);
            Assert.True(matchEvent.Minute >= previous);
            previous = matchEvent.Minute;
        }
        foreach (var goal in report.Goalscorers) Assert.InRange(goal.Minute, 0, 120);
    }

    private static void AssertStartersPlayedWholeMatch(MatchReport report)
    {
        foreach (var team in new[] { report.Home, report.Away })
        {
            var interrupted = report.Events
                .Where(e => e.Type is MatchEventType.Substitution or MatchEventType.RedCard or MatchEventType.Injury)
                .Select(e => e.PlayerId).ToHashSet(StringComparer.Ordinal);
            var full = team.Ratings.Where(r => r.Started && !interrupted.Contains(r.PlayerId)).ToArray();
            Assert.NotEmpty(full);
            Assert.All(full, r => Assert.Equal(report.DurationMinutes, r.MinutesPlayed));
        }
    }

    private static void AssertShootoutStatisticsExcluded(MatchReport report)
    {
        Assert.Equal(report.Score.HomeGoals + report.Score.AwayGoals, report.Goalscorers.Count);
        Assert.Equal(report.Score.HomeGoals + report.Score.AwayGoals,
            report.Events.Count(e => e.Type is MatchEventType.Goal or MatchEventType.OwnGoal));
        Assert.Equal(report.Home.Ratings.Concat(report.Away.Ratings).Sum(r => r.Goals),
            report.Goalscorers.Count(g => !g.IsOwnGoal));
        if (report.Shootout is null)
        {
            Assert.DoesNotContain(report.Events, e => e.Type == MatchEventType.PenaltyMiss);
            return;
        }
        var misses = report.Events.Where(e => e.Type == MatchEventType.PenaltyMiss).ToArray();
        Assert.All(misses, e => Assert.Equal(120, e.Minute));
        Assert.Equal(report.Shootout.HomeKicks - report.Shootout.HomeGoals + report.Shootout.AwayKicks - report.Shootout.AwayGoals, misses.Length);
        Assert.Equal(report.Shootout.HomeKicks - report.Shootout.HomeGoals, misses.Count(e => e.TeamId == "home"));
    }

    private static void AssertSame(MatchReport expected, MatchReport actual)
    {
        Assert.Equal(expected.Score.HomeGoals, actual.Score.HomeGoals);
        Assert.Equal(expected.Score.AwayGoals, actual.Score.AwayGoals);
        Assert.Equal(expected.RegulationScore.HomeGoals, actual.RegulationScore.HomeGoals);
        Assert.Equal(expected.DurationMinutes, actual.DurationMinutes);
        Assert.Equal(expected.Shootout?.HomeKicks, actual.Shootout?.HomeKicks);
        Assert.Equal(expected.Shootout?.AwayKicks, actual.Shootout?.AwayKicks);
        Assert.Equal(expected.Shootout?.HomeGoals, actual.Shootout?.HomeGoals);
        Assert.Equal(expected.Shootout?.AwayGoals, actual.Shootout?.AwayGoals);
        Assert.Equal(expected.Shootout?.WinnerTeamId, actual.Shootout?.WinnerTeamId);
        Assert.Equal(expected.Events.Select(Key), actual.Events.Select(Key));
        Assert.Equal(expected.Home.Ratings.Select(r => (r.PlayerId, r.Rating, r.MinutesPlayed)),
            actual.Home.Ratings.Select(r => (r.PlayerId, r.Rating, r.MinutesPlayed)));
    }

    private static string Key(MatchEvent e) => $"{e.TeamId}|{e.Type}|{e.Minute}|{e.PlayerId}|{e.RelatedPlayerId}|{e.InjuryDays}";

    private static MatchInput LeagueInput(ulong seed, EngineVersion version) =>
        new(Team("home", "4-4-2"), Team("away", "4-3-3"), seed, version);

    private static MatchInput KnockoutInput(ulong seed, EngineVersion version) =>
        new(Team("home", "4-4-2"), Team("away", "4-3-3"), seed, version, isKnockout: true);

    private static MatchInput KnockoutInput(ulong seed, EngineVersion version, int homeKeeperSkill) =>
        new(Team("home", "4-4-2", homeKeeperSkill), Team("away", "4-3-3"), seed, version, isKnockout: true);

    private static MatchTeamInput Team(string teamId, string formation, int? keeperSkill = null)
    {
        var attributes = Enum.GetValues(typeof(PlayerAttribute)).Cast<PlayerAttribute>().ToDictionary(a => a, _ => 60);
        var keeperAttributes = Enum.GetValues(typeof(PlayerAttribute)).Cast<PlayerAttribute>().ToDictionary(a => a,
            a => a is PlayerAttribute.Goalkeeping or PlayerAttribute.Agility ? keeperSkill ?? 60 : 60);
        var points = FormationCatalog.Load(Path.Combine(Config, "formations.json"))[formation].Points;
        var starters = points.Select((point, index) => new MatchPlayerInput(
            teamId + "-" + index, point.Position, point.Position == Position.Goalkeeper ? keeperAttributes : attributes, 80, 60)).ToArray();
        return new MatchTeamInput(teamId, starters, Array.Empty<MatchPlayerInput>(),
            new MatchTactics(formation, TacticalMentality.Balanced, PassingStyle.Mixed,
                PressingStyle.Medium, DefensiveLine.Normal, TeamWidth.Normal));
    }

    private static MatchdaySimulator CreateSimulator() => new(
        ParamsConfig.Load(Path.Combine(Config, "params.json")),
        FormationCatalog.Load(Path.Combine(Config, "formations.json")));
}
