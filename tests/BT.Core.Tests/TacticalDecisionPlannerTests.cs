using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BT.Core.Domain;
using BT.Core.Sim;
using Xunit;

namespace BT.Core.Tests;

/// <summary>E06-06: GDD section 21 formation choice and score reactions at minutes 60 and 75.</summary>
public sealed class TacticalDecisionPlannerTests
{
    // Manager profiles by aggression (0-100). Thresholds in the planner: raise when losing >= 35,
    // lower when winning <= 65, double pressing step when losing >= 70.
    private const int Passive = 20;
    private const int Balanced = 50;
    private const int Offensive = 68;
    private const int VeryAggressive = 85;

    private static readonly FormationCatalog Catalog =
        FormationCatalog.Load(Path.Combine(AppContext.BaseDirectory, "config", "formations.json"));

    private static readonly TacticalDecisionPlanner Planner = new();

    private static MatchTactics Initial() => new("4-4-2", TacticalMentality.Balanced, PassingStyle.Mixed,
        PressingStyle.Medium, DefensiveLine.Normal, TeamWidth.Normal);

    private static MatchScore Losing => new(0, 1);
    private static MatchScore Drawing => new(1, 1);
    private static MatchScore Winning => new(1, 0);

    private static void AssertChange(TacticalChange change, int minute, TacticalMentality mentality,
        PressingStyle pressing, DefensiveLine line)
    {
        Assert.Equal(minute, change.Minute);
        Assert.Equal(mentality, change.Tactics.Mentality);
        Assert.Equal(pressing, change.Tactics.Pressing);
        Assert.Equal(line, change.Tactics.DefensiveLine);
        // Reactions never touch formation, passing or width.
        Assert.Equal("4-4-2", change.Tactics.FormationId);
        Assert.Equal(PassingStyle.Mixed, change.Tactics.Passing);
        Assert.Equal(TeamWidth.Normal, change.Tactics.Width);
        Assert.False(string.IsNullOrWhiteSpace(change.Reason));
        Assert.Contains(minute.ToString(), change.Reason, StringComparison.Ordinal);
    }

    // ---- Losing ----

    [Fact]
    public void PassiveProfileDoesNotReactWhenLosingAt60And75()
    {
        Assert.Empty(Planner.PlanReactions(Initial(), Passive, Losing, Losing, isHomeTeam: true));
    }

    [Theory]
    [InlineData(Balanced)]
    [InlineData(Offensive)]
    public void BalancedAndOffensiveProfilesRaiseMentalityAt60AndMoreAt75WhenLosing(int aggression)
    {
        var changes = Planner.PlanReactions(Initial(), aggression, Losing, Losing, isHomeTeam: true);

        Assert.Equal(2, changes.Count);
        AssertChange(changes[0], 60, TacticalMentality.Attacking, PressingStyle.High, DefensiveLine.High);
        AssertChange(changes[1], 75, TacticalMentality.Overload, PressingStyle.Gegenpressing, DefensiveLine.High);
    }

    [Fact]
    public void VeryAggressiveProfileRaisesPressingTwoStepsWhenLosing()
    {
        var changes = Planner.PlanReactions(Initial(), VeryAggressive, Losing, Losing, isHomeTeam: true);

        Assert.Equal(2, changes.Count);
        AssertChange(changes[0], 60, TacticalMentality.Attacking, PressingStyle.Gegenpressing, DefensiveLine.High);
        AssertChange(changes[1], 75, TacticalMentality.Overload, PressingStyle.Gegenpressing, DefensiveLine.High);
    }

    [Fact]
    public void Minute75ReactionIsMoreAggressiveThanMinute60()
    {
        // Same starting tactics, losing only from minute 75: mentality jumps two steps instead of one.
        var at60 = Planner.PlanReactions(Initial(), Balanced, Losing, Drawing, isHomeTeam: true);
        var at75 = Planner.PlanReactions(Initial(), Balanced, Drawing, Losing, isHomeTeam: true);

        AssertChange(Assert.Single(at60), 60, TacticalMentality.Attacking, PressingStyle.High, DefensiveLine.High);
        AssertChange(Assert.Single(at75), 75, TacticalMentality.Overload, PressingStyle.High, DefensiveLine.High);
    }

    [Fact]
    public void LosingFromDeepLineMovesLineToNormalAndClampsAtTop()
    {
        var deep = new MatchTactics("4-3-3", TacticalMentality.Overload, PassingStyle.Direct,
            PressingStyle.Gegenpressing, DefensiveLine.Deep, TeamWidth.Wide);

        var changes = Planner.PlanReactions(deep, VeryAggressive, Losing, Losing, isHomeTeam: true);

        Assert.Equal(2, changes.Count);
        Assert.Equal(TacticalMentality.Overload, changes[0].Tactics.Mentality);
        Assert.Equal(PressingStyle.Gegenpressing, changes[0].Tactics.Pressing);
        Assert.Equal(DefensiveLine.Normal, changes[0].Tactics.DefensiveLine);
        Assert.Equal(DefensiveLine.High, changes[1].Tactics.DefensiveLine);
    }

