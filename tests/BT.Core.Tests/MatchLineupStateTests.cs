using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BT.Core.Domain;
using BT.Core.Sim;
using Xunit;
using PlayerAttribute = BT.Core.Domain.Attribute;

namespace BT.Core.Tests;

// E05-09: structural invariants of the live V10_12 lineup (GDD 6.7, 10.9, 25), checked without the random flow.
public sealed class MatchLineupStateTests
{
    private static readonly string Config = Path.Combine(AppContext.BaseDirectory, "config");
    private static readonly EmergencyGoalkeeperWeights Weights = new(0.7, 0.3, 0.8);

    [Fact]
    public void ExpelledGoalkeeperWithBenchGoalkeeperKeepsOneGoalkeeperAndTenPlayers()
    {
        var (lineup, starters) = Create(bench: new[] { Sub("gk-sub", Position.Goalkeeper) });

        var events = lineup.ResolveLoss(Loss(MatchEventType.RedCard, "home-0"), Points);

        Assert.Equal(MatchEventType.Substitution, Assert.Single(events).Type);
        AssertInvariants(lineup, expectedOnPitch: 10);
        Assert.Equal("gk-sub", GoalkeeperOf(lineup).PlayerId);
        Assert.Null(lineup.EmergencyKeeperId);
        Assert.True(lineup.IsDeparted("home-0"));
        Assert.DoesNotContain(lineup.ToTeamInput().Starters, p => p.PlayerId == events[0].PlayerId);
        Assert.Contains(lineup.ToTeamInput().Starters, p => p.PlayerId == "home-0"); // placeholder only
        Assert.Equal(11, starters.Length);
    }

    [Fact]
    public void ExpelledGoalkeeperWithBenchGoalkeeperAndNoChangesLeftUsesAnOnPitchPlayerWithTen()
    {
        var (lineup, _) = Create(bench: new[] { Sub("gk-sub", Position.Goalkeeper) }, limit: 0);

        var events = lineup.ResolveLoss(Loss(MatchEventType.RedCard, "home-0"), Points);

        Assert.Equal(MatchEventType.EmergencyGoalkeeper, Assert.Single(events).Type);
        AssertInvariants(lineup, expectedOnPitch: 10);
        Assert.Equal(lineup.EmergencyKeeperId, GoalkeeperOf(lineup).PlayerId);
        Assert.NotEqual("gk-sub", GoalkeeperOf(lineup).PlayerId);
    }

    [Fact]
    public void ExpelledGoalkeeperNamingABenchPlayerNeverBringsHimOn()
    {
        // Design: an expelled keeper is never replaced by a bench outfielder, even when EmergencyGoalkeeperId names one.
        var rule = new AutomaticSubstitutionRule(120, Position.Goalkeeper, emergencyGoalkeeperId: "bench-cb");
        var (lineup, _) = Create(bench: new[] { Sub("bench-cb", Position.CentreBack) }, rules: new[] { rule });

        var events = lineup.ResolveLoss(Loss(MatchEventType.RedCard, "home-0"), Points);

        Assert.DoesNotContain(events, e => e.Type == MatchEventType.Substitution);
        Assert.NotEqual("bench-cb", GoalkeeperOf(lineup).PlayerId);
        AssertInvariants(lineup, expectedOnPitch: 10);
    }

    [Fact]
    public void ExpelledGoalkeeperWithNamedOnPitchPlayerPutsHimInGoalEvenIfAnotherIsBetter()
    {
        var rule = new AutomaticSubstitutionRule(120, Position.Goalkeeper, emergencyGoalkeeperId: "home-9");
        var (lineup, _) = Create(bench: Array.Empty<MatchPlayerInput>(), rules: new[] { rule },
            tweak: p => p.PlayerId == "home-3" ? With(p, 95, 95) : p);

        var events = lineup.ResolveLoss(Loss(MatchEventType.RedCard, "home-0"), Points);

        Assert.Equal("home-9", Assert.Single(events).PlayerId);
        Assert.Equal("home-9", GoalkeeperOf(lineup).PlayerId);
        AssertInvariants(lineup, expectedOnPitch: 10);
    }

    [Fact]
    public void FormulaSelectionBreaksTiesByOrdinalIdAndIgnoresDepartedPlayers()
    {
        var (lineup, _) = Create(bench: Array.Empty<MatchPlayerInput>(),
            tweak: p => p.PlayerId is "home-4" or "home-6" or "home-8" ? With(p, 85, 85) : p);

        lineup.ResolveLoss(Loss(MatchEventType.RedCard, "home-4"), Points); // best player expelled first
        var events = lineup.ResolveLoss(Loss(MatchEventType.RedCard, "home-0"), Points);

        // home-4 is departed; home-6 and home-8 tie, the ordinal id wins.
        Assert.Equal("home-6", Assert.Single(events).PlayerId);
        AssertInvariants(lineup, expectedOnPitch: 9);
    }

