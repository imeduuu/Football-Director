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

public sealed class MatchdaySimulatorTests
{
    private static readonly string Config = Path.Combine(AppContext.BaseDirectory, "config");

    [Fact]
    public void SameInputSeedAndEngineProduceIdenticalAuthoritativeReport()
    {
        var simulator = CreateSimulator();
        var input = CreateInput(1729, EngineVersion.V10_10);

        var first = simulator.SimulateFull(input);
        var second = simulator.SimulateFull(input);

        AssertEquivalent(first, second);
    }

    [Fact]
    public void FullAndHeadlessUseTheSameCoreAndRandomFlow()
    {
        var simulator = CreateSimulator();
        var input = CreateInput(987654321, EngineVersion.V10_10);

        var full = simulator.SimulateFull(input);
        var headless = simulator.SimulateHeadless(input);

        AssertEquivalent(full, headless.Report);
        Assert.Equal(full.Score.HomeGoals, headless.Score.HomeGoals);
        Assert.Equal(full.Score.AwayGoals, headless.Score.AwayGoals);
        Assert.Equal(full.Goalscorers.Count(g => g.AssisterId is not null), headless.Assists.Count);
        Assert.Equal(full.Cards.Select(EventKey), headless.Cards.Select(EventKey));
        Assert.Equal(full.Injuries.Select(EventKey), headless.Injuries.Select(EventKey));
    }

    [Fact]
    public void SimulatorProducesIndividualAppearancesAndMeasuredStatisticsOnly()
    {
        var report = CreateSimulator().SimulateFull(CreateInput(1729, EngineVersion.V10_10));
        var home = report.Home.Ratings;
        Assert.Equal(11, home.Count);
        Assert.All(home, player =>
        {
            Assert.True(player.Started);
            Assert.Equal(report.DurationMinutes, player.MinutesPlayed);
            Assert.InRange(player.Rating, 3.0, 10.0);
        });
        Assert.Equal(report.Home.Shots, home.Sum(player => player.Shots));
        Assert.Equal(report.Home.ShotsOnTarget, home.Sum(player => player.ShotsOnTarget));
        Assert.Equal(report.Goalscorers.Count(goal => goal.TeamId == "home" && !goal.IsOwnGoal), home.Sum(player => player.Goals));
        Assert.Equal(report.Goalscorers.Count(goal => goal.TeamId == "home" && goal.AssisterId is not null), home.Sum(player => player.Assists));
        Assert.Equal(report.Home.PassesAttempted, home.Sum(player => player.PassesAttempted));
        Assert.Equal(report.Home.PassesCompleted, home.Sum(player => player.PassesCompleted));
        Assert.Equal(report.Home.DefensiveActionsWon, home.Sum(player => player.DefensiveActionsWon));
        Assert.Equal(report.Home.TacklesWon, home.Sum(player => player.TacklesWon));
        Assert.Equal(report.Home.InterceptionsWon, home.Sum(player => player.InterceptionsWon));
        Assert.Equal(report.Events.Count(e => e.TeamId == "home" && e.Type == MatchEventType.Save), home.Sum(player => player.Saves));
        Assert.Equal(report.Events.Count(e => e.TeamId == "home" && e.Type == MatchEventType.ClearChance), report.Home.ClearChances);
        Assert.Equal(report.Events.Count(e => e.TeamId == "home" && e.Type == MatchEventType.Foul), report.Home.Fouls);
        Assert.Equal(report.Events.Count(e => e.TeamId == "home" && e.Type == MatchEventType.Corner), report.Home.Corners);
        Assert.Equal(report.Home.TacklesWon, report.Events.Count(e => e.TeamId == "home" && e.Type == MatchEventType.TackleWon));
        Assert.Equal(report.Home.InterceptionsWon, report.Events.Count(e => e.TeamId == "home" && e.Type == MatchEventType.InterceptionWon));
        Assert.True(report.Home.PassesAttempted > 0);
        Assert.True(report.Home.DefensiveActionsWon > 0);
        Assert.True(report.Home.ClearChances >= 0);
        Assert.InRange(report.Home.PassesCompleted, 0, report.Home.PassesAttempted);
    }

    [Fact]
    public void BenchPlayersWithoutEffectiveEntryHaveNoAppearance()
    {
        var team = Team("home", "home", PassingStyle.Short);
        var bench = new MatchPlayerInput("home-bench", Position.CentralMidfielder,
            team.Starters[1].EffectiveAttributes, 80, 60);
        var changedTeam = new MatchTeamInput(team.TeamId, team.Starters, new[] { bench }, team.Tactics);
        var away = Team("away", "away", PassingStyle.Direct);
        var result = CreateSimulator().SimulateFull(new MatchInput(changedTeam, away, 987654321, EngineVersion.V10_10));
        Assert.DoesNotContain(result.Home.Ratings, rating => rating.PlayerId == bench.PlayerId);
    }

    [Fact]
    public void EffectiveSubstitutionAndDismissalSetAppearanceMinutesAndRating()
    {
        var team = Team("home", "home", PassingStyle.Short);
        var outgoing = team.Starters[1];
        var dismissed = team.Starters[2];
        var bench = new MatchPlayerInput("home-bench", outgoing.Position, outgoing.EffectiveAttributes, 80, 60);
        var selected = new MatchTeamInput(team.TeamId, team.Starters, new[] { bench }, team.Tactics);
        var away = Team("away", "away", PassingStyle.Direct);
        var input = new MatchInput(selected, away, 1, EngineVersion.V10_10);
        var tracker = new MatchAppearanceTracker(input);
        var events = new System.Collections.Generic.List<MatchEvent>();
        tracker.Advance(team, away, events, 60);
        var substitution = new MatchEvent(10, MatchEventType.Substitution, team.TeamId,
            outgoing.PlayerId, bench.PlayerId, ruleIndex: 0);
        events.Add(substitution);
        tracker.RegisterSubstitutions(new[] { substitution });
        var active = team.Starters.ToArray();
        active[1] = bench;
        var changedTeam = new MatchTeamInput(team.TeamId, active, new[] { outgoing }, team.Tactics);
        var dismissal = new MatchEvent(15, MatchEventType.RedCard, team.TeamId, dismissed.PlayerId);
        events.Add(dismissal);
        tracker.Advance(changedTeam, away, events, 20);

        var appearances = CreateSimulator().RateTeam(selected, Array.Empty<MatchScorer>(), events,
            new MatchScore(0, 0), true, tracker).ToDictionary(player => player.PlayerId);

        Assert.Equal(12, appearances.Count);
        Assert.Equal(60, appearances[outgoing.PlayerId].MinutesPlayed);
        Assert.True(appearances[outgoing.PlayerId].Started);
        Assert.Equal(20, appearances[bench.PlayerId].MinutesPlayed);
        Assert.False(appearances[bench.PlayerId].Started);
        Assert.Equal(60, appearances[dismissed.PlayerId].MinutesPlayed);
        Assert.Equal(1, appearances[dismissed.PlayerId].RedCards);
        Assert.True(appearances[dismissed.PlayerId].Rating < 6.5);
    }