    [Fact]
    public void AwayTeamReadsScoreFromItsOwnPerspective()
    {
        // 0-1 is a win for the away side; 1-0 is a loss.
        var losingAway = Planner.PlanReactions(Initial(), Balanced, Winning, Winning, isHomeTeam: false);
        var winningAway = Planner.PlanReactions(Initial(), Balanced, Losing, Losing, isHomeTeam: false);

        Assert.Equal(TacticalMentality.Attacking, losingAway[0].Tactics.Mentality);
        Assert.Equal(TacticalMentality.Defensive, winningAway[0].Tactics.Mentality);
    }

    // ---- Drawing ----

    [Theory]
    [InlineData(0)]
    [InlineData(Passive)]
    [InlineData(Balanced)]
    [InlineData(Offensive)]
    [InlineData(VeryAggressive)]
    [InlineData(100)]
    public void NoProfileReactsWhenDrawingAt60And75(int aggression)
    {
        Assert.Empty(Planner.PlanReactions(Initial(), aggression, Drawing, Drawing, isHomeTeam: true));
        Assert.Empty(Planner.PlanReactions(Initial(), aggression, new MatchScore(0, 0), new MatchScore(2, 2), isHomeTeam: false));
    }

    // ---- Winning ----

    [Theory]
    [InlineData(Passive)]
    [InlineData(Balanced)]
    public void CautiousProfilesProtectTheLeadAt60And75(int aggression)
    {
        var changes = Planner.PlanReactions(Initial(), aggression, Winning, Winning, isHomeTeam: true);

        Assert.Equal(2, changes.Count);
        AssertChange(changes[0], 60, TacticalMentality.Defensive, PressingStyle.LowBlock, DefensiveLine.Deep);
        AssertChange(changes[1], 75, TacticalMentality.VeryDefensive, PressingStyle.LowBlock, DefensiveLine.Deep);
    }

    [Theory]
    [InlineData(Offensive)]
    [InlineData(VeryAggressive)]
    public void AggressiveProfilesKeepTheirTacticsWhenWinning(int aggression)
    {
        Assert.Empty(Planner.PlanReactions(Initial(), aggression, Winning, Winning, isHomeTeam: true));
    }

    [Fact]
    public void WinningAt60ThenLosingAt75ReactsInBothDirections()
    {
        var changes = Planner.PlanReactions(Initial(), Balanced, Winning, new MatchScore(1, 2), isHomeTeam: true);

        Assert.Equal(2, changes.Count);
        AssertChange(changes[0], 60, TacticalMentality.Defensive, PressingStyle.LowBlock, DefensiveLine.Deep);
        AssertChange(changes[1], 75, TacticalMentality.Attacking, PressingStyle.Medium, DefensiveLine.Normal);
    }

    // ---- Profile thresholds ----

    [Theory]
    [InlineData(34, 0)]
    [InlineData(35, 2)]
    public void LosingReactionStartsAtAggression35(int aggression, int expectedChanges)
    {
        Assert.Equal(expectedChanges, Planner.PlanReactions(Initial(), aggression, Losing, Losing, true).Count);
    }

    [Theory]
    [InlineData(65, 2)]
    [InlineData(66, 0)]
    public void WinningReactionStopsAboveAggression65(int aggression, int expectedChanges)
    {
        Assert.Equal(expectedChanges, Planner.PlanReactions(Initial(), aggression, Winning, Winning, true).Count);
    }