    [Fact]
    public void InjuredGoalkeeperWithBenchGoalkeeperIsANormalSubstitution()
    {
        var (lineup, _) = Create(bench: new[] { Sub("gk-sub", Position.Goalkeeper), Sub("cb", Position.CentreBack) });

        var events = lineup.ResolveLoss(Loss(MatchEventType.Injury, "home-0"), Points);

        var substitution = Assert.Single(events);
        Assert.Equal((MatchEventType.Substitution, "home-0", "gk-sub", (int?)null), (substitution.Type, substitution.PlayerId, substitution.RelatedPlayerId, substitution.RuleIndex));
        AssertInvariants(lineup, expectedOnPitch: 11);
        Assert.Null(lineup.EmergencyKeeperId);
    }

    [Fact]
    public void InjuredGoalkeeperNamingAnOnPitchPlayerMovesHimAndCoversTheHole()
    {
        var rule = new AutomaticSubstitutionRule(120, Position.Goalkeeper, emergencyGoalkeeperId: "home-9");
        var (lineup, _) = Create(bench: new[] { Sub("cover", Position.Striker) }, rules: new[] { rule });

        var events = lineup.ResolveLoss(Loss(MatchEventType.Injury, "home-0"), Points);

        Assert.Equal(new[] { MatchEventType.Substitution, MatchEventType.EmergencyGoalkeeper }, events.Select(e => e.Type));
        Assert.Equal("home-9", events[1].PlayerId);
        Assert.Equal("home-0", events[1].RelatedPlayerId);
        AssertInvariants(lineup, expectedOnPitch: 11);
        Assert.Equal("home-9", GoalkeeperOf(lineup).PlayerId);
        Assert.Contains(lineup.Slots, p => p.PlayerId == "cover");
    }

    [Fact]
    public void InjuredGoalkeeperWithAnEmptyBenchPlaysWithTenAndNeverInventsASubstitute()
    {
        var (lineup, _) = Create(bench: Array.Empty<MatchPlayerInput>());

        var events = lineup.ResolveLoss(Loss(MatchEventType.Injury, "home-0"), Points);

        Assert.DoesNotContain(events, e => e.Type == MatchEventType.Substitution);
        Assert.Single(events, e => e.Type == MatchEventType.EmergencyGoalkeeper);
        AssertInvariants(lineup, expectedOnPitch: 10);
    }

    [Fact]
    public void LossOfAPlayerThatIsOffThePitchOrAlreadyDepartedChangesNothing()
    {
        var (lineup, _) = Create(bench: new[] { Sub("cb", Position.CentreBack) });
        lineup.ResolveLoss(Loss(MatchEventType.RedCard, "home-3"), Points);

        Assert.Empty(lineup.ResolveLoss(Loss(MatchEventType.Injury, "home-3"), Points)); // already expelled
        Assert.Empty(lineup.ResolveLoss(Loss(MatchEventType.Injury, "cb"), Points)); // on the bench
        Assert.Empty(lineup.ResolveLoss(Loss(MatchEventType.Injury, "nobody"), Points));
        AssertInvariants(lineup, expectedOnPitch: 10);
    }

    [Fact]
    public void ExpelledOutfielderIsNeverReplacedAndInjuredOutfielderWithoutBenchLeaves()
    {
        var (lineup, _) = Create(bench: new[] { Sub("cb", Position.CentreBack) });

        Assert.Empty(lineup.ResolveLoss(Loss(MatchEventType.RedCard, "home-2"), Points));
        Assert.Equal(MatchEventType.Substitution, Assert.Single(lineup.ResolveLoss(Loss(MatchEventType.Injury, "home-3"), Points)).Type);
        Assert.Empty(lineup.ResolveLoss(Loss(MatchEventType.Injury, "home-5"), Points)); // bench already used
        AssertInvariants(lineup, expectedOnPitch: 9);
        Assert.True(lineup.IsDeparted("home-5"));
        Assert.False(lineup.IsDeparted("home-3"));
    }