    [Fact]
    public void ExtraTimeDurationIsUsedForStarterMinutes()
    {
        var team = Team("home", "home", PassingStyle.Short);
        var away = Team("away", "away", PassingStyle.Direct);
        var tracker = new MatchAppearanceTracker(new MatchInput(team, away, 1, EngineVersion.V10_10));
        tracker.Advance(team, away, Array.Empty<MatchEvent>(), 90);
        for (var interval = 0; interval < 6; interval++) tracker.Advance(team, away, Array.Empty<MatchEvent>(), 5);
        var ratings = CreateSimulator().RateTeam(team, Array.Empty<MatchScorer>(), Array.Empty<MatchEvent>(),
            new MatchScore(0, 0), true, tracker);
        Assert.Equal(120, tracker.DurationMinutes);
        Assert.All(ratings, player => Assert.Equal(120, player.MinutesPlayed));
    }

    [Fact]
    public void ConfiguredSubstitutionIsAppliedToTheMatchAndCreatesIncomingAppearance()
    {
        var team = Team("home", "home", PassingStyle.Short);
        var outgoing = team.Starters[1];
        var bench = new MatchPlayerInput("home-bench", outgoing.Position, outgoing.EffectiveAttributes, 80, 60);
        team = new MatchTeamInput(team.TeamId, team.Starters, new[] { bench }, team.Tactics);
        var away = Team("away", "away", PassingStyle.Direct);
        var rule = new AutomaticSubstitutionRule(60, outgoing.Position, incomingPlayerId: bench.PlayerId);
        var input = new MatchInput(team, away, 51, EngineVersion.V10_10, homeSubstitutionRules: new[] { rule });

        var report = CreateSimulator().SimulateFull(input);

        Assert.Contains(report.Events, e => e.Type == MatchEventType.Substitution && e.PlayerId == outgoing.PlayerId && e.RelatedPlayerId == bench.PlayerId);
        Assert.Contains(report.Events, e => e.Type == MatchEventType.PassAttempt && e.PlayerId == bench.PlayerId);
        var appearances = report.Home.Ratings.ToDictionary(player => player.PlayerId);
        var substitutionMinute = report.Events.Single(e => e.Type == MatchEventType.Substitution && e.PlayerId == outgoing.PlayerId).Minute;
        Assert.InRange(substitutionMinute, 60, 65);
        Assert.Equal(substitutionMinute, appearances[outgoing.PlayerId].MinutesPlayed);
        Assert.True(appearances[outgoing.PlayerId].Started);
        Assert.Equal(report.DurationMinutes - substitutionMinute, appearances[bench.PlayerId].MinutesPlayed);
        Assert.False(appearances[bench.PlayerId].Started);
    }

    [Fact]
    public void V10_11HomeVenueFavoursHomeSideWhileNeutralVenueStaysBalanced()
    {
        var simulator = CreateSimulator();
        int homeShots = 0, awayShots = 0, neutralHomeShots = 0, neutralAwayShots = 0;
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var home = simulator.SimulateFull(new MatchInput(LevelTeam("home", 60), LevelTeam("away", 60), seed, EngineVersion.V10_11));
            homeShots += home.Home.Shots; awayShots += home.Away.Shots;
            var neutral = simulator.SimulateFull(new MatchInput(LevelTeam("home", 60), LevelTeam("away", 60), seed, EngineVersion.V10_11, isNeutralVenue: true));
            neutralHomeShots += neutral.Home.Shots; neutralAwayShots += neutral.Away.Shots;
        }