    [Theory]
    [InlineData(69, PressingStyle.High)]
    [InlineData(70, PressingStyle.Gegenpressing)]
    public void DoublePressingStepStartsAtAggression70(int aggression, PressingStyle expected)
    {
        var changes = Planner.PlanReactions(Initial(), aggression, Losing, Drawing, true);
        Assert.Equal(expected, Assert.Single(changes).Tactics.Pressing);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void RejectsAggressionOutsideRange(int aggression)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Planner.PlanReactions(Initial(), aggression, Losing, Losing, true));
    }

    // ---- Determinism and reasons ----

    [Fact]
    public void SameSituationProducesSameReactionsAndReasons()
    {
        foreach (var aggression in new[] { 0, Passive, 34, 35, Balanced, 65, 66, Offensive, 70, VeryAggressive, 100 })
        foreach (var (s60, s75) in new[] { (Losing, Losing), (Drawing, Losing), (Winning, Winning), (Winning, Losing), (Drawing, Drawing) })
        {
            var first = Planner.PlanReactions(Initial(), aggression, s60, s75, true);
            var second = new TacticalDecisionPlanner().PlanReactions(Initial(), aggression, s60, s75, true);

            Assert.Equal(first.Count, second.Count);
            for (var i = 0; i < first.Count; i++)
            {
                Assert.Equal(first[i].Minute, second[i].Minute);
                Assert.Equal(first[i].Tactics.Mentality, second[i].Tactics.Mentality);
                Assert.Equal(first[i].Tactics.Pressing, second[i].Tactics.Pressing);
                Assert.Equal(first[i].Tactics.DefensiveLine, second[i].Tactics.DefensiveLine);
                Assert.Equal(first[i].Reason, second[i].Reason);
            }
        }
    }

    [Fact]
    public void ReactionReasonsNameMinuteAndProfile()
    {
        var losing = Planner.PlanReactions(Initial(), Balanced, Losing, Losing, true);
        var winning = Planner.PlanReactions(Initial(), Balanced, Winning, Winning, true);

        Assert.All(losing.Concat(winning), change => Assert.Contains("50/100", change.Reason, StringComparison.Ordinal));
        Assert.Contains("Minuto 60", losing[0].Reason, StringComparison.Ordinal);
        Assert.Contains("Minuto 75", losing[1].Reason, StringComparison.Ordinal);
        Assert.NotEqual(losing[0].Reason, winning[0].Reason);
    }

    // ---- Formation choice ----

    private static IReadOnlyList<FormationDefinition> Unlocked(params string[] ids) => ids.Select(id => Catalog[id]).ToArray();

    [Fact]
    public void ChoosesOnlyAmongUnlockedFormations()
    {
        var unlocked = Unlocked("4-4-2", "4-3-3");
        var suitability = new Dictionary<string, double> { ["3-5-2"] = 99, ["4-4-2"] = 70, ["4-3-3"] = 60 };

        var decision = Planner.ChooseFormation(unlocked, suitability, new[] { "3-5-2" });

        Assert.Equal("4-4-2", decision.FormationId);
        Assert.Contains(decision.FormationId, unlocked.Select(f => f.Id));
    }

    [Fact]
    public void ManagerPreferenceBreaksSuitabilityTieThenIdOrdinal()
    {
        var unlocked = Unlocked("4-4-2", "4-3-3", "4-2-3-1");
        var tie = new Dictionary<string, double> { ["4-4-2"] = 70, ["4-3-3"] = 70, ["4-2-3-1"] = 70 };

        Assert.Equal("4-3-3", Planner.ChooseFormation(unlocked, tie, new[] { "4-3-3", "4-4-2" }).FormationId);
        // No preference: ordinal id order ("4-2-3-1" < "4-3-3" < "4-4-2").
        Assert.Equal("4-2-3-1", Planner.ChooseFormation(unlocked, tie, Array.Empty<string>()).FormationId);
    }

    [Fact]
    public void SameSituationGivesSameFormationRegardlessOfInputOrderAcrossMatchdays()
    {
        var suitability = new Dictionary<string, double> { ["4-4-2"] = 65, ["4-3-3"] = 65, ["3-5-2"] = 64 };
        var prefs = new[] { "4-4-2" };
        var orderA = Unlocked("4-4-2", "4-3-3", "3-5-2");
        var orderB = Unlocked("3-5-2", "4-3-3", "4-4-2");

        var reference = Planner.ChooseFormation(orderA, suitability, prefs);
        for (var matchday = 0; matchday < 38; matchday++)
        {
            var decision = new TacticalDecisionPlanner().ChooseFormation(matchday % 2 == 0 ? orderA : orderB, suitability, prefs);
            Assert.Equal(reference.FormationId, decision.FormationId);
            Assert.Equal(reference.Reason, decision.Reason);
        }
        Assert.Equal("4-4-2", reference.FormationId);
    }

    [Fact]
    public void FormationReasonNamesChoiceAndSuitability()
    {
        var decision = Planner.ChooseFormation(Unlocked("4-4-2", "4-3-3"),
            new Dictionary<string, double> { ["4-3-3"] = 72.5 }, Array.Empty<string>());

        Assert.Equal("4-3-3", decision.FormationId);
        Assert.Contains("4-3-3", decision.Reason, StringComparison.Ordinal);
        Assert.Contains("72", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsEmptyOrDuplicatedUnlockedFormations()
    {
        var suitability = new Dictionary<string, double>();
        Assert.Throws<ArgumentException>(() => Planner.ChooseFormation(Array.Empty<FormationDefinition>(), suitability, Array.Empty<string>()));
        Assert.Throws<ArgumentException>(() => Planner.ChooseFormation(Unlocked("4-4-2", "4-4-2"), suitability, Array.Empty<string>()));
    }
}