    [Fact]
    public void RuleSubstitutionOfAnOutfielderIntoGoalMarksHimAsEmergencyAndANaturalKeeperClearsIt()
    {
        var (lineup, _) = Create(bench: new[] { Sub("cb", Position.CentreBack), Sub("gk-sub", Position.Goalkeeper) });

        var toGoal = lineup.ApplySubstitution(new MatchEvent(60, MatchEventType.Substitution, "home", "home-0", "cb", ruleIndex: 0));
        Assert.Equal("cb", Assert.Single(toGoal).PlayerId);
        Assert.Equal("cb", lineup.EmergencyKeeperId);
        AssertInvariants(lineup, expectedOnPitch: 11);

        var back = lineup.ApplySubstitution(new MatchEvent(70, MatchEventType.Substitution, "home", "cb", "gk-sub", ruleIndex: 1));
        Assert.Empty(back);
        Assert.Null(lineup.EmergencyKeeperId);
        Assert.Equal("gk-sub", GoalkeeperOf(lineup).PlayerId);
        AssertInvariants(lineup, expectedOnPitch: 11);
    }

    [Fact]
    public void RepeatedRunsProduceTheSameLineup()
    {
        string Run()
        {
            var (lineup, _) = Create(bench: new[] { Sub("cb", Position.CentreBack) });
            var events = lineup.ResolveLoss(Loss(MatchEventType.Injury, "home-0"), Points)
                .Concat(lineup.ResolveLoss(Loss(MatchEventType.RedCard, "home-6"), Points));
            return string.Join("|", events.Select(e => $"{e.Type}:{e.PlayerId}>{e.RelatedPlayerId}")) + "#" +
                   string.Join(",", lineup.Slots.Select(p => p.PlayerId + p.Position));
        }
        Assert.Equal(Run(), Run());
    }

    private static IReadOnlyList<FormationPoint> Points() =>
        FormationCatalog.Load(Path.Combine(Config, "formations.json"))["4-4-2"].Points;

    private static void AssertInvariants(MatchLineupState lineup, int expectedOnPitch)
    {
        var slots = lineup.Slots;
        Assert.Equal(11, slots.Count);
        Assert.Single(slots, p => p.Position == Position.Goalkeeper);
        Assert.Equal(11, slots.Select(p => p.PlayerId).Distinct().Count());
        Assert.Equal(expectedOnPitch, slots.Count(p => !lineup.IsDeparted(p.PlayerId)));
        var keeper = GoalkeeperOf(lineup);
        Assert.False(lineup.IsDeparted(keeper.PlayerId));
        var team = lineup.ToTeamInput();
        Assert.Equal(11, team.Starters.Count);
        Assert.DoesNotContain(team.Substitutes, s => slots.Any(p => p.PlayerId == s.PlayerId));
        Assert.Equal(Points().Select(p => p.Position), slots.Select(p => p.Position));
    }

    private static MatchPlayerInput GoalkeeperOf(MatchLineupState lineup) =>
        lineup.Slots.Single(p => p.Position == Position.Goalkeeper);

    private static MatchEvent Loss(MatchEventType type, string playerId) =>
        new(30, type, "home", playerId, injuryDays: type == MatchEventType.Injury ? 3 : 0);

    private static MatchPlayerInput With(MatchPlayerInput player, int goalkeeping, int positioning)
    {
        var attributes = player.EffectiveAttributes.ToDictionary(pair => pair.Key, pair => pair.Value);
        attributes[PlayerAttribute.Goalkeeping] = goalkeeping;
        attributes[PlayerAttribute.Positioning] = positioning;
        return new MatchPlayerInput(player.PlayerId, player.Position, attributes, player.Fitness, player.Morale);
    }

    private static MatchPlayerInput Sub(string id, Position position) =>
        new(id, position, Enum.GetValues(typeof(PlayerAttribute)).Cast<PlayerAttribute>().ToDictionary(a => a, _ => 60), 80, 60);

    private static (MatchLineupState Lineup, MatchPlayerInput[] Starters) Create(IReadOnlyList<MatchPlayerInput> bench,
        IReadOnlyList<AutomaticSubstitutionRule>? rules = null, int limit = 5, Func<MatchPlayerInput, MatchPlayerInput>? tweak = null)
    {
        var attributes = Enum.GetValues(typeof(PlayerAttribute)).Cast<PlayerAttribute>().ToDictionary(a => a, _ => 60);
        var starters = Points().Select((point, index) => new MatchPlayerInput("home-" + index, point.Position, attributes, 80, 60))
            .Select(p => tweak is null ? p : tweak(p)).ToArray();
        var team = new MatchTeamInput("home", starters, bench,
            new MatchTactics("4-4-2", TacticalMentality.Balanced, PassingStyle.Short, PressingStyle.Medium, DefensiveLine.Normal, TeamWidth.Normal));
        return (new MatchLineupState(team, rules ?? Array.Empty<AutomaticSubstitutionRule>(), limit, Weights, 70), starters);
    }
}