        Assert.True(homeShots > awayShots * 1.15, $"home {homeShots} vs away {awayShots}");
        Assert.InRange(neutralHomeShots / (double)neutralAwayShots, 0.9, 1.1);
    }

    [Fact]
    public void V10_11WeakerSideKeepsCreatingShotsUnlikeLegacyThreshold()
    {
        var simulator = CreateSimulator();
        int smoothUnderdogShots = 0, legacyUnderdogShots = 0;
        for (ulong seed = 1; seed <= 100; seed++)
        {
            smoothUnderdogShots += simulator.SimulateFull(new MatchInput(LevelTeam("home", 70), LevelTeam("away", 60),
                seed, EngineVersion.V10_11, isNeutralVenue: true)).Away.Shots;
            legacyUnderdogShots += simulator.SimulateFull(new MatchInput(LevelTeam("home", 70), LevelTeam("away", 60),
                seed, EngineVersion.V10_10, isNeutralVenue: true)).Away.Shots;
        }

        Assert.True(smoothUnderdogShots > 300, $"underdog shots {smoothUnderdogShots}");
        Assert.Equal(0, legacyUnderdogShots);
    }

    [Theory]
    [InlineData(EngineVersion.V10_10, "bf6ad441893f8790252346f51e5cdc9c0b0de245e41e5ee09c3cb1a049cc6878")]
    [InlineData(EngineVersion.V10_11, "c1560275150fed965d680c81893cd98a4ab7b0344d86ae490f25d94c058650d0")]
    [InlineData(EngineVersion.V10_12, "c354f96dc625737126e13d26475b7ab8c66471599c0f0419f732b25c67666e80")]
    public void EngineVersionProducesPinnedEventStream(EngineVersion version, string expectedSha256)
    {
        // Pins each engine's behaviour: any change in the hash requires a new EngineVersion (GDD 14.7).
        var simulator = CreateSimulator();
        var keys = new System.Text.StringBuilder();
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var report = simulator.SimulateFull(new MatchInput(LevelTeam("home", 70), LevelTeam("away", 60), seed, version));
            keys.Append(report.Score.HomeGoals).Append('-').Append(report.Score.AwayGoals).Append('|')
                .Append(report.Home.Shots).Append('|').Append(report.Away.Shots).Append('\n');
            foreach (var matchEvent in report.Events) keys.Append(EventKey(matchEvent)).Append('\n');
        }
        var actual = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(keys.ToString()))).ToLowerInvariant();
        Assert.Equal(expectedSha256, actual);
    }

    [Theory]
    [InlineData(EngineVersion.V10_10, "0edc186a501ebb915f21ae2a930d74d3d3ec8b582c8d126a3c99db2decaea07c")]
    [InlineData(EngineVersion.V10_11, "25ab28f2c173d08f761111a9daccd0218f91a9137b3b58a9257814582d4ea883")]
    [InlineData(EngineVersion.V10_12, "8ed1e4ef876e8bedc65e44e4a00650900be6e416123b686a48d09935438af4b2")]
    public void WidthAndPressingInputsProducePinnedEventStream(EngineVersion version, string expectedSha256)
    {
        // Pins width factors and LowBlock/High/Gegenpressing inputs (GDD 14.7). Knockout extra time is not pinned:
        // a tied knockout currently throws in MatchState.StartExtraTime (pre-existing, out of scope).
        var simulator = CreateSimulator();
        var keys = new System.Text.StringBuilder();
        for (ulong seed = 1; seed <= 24; seed++)
        {
            var report = simulator.SimulateFull(new MatchInput(
                TacticTeam("home", 60, TeamWidth.Narrow, PressingStyle.LowBlock),
                TacticTeam("away", 60, TeamWidth.Wide, PressingStyle.Gegenpressing), seed, version));
            Append(keys, report);
        }
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var report = simulator.SimulateFull(new MatchInput(
                TacticTeam("home", 60, TeamWidth.Wide, PressingStyle.High),
                TacticTeam("away", 60, TeamWidth.Narrow, PressingStyle.Medium), seed, version,
                isNeutralVenue: true));
            Append(keys, report);
        }
        var actual = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(keys.ToString()))).ToLowerInvariant();
        Assert.Equal(expectedSha256, actual);
    }

    // ---- E05-09: substitutions and contingencies (GDD 6.7, 10.9) ----

    [Fact]
    public void RedCardWithoutSubstituteLeavesTheTeamWithTenAndNoReplacement()
    {
        var simulator = CreateSimulator();
        MatchReport? report = null;
        MatchEvent? red = null;
        for (ulong seed = 1; seed <= 3000 && red is null; seed++)
        {
            report = simulator.SimulateFull(CreateInput(seed, EngineVersion.V10_11));
            red = report.Events.FirstOrDefault(e => e.TeamId == "home" && e.Type == MatchEventType.RedCard);
        }
        Assert.NotNull(red);

        Assert.DoesNotContain(report!.Events, e => e.TeamId == "home" && e.Type == MatchEventType.Substitution);
        Assert.DoesNotContain(report.Events, e => e.PlayerId == red!.PlayerId && e.Minute > red.Minute);
        Assert.Equal(11, report.Home.Ratings.Count);
    }

    [Fact]
    public void ExpelledPlayerIsNotReplacedEvenWithASamePositionSubstitute()
    {
        var team = Team("home", "home", PassingStyle.Short);
        var expelled = team.Starters[1];
        var bench = Bench("home-bench", expelled.Position, team);
        team = new MatchTeamInput(team.TeamId, team.Starters, new[] { bench }, team.Tactics);
        var events = new[] { new MatchEvent(30, MatchEventType.RedCard, team.TeamId, expelled.PlayerId) };

        var result = AutomaticSubstitutionEvaluator.Evaluate(team,
            new[] { new AutomaticSubstitutionRule(60, expelled.Position, incomingPlayerId: bench.PlayerId) },
            events, 60, AutomaticSubstitutionMode.Slice);

        AssertSingleFailure(result, AutomaticSubstitutionFailureReason.PlayerExpelled);
    }

    [Fact]
    public void GoalkeeperRuleWithoutSubstituteGoalkeeperOrEmergencyIdRecordsMissingEmergencyGoalkeeper()
    {
        var team = Team("home", "home", PassingStyle.Short);
        var outfieldBench = Bench("home-bench", Position.CentreBack, team);
        team = new MatchTeamInput(team.TeamId, team.Starters, new[] { outfieldBench }, team.Tactics);

        var result = AutomaticSubstitutionEvaluator.Evaluate(team,
            new[] { new AutomaticSubstitutionRule(60, Position.Goalkeeper) },
            Array.Empty<MatchEvent>(), 60, AutomaticSubstitutionMode.Slice);

        AssertSingleFailure(result, AutomaticSubstitutionFailureReason.MissingEmergencyGoalkeeper);
    }

    [Fact]
    public void GoalkeeperRuleWithEmergencyIdBringsOnTheNamedOutfieldPlayer()
    {
        var team = Team("home", "home", PassingStyle.Short);
        var keeper = team.Starters.Single(p => p.Position == Position.Goalkeeper);
        var emergency = Bench("home-emergency", Position.CentreBack, team);
        team = new MatchTeamInput(team.TeamId, team.Starters, new[] { emergency }, team.Tactics);

        var result = AutomaticSubstitutionEvaluator.Evaluate(team,
            new[] { new AutomaticSubstitutionRule(60, Position.Goalkeeper, emergencyGoalkeeperId: emergency.PlayerId) },
            Array.Empty<MatchEvent>(), 60, AutomaticSubstitutionMode.Slice);

        var change = Assert.Single(result);
        Assert.Equal(MatchEventType.Substitution, change.Type);
        Assert.Equal(keeper.PlayerId, change.PlayerId);
        Assert.Equal(emergency.PlayerId, change.RelatedPlayerId);
    }

    [Theory]
    [InlineData("not-in-squad")]
    [InlineData("home-1")] // a starter, not a substitute
    public void EmergencyIdOutsideTheBenchNeverInventsASubstitute(string emergencyId)
    {
        var team = Team("home", "home", PassingStyle.Short);
        team = new MatchTeamInput(team.TeamId, team.Starters, new[] { Bench("home-bench", Position.CentreBack, team) }, team.Tactics);

        var result = AutomaticSubstitutionEvaluator.Evaluate(team,
            new[] { new AutomaticSubstitutionRule(60, Position.Goalkeeper, emergencyGoalkeeperId: emergencyId) },
            Array.Empty<MatchEvent>(), 60, AutomaticSubstitutionMode.Slice);

        AssertSingleFailure(result, AutomaticSubstitutionFailureReason.NoAvailableSubstitute);
    }

    [Theory]
    [InlineData(MatchEventType.RedCard, AutomaticSubstitutionFailureReason.PlayerExpelled)]
    [InlineData(MatchEventType.Injury, AutomaticSubstitutionFailureReason.PlayerInjured)]
    public void GoalkeeperRuleAfterTheKeeperIsLostStillReportsExpelledOrInjured(MatchEventType loss,
        AutomaticSubstitutionFailureReason expected)
    {
        // The evaluator is unchanged by E05-09 (it protects V10_11): a rule that targets the lost keeper's slot
        // reports why it cannot act. Replacing the keeper is the reactive contingency of V10_12, not a rule outcome.
        var team = Team("home", "home", PassingStyle.Short);
        var keeper = team.Starters.Single(p => p.Position == Position.Goalkeeper);
        team = new MatchTeamInput(team.TeamId, team.Starters, new[] { Bench("home-bench", Position.CentreBack, team) }, team.Tactics);
        var events = new[] { new MatchEvent(30, loss, team.TeamId, keeper.PlayerId, injuryDays: loss == MatchEventType.Injury ? 3 : 0) };

        var result = AutomaticSubstitutionEvaluator.Evaluate(team,
            new[] { new AutomaticSubstitutionRule(60, Position.Goalkeeper) },
            events, 60, AutomaticSubstitutionMode.Slice);

        AssertSingleFailure(result, expected);
    }

    [Theory]
    [InlineData(MatchEventType.RedCard)]
    [InlineData(MatchEventType.Injury)]
    public void LostGoalkeeperWithEmergencyIdPutsTheNamedPlayerInGoal(MatchEventType loss)
    {
        // Adjusted for E05-09 (GDD 10.9): the contingency is resolved reactively, not by the substitution rule.
        // An expelled keeper never brings an outfielder from the bench, so the named player must already be on the
        // pitch and the team plays with ten. An injured keeper with changes left is replaced by the named bench
        // player, through a substitution without rule index plus the emergency goalkeeper event.
        var home = Team("home", "home", PassingStyle.Short);
        var keeper = home.Starters.Single(p => p.Position == Position.Goalkeeper);
        var named = loss == MatchEventType.RedCard
            ? home.Starters[5]
            : Bench("home-emergency", Position.CentreBack, home);
        var rule = new AutomaticSubstitutionRule(120, Position.Goalkeeper, emergencyGoalkeeperId: named.PlayerId);
        var input = Quiet(30, seed => new MatchInput(
            new MatchTeamInput(home.TeamId, home.Starters, loss == MatchEventType.Injury ? new[] { named } : Array.Empty<MatchPlayerInput>(), home.Tactics),
            Team("away", "away", PassingStyle.Direct), seed, EngineVersion.V10_12, homeSubstitutionRules: new[] { rule }));

        var report = CreateSimulator().SimulateFull(input, new[] { Script(30, loss, "home", keeper.PlayerId) });

        var emergency = Assert.Single(report.Events, e => e.Type == MatchEventType.EmergencyGoalkeeper);
        Assert.Equal(named.PlayerId, emergency.PlayerId);
        Assert.Equal(keeper.PlayerId, emergency.RelatedPlayerId);
        Assert.Equal(30, emergency.Minute);
        if (loss == MatchEventType.RedCard)
            Assert.DoesNotContain(report.Events, e => e.Type == MatchEventType.Substitution);
        else
        {
            var substitution = Assert.Single(report.Events, e => e.Type == MatchEventType.Substitution);
            Assert.Equal((keeper.PlayerId, named.PlayerId, (int?)null), (substitution.PlayerId, substitution.RelatedPlayerId, substitution.RuleIndex));
        }
        AssertNoEventsAfter(report, keeper.PlayerId, 30);
    }

    [Theory]
    [InlineData(MatchEventType.RedCard)]
    [InlineData(MatchEventType.Injury)]
    public void LostGoalkeeperWithoutSubstituteGoalkeeperOrEmergencyIdPutsBestFormulaPlayerInGoal(MatchEventType loss)
    {
        // Adjusted for E05-09 (GDD 10.9, 25): the old expectation (MissingEmergencyGoalkeeper) contradicts the approved
        // design, where the team always keeps a keeper chosen by the E06-05 formula among the players on the pitch.
        var home = Team("home", "home", PassingStyle.Short);
        var keeper = home.Starters.Single(p => p.Position == Position.Goalkeeper);
        var best = WithAttributes(home.Starters[7], (PlayerAttribute.Goalkeeping, 90), (PlayerAttribute.Positioning, 90));
        var starters = home.Starters.Select((p, index) => index == 7 ? best : p).ToArray();
        var bench = loss == MatchEventType.Injury ? new[] { Bench("home-bench", Position.CentreBack, home) } : Array.Empty<MatchPlayerInput>();
        var input = Quiet(30, seed => new MatchInput(new MatchTeamInput(home.TeamId, starters, bench, home.Tactics),
            Team("away", "away", PassingStyle.Direct), seed, EngineVersion.V10_12));

        var report = CreateSimulator().SimulateFull(input, new[] { Script(30, loss, "home", keeper.PlayerId) });

        var emergency = Assert.Single(report.Events, e => e.Type == MatchEventType.EmergencyGoalkeeper);
        Assert.Equal(best.PlayerId, emergency.PlayerId);
        if (loss == MatchEventType.RedCard)
            Assert.DoesNotContain(report.Events, e => e.Type == MatchEventType.Substitution);
        else
        {
            // The goalkeeper's replacement covers the slot the best player left, logged as keeper -> bench player.
            var substitution = Assert.Single(report.Events, e => e.Type == MatchEventType.Substitution);
            Assert.Equal((keeper.PlayerId, "home-bench", (int?)null), (substitution.PlayerId, substitution.RelatedPlayerId, substitution.RuleIndex));
        }
        AssertNoEventsAfter(report, keeper.PlayerId, 30);
    }

    [Fact]
    public void SubstitutionLimitStopsFurtherRulesAndCountsEarlierChanges()
    {
        var team = Team("home", "home", PassingStyle.Short);
        var first = team.Starters[1];
        var second = team.Starters[5];
        var benchFirst = Bench("home-bench-1", first.Position, team);
        var benchSecond = Bench("home-bench-2", second.Position, team);
        team = new MatchTeamInput(team.TeamId, team.Starters, new[] { benchFirst, benchSecond }, team.Tactics);
        var rules = new[]
        {
            new AutomaticSubstitutionRule(60, first.Position, incomingPlayerId: benchFirst.PlayerId),
            new AutomaticSubstitutionRule(60, second.Position, incomingPlayerId: benchSecond.PlayerId)
        };

        var result = AutomaticSubstitutionEvaluator.Evaluate(team, rules, Array.Empty<MatchEvent>(), 60,
            AutomaticSubstitutionMode.Mvp, substitutionLimit: 1);

        Assert.Equal(2, result.Count);
        Assert.Equal(MatchEventType.Substitution, result[0].Type);
        Assert.Equal(MatchEventType.SubstitutionFailed, result[1].Type);
        Assert.Equal(AutomaticSubstitutionFailureReason.SubstitutionLimitReached, result[1].FailureReason);
        Assert.Equal(1, result[1].RuleIndex);

        var earlier = new[] { new MatchEvent(55, MatchEventType.Substitution, team.TeamId, "home-9", "home-elsewhere", ruleIndex: 2) };
        var limited = AutomaticSubstitutionEvaluator.Evaluate(team, rules.Take(1).ToArray(), earlier, 60,
            AutomaticSubstitutionMode.Slice, substitutionLimit: 1);
        AssertSingleFailure(limited, AutomaticSubstitutionFailureReason.SubstitutionLimitReached);
    }

    [Fact]
    public void EmergencyGoalkeeperSubstitutionRunsThroughTheFullMatch()
    {
        var team = Team("home", "home", PassingStyle.Short);
        var keeper = team.Starters.Single(p => p.Position == Position.Goalkeeper);
        var emergency = Bench("home-emergency", Position.CentreBack, team);
        team = new MatchTeamInput(team.TeamId, team.Starters, new[] { emergency }, team.Tactics);
        var rule = new AutomaticSubstitutionRule(60, Position.Goalkeeper, emergencyGoalkeeperId: emergency.PlayerId);
        // Adjusted for E05-09: everything about an outfielder in goal lives under V10_12 (V10_11 keeps its former
        // behaviour, including the crash this scenario used to hit). Same asserts plus the new event and alert.
        // The seed is the first one without a home red card or injury before the rule minute, because V10_12 would
        // otherwise spend the single bench player covering an injured outfielder.
        var input = Quiet(60, seed => new MatchInput(team, Team("away", "away", PassingStyle.Direct), seed, EngineVersion.V10_12,
            homeSubstitutionRules: new[] { rule }));

        var report = CreateSimulator().SimulateFull(input);

        Assert.Contains(report.Events, e => e.Type == MatchEventType.Substitution && e.PlayerId == keeper.PlayerId && e.RelatedPlayerId == emergency.PlayerId);
        Assert.Contains(report.Home.Ratings, r => r.PlayerId == emergency.PlayerId);
        var emergencyEvent = Assert.Single(report.Events, e => e.Type == MatchEventType.EmergencyGoalkeeper);
        Assert.Equal(emergency.PlayerId, emergencyEvent.PlayerId);
        Assert.Equal(keeper.PlayerId, emergencyEvent.RelatedPlayerId);
        Assert.True(emergencyEvent.Minute >= 60);
        var alert = Assert.Single(report.Alerts);
        Assert.Equal("lineup.alerts.emergency_goalkeeper", alert.Key);
        Assert.Equal(emergency.PlayerId, alert.Variables["player"]);
    }

    // ---- E05-09: V10_12 in-match contingencies (GDD 6.7, 10.9, 25), driven through the scripted-incident seam ----

    [Fact]
    public void ScriptedIncidentsAreValidatedAndOnlyAvailableFromV10_12()
    {
        var simulator = CreateSimulator();
        var legacy = CreateInput(1, EngineVersion.V10_11);
        var current = CreateInput(1, EngineVersion.V10_12);

        Assert.Throws<ArgumentException>(() => simulator.SimulateFull(legacy, new[] { Script(30, MatchEventType.RedCard, "home", "home-0") }));
        Assert.Throws<ArgumentException>(() => simulator.SimulateFull(current, new[] { Script(32, MatchEventType.RedCard, "home", "home-0") }));
        Assert.Throws<ArgumentException>(() => simulator.SimulateFull(current, new[] { Script(0, MatchEventType.RedCard, "home", "home-0") }));
        Assert.Throws<ArgumentException>(() => simulator.SimulateFull(current, new[] { Script(95, MatchEventType.RedCard, "home", "home-0") }));
        Assert.Throws<ArgumentException>(() => simulator.SimulateFull(current, new[] { Script(30, MatchEventType.RedCard, "other", "home-0") }));
        Assert.Throws<ArgumentException>(() => simulator.SimulateFull(current, new[] { new MatchEvent(30, MatchEventType.YellowCard, "home", "home-3") }));
    }

    [Fact]
    public void ExpelledGoalkeeperWithBenchGoalkeeperBringsHimOnForTheMostAdvancedOutfielder()
    {
        var home = Team("home", "home", PassingStyle.Short);
        var keeper = home.Starters[0];
        var benchKeeper = Bench("home-bench-gk", Position.Goalkeeper, home);
        var input = Quiet(30, seed => InputWithBench(home, new[] { benchKeeper, Bench("home-bench-cb", Position.CentreBack, home) }, seed));

        var report = CreateSimulator().SimulateFull(input, new[] { Script(30, MatchEventType.RedCard, "home", keeper.PlayerId) });

        var substitution = Assert.Single(report.Events, e => e.Type == MatchEventType.Substitution && e.Minute == 30);
        Assert.Equal(benchKeeper.PlayerId, substitution.RelatedPlayerId);
        Assert.Null(substitution.RuleIndex);
        var formation = FormationCatalog.Load(Path.Combine(Config, "formations.json"))["4-4-2"].Points;
        // D2: the outfielder who leaves is the most advanced one (highest Y), then lowest fitness, then ordinal id.
        var mostAdvanced = home.Starters.Select((p, index) => (p, formation[index].Y))
            .Where(item => item.p.Position != Position.Goalkeeper)
            .OrderByDescending(item => item.Y).ThenBy(item => item.p.Fitness).ThenBy(item => item.p.PlayerId, StringComparer.Ordinal).First().p;
        Assert.Equal(mostAdvanced.PlayerId, substitution.PlayerId);
        Assert.DoesNotContain(report.Events, e => e.Type == MatchEventType.EmergencyGoalkeeper);
        Assert.Empty(report.Alerts);
        AssertNoEventsAfter(report, keeper.PlayerId, 30);
        AssertNoEventsAfter(report, mostAdvanced.PlayerId, 30);
        Assert.Equal(30, report.Home.Ratings.Single(r => r.PlayerId == keeper.PlayerId).MinutesPlayed);
        Assert.Equal(report.DurationMinutes - 30, report.Home.Ratings.Single(r => r.PlayerId == benchKeeper.PlayerId).MinutesPlayed);
    }

    [Fact]
    public void ExpelledGoalkeeperWithoutBenchGoalkeeperUsesTheNamedOnPitchPlayerAndRaisesTheAlert()
    {
        var home = Team("home", "home", PassingStyle.Short);
        var named = home.Starters[9];
        var rule = new AutomaticSubstitutionRule(120, Position.Goalkeeper, emergencyGoalkeeperId: named.PlayerId);
        var input = Quiet(30, seed => new MatchInput(InputWithBench(home, Array.Empty<MatchPlayerInput>(), seed).HomeTeam,
            Team("away", "away", PassingStyle.Direct), seed, EngineVersion.V10_12, homeSubstitutionRules: new[] { rule }));

        var report = CreateSimulator().SimulateFull(input, new[] { Script(30, MatchEventType.RedCard, "home", "home-0") });

        var emergency = Assert.Single(report.Events, e => e.Type == MatchEventType.EmergencyGoalkeeper);
        Assert.Equal(named.PlayerId, emergency.PlayerId);
        var alert = Assert.Single(report.Alerts);
        Assert.Equal("lineup.alerts.emergency_goalkeeper", alert.Key);
        Assert.Equal(named.PlayerId, alert.Variables["player"]);
        Assert.Equal(30, alert.Variables["minute"]);
        Assert.DoesNotContain(report.Events, e => e.Type == MatchEventType.Substitution);
        AssertNoEventsAfter(report, "home-0", 30);
        Assert.Equal(report.DurationMinutes, report.Home.Ratings.Single(r => r.PlayerId == named.PlayerId).MinutesPlayed);
    }

    [Fact]
    public void ExpelledGoalkeeperWithoutBenchGoalkeeperOrIdUsesTheBestPlayerByTheFormula()
    {
        var home = Team("home", "home", PassingStyle.Short);
        var best = WithAttributes(home.Starters[3], (PlayerAttribute.Goalkeeping, 80), (PlayerAttribute.Positioning, 70));
        var runnerUp = WithAttributes(home.Starters[8], (PlayerAttribute.Goalkeeping, 80), (PlayerAttribute.Positioning, 60));
        var starters = home.Starters.Select((p, index) => index == 3 ? best : index == 8 ? runnerUp : p).ToArray();
        var input = Quiet(30, seed => new MatchInput(new MatchTeamInput("home", starters, Array.Empty<MatchPlayerInput>(), home.Tactics),
            Team("away", "away", PassingStyle.Direct), seed, EngineVersion.V10_12));

        var report = CreateSimulator().SimulateFull(input, new[] { Script(30, MatchEventType.RedCard, "home", "home-0") });

        Assert.Equal(best.PlayerId, Assert.Single(report.Events, e => e.Type == MatchEventType.EmergencyGoalkeeper).PlayerId);
        Assert.Single(report.Alerts);
    }

    [Fact]
    public void ExpelledGoalkeeperWithBenchGoalkeeperButNoChangesLeftUsesAnOnPitchEmergencyKeeper()
    {
        var home = Team("home", "home", PassingStyle.Short);
        var benchKeeper = Bench("home-bench-gk", Position.Goalkeeper, home);
        var input = Quiet(30, seed => new MatchInput(InputWithBench(home, new[] { benchKeeper }, seed).HomeTeam,
            Team("away", "away", PassingStyle.Direct), seed, EngineVersion.V10_12, substitutionLimit: 0));

        var report = CreateSimulator().SimulateFull(input, new[] { Script(30, MatchEventType.RedCard, "home", "home-0") });

        Assert.DoesNotContain(report.Events, e => e.Type == MatchEventType.Substitution);
        Assert.Single(report.Events, e => e.Type == MatchEventType.EmergencyGoalkeeper);
        Assert.DoesNotContain(report.Home.Ratings, r => r.PlayerId == benchKeeper.PlayerId);
    }

    [Fact]
    public void InjuredGoalkeeperWithBenchGoalkeeperIsReplacedByANormalSubstitution()
    {
        var home = Team("home", "home", PassingStyle.Short);
        var benchKeeper = Bench("home-bench-gk", Position.Goalkeeper, home);
        var input = Quiet(35, seed => InputWithBench(home, new[] { benchKeeper, Bench("home-bench-cb", Position.CentreBack, home) }, seed));

        var report = CreateSimulator().SimulateFull(input, new[] { Script(35, MatchEventType.Injury, "home", "home-0") });

        var substitution = Assert.Single(report.Events, e => e.Type == MatchEventType.Substitution && e.Minute == 35);
        Assert.Equal(("home-0", benchKeeper.PlayerId, (int?)null), (substitution.PlayerId, substitution.RelatedPlayerId, substitution.RuleIndex));
        Assert.Equal(35, substitution.Minute);
        Assert.DoesNotContain(report.Events, e => e.Type == MatchEventType.EmergencyGoalkeeper);
        AssertNoEventsAfter(report, "home-0", 35);
    }

    [Fact]
    public void InjuredGoalkeeperWithoutBenchGoalkeeperMovesTheBestPlayerToGoalAndCoversTheHole()
    {
        var home = Team("home", "home", PassingStyle.Short);
        var best = WithAttributes(home.Starters[4], (PlayerAttribute.Goalkeeping, 85), (PlayerAttribute.Positioning, 85));
        var starters = home.Starters.Select((p, index) => index == 4 ? best : p).ToArray();
        var cover = Bench("home-bench-1", best.Position, home);
        var input = Quiet(40, seed => new MatchInput(new MatchTeamInput("home", starters, new[] { Bench("home-bench-0", Position.Striker, home), cover }, home.Tactics),
            Team("away", "away", PassingStyle.Direct), seed, EngineVersion.V10_12));

        var report = CreateSimulator().SimulateFull(input, new[] { Script(40, MatchEventType.Injury, "home", "home-0") });

        Assert.Equal(best.PlayerId, Assert.Single(report.Events, e => e.Type == MatchEventType.EmergencyGoalkeeper).PlayerId);
        var substitution = Assert.Single(report.Events, e => e.Type == MatchEventType.Substitution && e.Minute == 40);
        // D3: the cover is the bench player with the same position as the vacated slot, even if another comes first.
        Assert.Equal(("home-0", cover.PlayerId, (int?)null), (substitution.PlayerId, substitution.RelatedPlayerId, substitution.RuleIndex));
        AssertNoEventsAfter(report, "home-0", 40);
        Assert.Contains(report.Home.Ratings, r => r.PlayerId == cover.PlayerId);
    }

    [Fact]
    public void InjuredGoalkeeperWithNoChangesLeftMovesAnOnPitchPlayerToGoalAndPlaysWithTen()
    {
        var home = Team("home", "home", PassingStyle.Short);
        var input = Quiet(40, seed => new MatchInput(InputWithBench(home, new[] { Bench("home-bench-cb", Position.CentreBack, home) }, seed).HomeTeam,
            Team("away", "away", PassingStyle.Direct), seed, EngineVersion.V10_12, substitutionLimit: 0));

        var report = CreateSimulator().SimulateFull(input, new[] { Script(40, MatchEventType.Injury, "home", "home-0") });

        Assert.DoesNotContain(report.Events, e => e.Type == MatchEventType.Substitution);
        Assert.Single(report.Events, e => e.Type == MatchEventType.EmergencyGoalkeeper);
        Assert.Equal(40, report.Home.Ratings.Single(r => r.PlayerId == "home-0").MinutesPlayed);
        AssertNoEventsAfter(report, "home-0", 40);
    }

    [Fact]
    public void ReactiveSubstitutionsShareTheSubstitutionLimitWithTheRules()
    {
        var home = Team("home", "home", PassingStyle.Short);
        var benchKeeper = Bench("home-bench-gk", Position.Goalkeeper, home);
        var input = Quiet(35, seed => new MatchInput(
            InputWithBench(home, new[] { benchKeeper, Bench("home-bench-cb", Position.CentreBack, home) }, seed).HomeTeam,
            Team("away", "away", PassingStyle.Direct), seed, EngineVersion.V10_12, substitutionLimit: 1));

        var report = CreateSimulator().SimulateFull(input, new[]
        {
            Script(30, MatchEventType.Injury, "home", "home-3"),
            Script(35, MatchEventType.Injury, "home", "home-0")
        });

        // The only change is spent covering the injured outfielder (a goalkeeper is never a cover), so the keeper
        // injury finds no change left and an on-pitch player goes in goal.
        Assert.Equal("home-bench-cb", Assert.Single(report.Events, e => e.Type == MatchEventType.Substitution).RelatedPlayerId);
        Assert.DoesNotContain(report.Events, e => e.Type == MatchEventType.Substitution && e.RelatedPlayerId == benchKeeper.PlayerId);
        Assert.Single(report.Events, e => e.Type == MatchEventType.EmergencyGoalkeeper);
    }

    [Fact]
    public void EmergencyGoalkeeperSaveFactorPenalizesAttributesAndNeverDropsBelowOne()
    {
        Assert.Equal(48, MatchdaySimulator.PenalizeEmergencyAttribute(60, 0.80));
        Assert.Equal(79, MatchdaySimulator.PenalizeEmergencyAttribute(99, 0.80));
        Assert.Equal(2, MatchdaySimulator.PenalizeEmergencyAttribute(3, 0.50)); // 1.5 rounds half up
        Assert.Equal(1, MatchdaySimulator.PenalizeEmergencyAttribute(1, 0.10));
        Assert.Equal(60, MatchdaySimulator.PenalizeEmergencyAttribute(60, 1.0));
    }

    [Fact]
    public void EmergencyGoalkeeperPenaltyFactorLetsInMoreGoalsWithoutChangingTheRandomFlow()
    {
        var formations = FormationCatalog.Load(Path.Combine(Config, "formations.json"));
        MatchdaySimulator WithFactor(double factor)
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(Config, "params.json")))!;
            node["matchSimulation"]!["emergencyGoalkeeperSaveFactor"] = factor;
            return new MatchdaySimulator(ParamsConfig.LoadJson(node.ToJsonString()), formations);
        }
        int Conceded(MatchdaySimulator simulator)
        {
            var total = 0;
            for (ulong seed = 1; seed <= 150; seed++)
            {
                var report = simulator.SimulateFull(CreateInput(seed, EngineVersion.V10_12),
                    new[] { Script(5, MatchEventType.RedCard, "home", "home-0") });
                total += report.Score.AwayGoals;
            }
            return total;
        }

        var unpenalized = Conceded(WithFactor(1.0));
        var penalized = Conceded(WithFactor(0.05));

        Assert.True(penalized > unpenalized, $"penalized {penalized} vs unpenalized {unpenalized}");
    }

    [Fact]
    public void ExpelledOutfielderIsNeverReplacedEvenWithABenchUnderV10_12()
    {
        var home = Team("home", "home", PassingStyle.Short);
        var input = Quiet(120, seed => InputWithBench(home, new[] { Bench("home-bench-cb", Position.CentreBack, home) }, seed));

        var report = CreateSimulator().SimulateFull(input, new[] { Script(30, MatchEventType.RedCard, "home", "home-3") });

        // Later random incidents (the lineup differs from the unscripted run) may use the bench; only minute 30 matters.
        Assert.DoesNotContain(report.Events, e => e.Minute <= 30 && e.Type is MatchEventType.Substitution or MatchEventType.EmergencyGoalkeeper);
        AssertNoEventsAfter(report, "home-3", 30);
        Assert.Equal(30, report.Home.Ratings.Single(r => r.PlayerId == "home-3").MinutesPlayed);
    }

    [Fact]
    public void ExpelledGoalkeeperNamingABenchOutfielderStillUsesAnOnPitchPlayer()
    {
        var home = Team("home", "home", PassingStyle.Short);
        var rule = new AutomaticSubstitutionRule(120, Position.Goalkeeper, emergencyGoalkeeperId: "home-bench-cb");
        var input = Quiet(120, seed => new MatchInput(
            InputWithBench(home, new[] { Bench("home-bench-cb", Position.CentreBack, home) }, seed).HomeTeam,
            Team("away", "away", PassingStyle.Direct), seed, EngineVersion.V10_12, homeSubstitutionRules: new[] { rule }));

        var report = CreateSimulator().SimulateFull(input, new[] { Script(30, MatchEventType.RedCard, "home", "home-0") });

        Assert.DoesNotContain(report.Events, e => e.Minute <= 30 && e.Type == MatchEventType.Substitution);
        var emergency = report.Events.First(e => e.Type == MatchEventType.EmergencyGoalkeeper);
        Assert.Equal(30, emergency.Minute);
        Assert.Equal("home-0", emergency.RelatedPlayerId);
        Assert.NotEqual("home-bench-cb", emergency.PlayerId);
    }

    [Fact]
    public void SaveFactorNeverAffectsNaturalGoalkeepers()
    {
        var formations = FormationCatalog.Load(Path.Combine(Config, "formations.json"));
        MatchdaySimulator WithFactor(double factor)
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(Config, "params.json")))!;
            node["matchSimulation"]!["emergencyGoalkeeperSaveFactor"] = factor;
            return new MatchdaySimulator(ParamsConfig.LoadJson(node.ToJsonString()), formations);
        }
        var home = Team("home", "home", PassingStyle.Short);
        var benchKeeper = Bench("home-bench-gk", Position.Goalkeeper, home);
        // A natural substitute keeper (injured keeper replaced normally) is never penalized: the factor is irrelevant.
        var script = new[] { Script(35, MatchEventType.Injury, "home", "home-0") };
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var input = InputWithBench(home, new[] { benchKeeper }, seed);
            AssertEquivalent(WithFactor(1.0).SimulateFull(input, script), WithFactor(0.05).SimulateFull(input, script));
            AssertEquivalent(WithFactor(1.0).SimulateFull(CreateInput(seed, EngineVersion.V10_12)), WithFactor(0.05).SimulateFull(CreateInput(seed, EngineVersion.V10_12)));
        }
    }

    [Fact]
    public void ContingencyMatchesAreDeterministicAndFullEqualsHeadless()
    {
        var home = Team("home", "home", PassingStyle.Short);
        var input = InputWithBench(home, new[] { Bench("home-bench-cb", Position.CentreBack, home) }, 69);
        var script = new[]
        {
            Script(30, MatchEventType.Injury, "home", "home-0"),
            Script(50, MatchEventType.RedCard, "home", "home-4")
        };
        var simulator = CreateSimulator();

        var first = simulator.SimulateFull(input, script);
        var second = simulator.SimulateFull(input, script);

        AssertEquivalent(first, second);
        Assert.Equal(first.Alerts.Select(a => a.Key), second.Alerts.Select(a => a.Key));
        // Without scripted incidents the public path equals the headless path in V10_12.
        AssertEquivalent(simulator.SimulateFull(CreateInput(77, EngineVersion.V10_12)),
            simulator.SimulateHeadless(CreateInput(77, EngineVersion.V10_12)).Report);
    }

    [Fact]
    public void InjuredOutfielderWithoutSubstituteLeavesThePitchAndTheTeamPlaysWithOneLess()
    {
        var simulator = CreateSimulator();
        MatchReport? report = null;
        MatchEvent? injury = null;
        for (ulong seed = 1; seed <= 3000 && injury is null; seed++)
        {
            report = simulator.SimulateFull(CreateInput(seed, EngineVersion.V10_12));
            injury = report.Events.FirstOrDefault(e => e.TeamId == "home" && e.Type == MatchEventType.Injury);
        }
        Assert.NotNull(injury);

        Assert.DoesNotContain(report!.Events, e => e.TeamId == "home" && e.Type == MatchEventType.Substitution);
        AssertNoEventsAfter(report, injury!.PlayerId!, injury.Minute);
        Assert.True(report.Home.Ratings.Single(r => r.PlayerId == injury.PlayerId).MinutesPlayed < report.DurationMinutes);
    }

    [Fact]
    public void InjuredOutfielderWithABenchIsReplacedByAReactiveSubstitution()
    {
        var simulator = CreateSimulator();
        var home = Team("home", "home", PassingStyle.Short);
        MatchReport? report = null;
        MatchEvent? injury = null;
        MatchInput? input = null;
        for (ulong seed = 1; seed <= 3000 && injury is null; seed++)
        {
            input = InputWithBench(home, new[] { Bench("home-bench-a", Position.CentreBack, home), Bench("home-bench-b", Position.Striker, home) }, seed);
            report = simulator.SimulateFull(input);
            injury = report.Events.FirstOrDefault(e => e.TeamId == "home" && e.Type == MatchEventType.Injury);
        }
        Assert.NotNull(injury);

        var substitution = report!.Events.First(e => e.TeamId == "home" && e.Type == MatchEventType.Substitution);
        Assert.Equal(injury!.PlayerId, substitution.PlayerId);
        Assert.Equal(injury.Minute, substitution.Minute);
        Assert.Null(substitution.RuleIndex);
        Assert.StartsWith("home-bench-", substitution.RelatedPlayerId);
        AssertNoEventsAfter(report, injury.PlayerId!, injury.Minute);
    }

    [Fact]
    public void V10_11MatchesKeepTheirLegacyBehaviourForInjuredPlayers()
    {
        // Under V10_11 and earlier nothing reacts to injuries: no reactive substitution and no emergency event.
        var simulator = CreateSimulator();
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var report = simulator.SimulateFull(CreateInput(seed, EngineVersion.V10_11));
            Assert.DoesNotContain(report.Events, e => e.Type is MatchEventType.Substitution or MatchEventType.EmergencyGoalkeeper);
            Assert.Empty(report.Alerts);
        }
    }

    // First seed whose unscripted match has no home red card or injury up to the given minute, so that scripted
    // incidents meet an untouched lineup and bench (the scripts consume no randomness).
    private static MatchInput Quiet(int untilMinute, Func<ulong, MatchInput> build)
    {
        var simulator = CreateSimulator();
        for (ulong seed = 1; seed <= 2000; seed++)
        {
            var input = build(seed);
            var report = simulator.SimulateFull(input);
            if (!report.Events.Any(e => e.TeamId == "home" && (e.Type == MatchEventType.RedCard || e.Type == MatchEventType.Injury) && e.Minute <= untilMinute))
                return input;
        }
        throw new InvalidOperationException("No quiet seed found.");
    }

    private static MatchEvent Script(int minute, MatchEventType type, string teamId, string playerId) =>
        new(minute, type, teamId, playerId);

    private static MatchInput InputWithBench(MatchTeamInput home, IReadOnlyList<MatchPlayerInput> bench, ulong seed) =>
        new(new MatchTeamInput(home.TeamId, home.Starters, bench, home.Tactics),
            Team("away", "away", PassingStyle.Direct), seed, EngineVersion.V10_12);

    private static MatchPlayerInput WithAttributes(MatchPlayerInput player, params (PlayerAttribute Attribute, int Value)[] changes)
    {
        var attributes = player.EffectiveAttributes.ToDictionary(pair => pair.Key, pair => pair.Value);
        foreach (var (attribute, value) in changes) attributes[attribute] = value;
        return new MatchPlayerInput(player.PlayerId, player.Position, attributes, player.Fitness, player.Morale);
    }

    private static void AssertNoEventsAfter(MatchReport report, string playerId, int minute) =>
        Assert.DoesNotContain(report.Events, e => e.Minute > minute && e.PlayerId == playerId);

    private static MatchPlayerInput Bench(string playerId, Position position, MatchTeamInput team) =>
        new(playerId, position, team.Starters[1].EffectiveAttributes, 80, 60);

    private static void AssertSingleFailure(IReadOnlyList<MatchEvent> result, AutomaticSubstitutionFailureReason reason)
    {
        var failure = Assert.Single(result);
        Assert.Equal(MatchEventType.SubstitutionFailed, failure.Type);
        Assert.Equal(reason, failure.FailureReason);
        Assert.Null(failure.RelatedPlayerId);
    }

    private static void Append(System.Text.StringBuilder keys, MatchReport report)
    {
        keys.Append(report.Score.HomeGoals).Append('-').Append(report.Score.AwayGoals).Append('|')
            .Append(report.Home.Shots).Append('|').Append(report.Away.Shots).Append('|').Append(report.DurationMinutes).Append('\n');
        foreach (var matchEvent in report.Events) keys.Append(EventKey(matchEvent)).Append('\n');
    }

    private static MatchTeamInput TacticTeam(string teamId, int level, TeamWidth width, PressingStyle pressing)
    {
        var team = LevelTeam(teamId, level);
        return new MatchTeamInput(team.TeamId, team.Starters, team.Substitutes,
            new MatchTactics("4-4-2", TacticalMentality.Balanced, PassingStyle.Mixed, pressing, DefensiveLine.Normal, width));
    }

    private static MatchTeamInput LevelTeam(string teamId, int level)
    {
        var attributes = Enum.GetValues(typeof(PlayerAttribute)).Cast<PlayerAttribute>()
            .ToDictionary(attribute => attribute, _ => level);
        var points = FormationCatalog.Load(Path.Combine(Config, "formations.json"))["4-4-2"].Points;
        var starters = points.Select((point, index) => new MatchPlayerInput(
            teamId + "-" + index, point.Position, attributes, 100, 70)).ToArray();
        return new MatchTeamInput(teamId, starters, Array.Empty<MatchPlayerInput>(),
            new MatchTactics("4-4-2", TacticalMentality.Balanced, PassingStyle.Mixed,
                PressingStyle.Medium, DefensiveLine.Normal, TeamWidth.Normal));
    }

    private static MatchdaySimulator CreateSimulator() => new(
        ParamsConfig.Load(Path.Combine(Config, "params.json")),
        FormationCatalog.Load(Path.Combine(Config, "formations.json")));

    private static MatchInput CreateInput(ulong seed, EngineVersion version) => new(
        Team("home", "home", PassingStyle.Short), Team("away", "away", PassingStyle.Direct),
        seed, version);

    private static MatchTeamInput Team(string teamId, string playerPrefix, PassingStyle passing)
    {
        var attributes = Enum.GetValues(typeof(PlayerAttribute)).Cast<PlayerAttribute>()
            .ToDictionary(attribute => attribute, _ => 60);
        var formation = teamId == "home" ? "4-4-2" : "4-3-3";
        var points = FormationCatalog.Load(Path.Combine(Config, "formations.json"))[formation].Points;
        var starters = points.Select((point, index) => new MatchPlayerInput(
            playerPrefix + "-" + index, point.Position, attributes, 80, 60)).ToArray();
        return new MatchTeamInput(teamId, starters, Array.Empty<MatchPlayerInput>(),
            new MatchTactics(formation, TacticalMentality.Balanced, passing,
                PressingStyle.Medium, DefensiveLine.Normal, TeamWidth.Normal));
    }

    private static void AssertEquivalent(MatchReport expected, MatchReport actual)
    {
        Assert.Equal(expected.Score.HomeGoals, actual.Score.HomeGoals);
        Assert.Equal(expected.Score.AwayGoals, actual.Score.AwayGoals);
        Assert.Equal(expected.RegulationScore.HomeGoals, actual.RegulationScore.HomeGoals);
        Assert.Equal(expected.RegulationScore.AwayGoals, actual.RegulationScore.AwayGoals);
        Assert.Equal(expected.DurationMinutes, actual.DurationMinutes);
        Assert.Equal(expected.Seed, actual.Seed);
        Assert.Equal(expected.EngineVersion, actual.EngineVersion);
        Assert.Equal(expected.Shootout?.HomeGoals, actual.Shootout?.HomeGoals);
        Assert.Equal(expected.Shootout?.AwayGoals, actual.Shootout?.AwayGoals);
        Assert.Equal(expected.Goalscorers.Select(GoalKey), actual.Goalscorers.Select(GoalKey));
        Assert.Equal(expected.Events.Select(EventKey), actual.Events.Select(EventKey));
        Assert.Equal(expected.Home.Possession, actual.Home.Possession);
        Assert.Equal(expected.Home.Shots, actual.Home.Shots);
        Assert.Equal(expected.Home.ShotsOnTarget, actual.Home.ShotsOnTarget);
        Assert.Equal(expected.Home.ExpectedGoals, actual.Home.ExpectedGoals);
        Assert.Equal(expected.Away.Possession, actual.Away.Possession);
        Assert.Equal(expected.Away.Shots, actual.Away.Shots);
        Assert.Equal(expected.Away.ShotsOnTarget, actual.Away.ShotsOnTarget);
        Assert.Equal(expected.Away.ExpectedGoals, actual.Away.ExpectedGoals);
        Assert.Equal(expected.Home.Ratings.Select(r => (r.PlayerId, r.Rating, r.MinutesPlayed, r.Started)), actual.Home.Ratings.Select(r => (r.PlayerId, r.Rating, r.MinutesPlayed, r.Started)));
        Assert.Equal(expected.Away.Ratings.Select(r => (r.PlayerId, r.Rating, r.MinutesPlayed, r.Started)), actual.Away.Ratings.Select(r => (r.PlayerId, r.Rating, r.MinutesPlayed, r.Started)));
    }

    private static string GoalKey(MatchScorer goal) =>
        $"{goal.TeamId}|{goal.PlayerId}|{goal.Minute}|{goal.IsOwnGoal}|{goal.AssisterId}";

    private static string EventKey(MatchEvent matchEvent) =>
        $"{matchEvent.TeamId}|{matchEvent.Type}|{matchEvent.Minute}|{matchEvent.PlayerId}|{matchEvent.RelatedPlayerId}|{matchEvent.InjuryDays}";
}
