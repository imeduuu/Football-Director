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

    private static readonly TacticalAiParams Parameters =
        ParamsConfig.Load(Path.Combine(AppContext.BaseDirectory, "config", "params.json")).TacticalAi;

    private static readonly TacticalDecisionPlanner Planner = new(Parameters);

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
        Assert.False(string.IsNullOrWhiteSpace(change.Reason.Key));
        Assert.Equal(minute, change.Reason.Variables["minute"]);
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
                var second = new TacticalDecisionPlanner(Parameters).PlanReactions(Initial(), aggression, s60, s75, true);

                Assert.Equal(first.Count, second.Count);
                for (var i = 0; i < first.Count; i++)
                {
                    Assert.Equal(first[i].Minute, second[i].Minute);
                    Assert.Equal(first[i].Tactics.Mentality, second[i].Tactics.Mentality);
                    Assert.Equal(first[i].Tactics.Pressing, second[i].Tactics.Pressing);
                    Assert.Equal(first[i].Tactics.DefensiveLine, second[i].Tactics.DefensiveLine);
                    Assert.Equal(first[i].Reason.Key, second[i].Reason.Key);
                    Assert.Equal(first[i].Reason.Variables, second[i].Reason.Variables);
                }
            }
    }

    [Fact]
    public void ReactionReasonsNameMinuteAndProfile()
    {
        var losing = Planner.PlanReactions(Initial(), Balanced, Losing, Losing, true);
        var winning = Planner.PlanReactions(Initial(), Balanced, Winning, Winning, true);

        Assert.All(losing.Concat(winning), change => Assert.Equal(50, change.Reason.Variables["aggression"]));
        Assert.Equal(60, losing[0].Reason.Variables["minute"]);
        Assert.Equal(75, losing[1].Reason.Variables["minute"]);
        Assert.Equal(TacticalDecisionPlanner.ReactionLosingKey, losing[0].Reason.Key);
        Assert.Equal(TacticalDecisionPlanner.ReactionWinningKey, winning[0].Reason.Key);
        Assert.NotEqual(losing[0].Reason.Key, winning[0].Reason.Key);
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
            var decision = new TacticalDecisionPlanner(Parameters).ChooseFormation(matchday % 2 == 0 ? orderA : orderB, suitability, prefs);
            Assert.Equal(reference.FormationId, decision.FormationId);
            Assert.Equal(reference.Reason.Key, decision.Reason.Key);
            Assert.Equal(reference.Reason.Variables, decision.Reason.Variables);
        }
        Assert.Equal("4-4-2", reference.FormationId);
    }

    [Fact]
    public void FormationReasonNamesChoiceAndSuitability()
    {
        var decision = Planner.ChooseFormation(Unlocked("4-4-2", "4-3-3"),
            new Dictionary<string, double> { ["4-3-3"] = 72.5 }, Array.Empty<string>());

        Assert.Equal("4-3-3", decision.FormationId);
        Assert.Equal("4-3-3", decision.Reason.Variables["formation"]);
        Assert.Equal(72.5, decision.Reason.Variables["suitability"]);
    }

    [Fact]
    public void RejectsEmptyOrDuplicatedUnlockedFormations()
    {
        var suitability = new Dictionary<string, double>();
        Assert.Throws<ArgumentException>(() => Planner.ChooseFormation(Array.Empty<FormationDefinition>(), suitability, Array.Empty<string>()));
        Assert.Throws<ArgumentException>(() => Planner.ChooseFormation(Unlocked("4-4-2", "4-4-2"), suitability, Array.Empty<string>()));
    }

    // ---- E06-06 follow-up: tie-break reasons, duplicated preferences, configurable parameters ----

    [Fact]
    public void FormationReasonMentionsTieBreakOnlyWhenThereWasATie()
    {
        var unlocked = Unlocked("4-4-2", "4-3-3", "4-2-3-1");

        var clear = Planner.ChooseFormation(unlocked,
            new Dictionary<string, double> { ["4-4-2"] = 70, ["4-3-3"] = 69.5, ["4-2-3-1"] = 60 }, new[] { "4-3-3" });
        Assert.Equal("4-4-2", clear.FormationId);
        Assert.Equal(TacticalDecisionPlanner.FormationBestSuitabilityKey, clear.Reason.Key);

        var tie = new Dictionary<string, double> { ["4-4-2"] = 70, ["4-3-3"] = 70, ["4-2-3-1"] = 60 };
        var byPreference = Planner.ChooseFormation(unlocked, tie, new[] { "4-4-2" });
        Assert.Equal("4-4-2", byPreference.FormationId);
        Assert.Equal(TacticalDecisionPlanner.FormationTieManagerPreferenceKey, byPreference.Reason.Key);

        var byCode = Planner.ChooseFormation(unlocked, tie, Array.Empty<string>());
        Assert.Equal("4-3-3", byCode.FormationId);
        Assert.Equal(TacticalDecisionPlanner.FormationTieFormationCodeKey, byCode.Reason.Key);

        // A preference for a formation outside the tie does not break it.
        var preferenceOutsideTie = Planner.ChooseFormation(unlocked, tie, new[] { "4-2-3-1" });
        Assert.Equal("4-3-3", preferenceOutsideTie.FormationId);
        Assert.Equal(TacticalDecisionPlanner.FormationTieFormationCodeKey, preferenceOutsideTie.Reason.Key);
    }

    [Fact]
    public void RejectsDuplicatedManagerPreferenceNamingTheRepeatedId()
    {
        var exception = Assert.Throws<ArgumentException>(() => Planner.ChooseFormation(Unlocked("4-4-2", "4-3-3"),
            new Dictionary<string, double>(), new[] { "4-3-3", "4-4-2", "4-3-3" }));

        Assert.Equal("managerPreferences", exception.ParamName);
        Assert.Contains("'4-3-3'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ProductionParametersCarryTheApprovedValues()
    {
        Assert.Equal(60, Parameters.FirstReactionMinute);
        Assert.Equal(75, Parameters.SecondReactionMinute);
        Assert.Equal(35, Parameters.RaiseWhenLosingMinimumAggression);
        Assert.Equal(65, Parameters.LowerWhenWinningMaximumAggression);
        Assert.Equal(70, Parameters.DoublePressingMinimumAggression);
        Assert.Equal(1, Parameters.LosingMentalityStepFirst);
        Assert.Equal(2, Parameters.LosingMentalityStepSecond);
        Assert.Equal(1, Parameters.LosingPressingStep);
        Assert.Equal(2, Parameters.LosingPressingStepAggressive);
        Assert.Equal(1, Parameters.WinningMentalityStep);
        Assert.Equal(1, Parameters.WinningPressingStep);
        Assert.Equal(0, Parameters.DefaultFormationSuitability);
    }

    [Fact]
    public void ReactionMinutesThresholdsAndDefaultSuitabilityComeFromParameters()
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "config", "params.json")))!;
        var tactical = node["tacticalAi"]!;
        tactical["firstReactionMinute"] = 55;
        tactical["secondReactionMinute"] = 80;
        tactical["raiseWhenLosingMinimumAggression"] = 10;
        tactical["defaultFormationSuitability"] = 80;
        var planner = new TacticalDecisionPlanner(ParamsConfig.LoadJson(node.ToJsonString()).TacticalAi);

        var changes = planner.PlanReactions(Initial(), Passive, Losing, Losing, true);
        Assert.Equal(new[] { 55, 80 }, changes.Select(c => c.Minute));
        Assert.Equal(55, changes[0].Reason.Variables["minute"]);

        // 4-4-2 has no suitability entry and takes the configured default (80 > 70).
        var decision = planner.ChooseFormation(Unlocked("4-4-2", "4-3-3"),
            new Dictionary<string, double> { ["4-3-3"] = 70 }, Array.Empty<string>());
        Assert.Equal("4-4-2", decision.FormationId);
        Assert.Equal(80.0, decision.Reason.Variables["suitability"]);
    }

    [Fact]
    public void RejectsMissingParameters()
    {
        Assert.Throws<ArgumentNullException>(() => new TacticalDecisionPlanner(null!));
    }

    // ---- Initial tactics (GDD 21): attackingIndex = aggression +-5 + clamp(2 x ovrDiff, +-20) ----

    private static MatchTactics Choose(int aggression, int directness, bool home, double ovrDifference) =>
        Planner.ChooseInitialTactics("4-4-2", aggression, directness, home, ovrDifference).Tactics;

    private static string Describe(MatchTactics t) =>
        $"{t.Mentality}/{t.Pressing}/{t.DefensiveLine}/{t.Passing}/{t.Width}";

    private static TacticalDecisionPlanner PlannerWith(params (string Name, double Value)[] overrides)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "config", "params.json")))!;
        foreach (var (name, value) in overrides) node["tacticalAi"]!["initialTactics"]![name] = value;
        return new TacticalDecisionPlanner(ParamsConfig.LoadJson(node.ToJsonString()).TacticalAi);
    }

    public static IEnumerable<object[]> InitialTacticsSweep()
    {
        foreach (var home in new[] { true, false })
            foreach (var directness in new[] { 0, 25, 50, 75, 100 })
                yield return new object[] { home, directness };
    }

    [Theory]
    // (aggression 20, directness 70)
    [InlineData(20, 70, true, 8.0, "Balanced/Medium/Normal/Direct/Wide")]
    [InlineData(20, 70, true, 0.0, "Defensive/LowBlock/Deep/Direct/Normal")]
    [InlineData(20, 70, false, 0.0, "Defensive/LowBlock/Deep/Direct/Normal")]
    [InlineData(20, 70, false, -8.0, "Defensive/LowBlock/Deep/Direct/Narrow")]
    // (50, 50)
    [InlineData(50, 50, true, 8.0, "Attacking/High/Normal/Mixed/Wide")]
    [InlineData(50, 50, true, 0.0, "Balanced/Medium/Normal/Mixed/Normal")]
    [InlineData(50, 50, false, 0.0, "Balanced/Medium/Normal/Mixed/Normal")]
    [InlineData(50, 50, false, -8.0, "Defensive/LowBlock/Deep/Mixed/Narrow")]
    // (68, 30)
    [InlineData(68, 30, true, 8.0, "Attacking/High/Normal/Short/Wide")]
    [InlineData(68, 30, true, 0.0, "Attacking/High/Normal/Short/Normal")]
    [InlineData(68, 30, false, 0.0, "Balanced/Medium/Normal/Short/Normal")]
    [InlineData(68, 30, false, -8.0, "Balanced/Medium/Normal/Short/Narrow")]
    // (85, 55)
    [InlineData(85, 55, true, 8.0, "Attacking/Gegenpressing/High/Mixed/Wide")]
    [InlineData(85, 55, true, 0.0, "Attacking/Gegenpressing/High/Mixed/Normal")]
    [InlineData(85, 55, false, 0.0, "Attacking/High/Normal/Mixed/Normal")]
    [InlineData(85, 55, false, -8.0, "Balanced/Medium/Normal/Direct/Narrow")]
    public void InitialTacticsMatchApprovedExampleTable(int aggression, int directness, bool home, double ovrDifference,
        string expected)
    {
        var decision = Planner.ChooseInitialTactics("4-3-3", aggression, directness, home, ovrDifference);
        Assert.Equal(expected, Describe(decision.Tactics));
        Assert.Equal("4-3-3", decision.Tactics.FormationId);
        Assert.Equal(home ? "tactics.ai.initial.home" : "tactics.ai.initial.away", decision.Reason.Key);
        Assert.Equal(aggression, Assert.IsType<int>(decision.Reason.Variables["aggression"]));
        Assert.Equal(directness, Assert.IsType<int>(decision.Reason.Variables["directness"]));
        Assert.Equal(ovrDifference, Assert.IsType<double>(decision.Reason.Variables["ovrDifference"]));
    }

    [Theory]
    [MemberData(nameof(InitialTacticsSweep))]
    public void InitialTacticsNeverUseVeryDefensiveOrOverloadMentality(bool home, int directness)
    {
        for (var aggression = 0; aggression <= 100; aggression++)
            for (var ovr = -40.0; ovr <= 40.0; ovr += 0.5)
            {
                var m = Choose(aggression, directness, home, ovr).Mentality;
                Assert.True(m is TacticalMentality.Defensive or TacticalMentality.Balanced or TacticalMentality.Attacking,
                    $"aggr {aggression} dir {directness} home {home} ovr {ovr}: {m}");
            }
    }

    [Theory]
    [MemberData(nameof(InitialTacticsSweep))]
    public void InitialTacticsNeverProduceTensionI1OrI2(bool home, int directness)
    {
        var config = ParamsConfig.Load(Path.Combine(AppContext.BaseDirectory, "config", "params.json"));
        for (var aggression = 0; aggression <= 100; aggression++)
            for (var ovr = -40.0; ovr <= 40.0; ovr += 0.5)
            {
                var t = Choose(aggression, directness, home, ovr);
                var context = $"aggr {aggression} dir {directness} home {home} ovr {ovr}: {Describe(t)}";
                Assert.False(t.Pressing == PressingStyle.Gegenpressing && t.DefensiveLine == DefensiveLine.Deep, context);
                Assert.False(t.Pressing == PressingStyle.LowBlock && t.DefensiveLine == DefensiveLine.High, context);
                Assert.True(SimulationFormulas.CalculateTacticalTension(t, config).Alerts.Count == 0, context);
            }
    }

    [Fact]
    public void InitialTacticsAreDeterministic()
    {
        var other = new TacticalDecisionPlanner(Parameters);
        foreach (var (aggression, directness, home, ovr) in new[] { (20, 70, true, 8.0), (85, 55, false, -8.3), (50, 50, true, 0.0) })
        {
            var a = Planner.ChooseInitialTactics("4-4-2", aggression, directness, home, ovr);
            foreach (var b in new[] { Planner.ChooseInitialTactics("4-4-2", aggression, directness, home, ovr),
                other.ChooseInitialTactics("4-4-2", aggression, directness, home, ovr) })
            {
                Assert.Equal(Describe(a.Tactics), Describe(b.Tactics));
                Assert.Equal(a.Reason.Key, b.Reason.Key);
                Assert.Equal(a.Reason.Variables.OrderBy(v => v.Key).ToArray(), b.Reason.Variables.OrderBy(v => v.Key).ToArray());
            }
        }
    }

    [Theory]
    // name, new value, aggression, directness, home, ovrDifference, expected under the modified params
    [InlineData("homeIndexBonus", 15.0, 20, 50, true, 0.0, "Balanced/Medium/Normal/Mixed/Normal")]
    [InlineData("awayIndexBonus", 10.0, 30, 50, false, 0.0, "Balanced/Medium/Normal/Mixed/Normal")]
    [InlineData("indexPerOvrPoint", 0.0, 50, 50, true, 8.0, "Balanced/Medium/Normal/Mixed/Wide")]
    [InlineData("indexOvrTermCap", 0.0, 50, 50, true, 8.0, "Balanced/Medium/Normal/Mixed/Wide")]
    [InlineData("mentalityDefensiveBelow", 50.0, 40, 50, true, 0.0, "Defensive/Medium/Normal/Mixed/Normal")]
    [InlineData("mentalityAttackingFrom", 80.0, 70, 50, true, 0.0, "Balanced/High/Normal/Mixed/Normal")]
    [InlineData("pressingMediumFrom", 50.0, 40, 50, true, 0.0, "Balanced/LowBlock/Deep/Mixed/Normal")]
    [InlineData("pressingHighFrom", 80.0, 70, 50, true, 0.0, "Attacking/Medium/Normal/Mixed/Normal")]
    [InlineData("pressingGegenpressingFrom", 70.0, 70, 50, true, 0.0, "Attacking/Gegenpressing/High/Mixed/Normal")]
    [InlineData("directnessPerOvrPoint", 0.0, 50, 45, true, 8.0, "Attacking/High/Normal/Mixed/Wide")]
    [InlineData("directnessOvrTermCap", 0.0, 50, 45, true, 8.0, "Attacking/High/Normal/Mixed/Wide")]
    [InlineData("passingShortFrom", 10.0, 50, 15, true, 0.0, "Balanced/Medium/Normal/Short/Normal")]
    [InlineData("passingMixedFrom", 50.0, 50, 45, true, 0.0, "Balanced/Medium/Normal/Short/Normal")]
    [InlineData("passingDirectFrom", 70.0, 50, 65, true, 0.0, "Balanced/Medium/Normal/Mixed/Normal")]
    [InlineData("passingLongFrom", 70.0, 50, 75, true, 0.0, "Balanced/Medium/Normal/Long/Normal")]
    [InlineData("widthWideFromOvrDifference", 10.0, 50, 50, true, 8.0, "Attacking/High/Normal/Mixed/Normal")]
    [InlineData("widthNarrowAtOrBelowOvrDifference", -10.0, 50, 50, false, -8.0, "Defensive/LowBlock/Deep/Mixed/Normal")]
    public void InitialTacticsThresholdsComeFromParameters(string name, double value, int aggression, int directness,
        bool home, double ovrDifference, string expected)
    {
        var baseline = Describe(Choose(aggression, directness, home, ovrDifference));
        Assert.NotEqual(expected, baseline); // The row only proves something if production values behave differently.
        var modified = PlannerWith((name, value)).ChooseInitialTactics("4-4-2", aggression, directness, home, ovrDifference);
        Assert.Equal(expected, Describe(modified.Tactics));
    }

    [Theory]
    [InlineData(-1, 50, 0.0)]
    [InlineData(101, 50, 0.0)]
    [InlineData(50, -1, 0.0)]
    [InlineData(50, 101, 0.0)]
    [InlineData(50, 50, double.NaN)]
    [InlineData(50, 50, double.PositiveInfinity)]
    [InlineData(50, 50, double.NegativeInfinity)]
    public void InitialTacticsRejectInvalidInputs(int aggression, int directness, double ovrDifference)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Planner.ChooseInitialTactics("4-4-2", aggression, directness, true, ovrDifference));
        Assert.Throws<ArgumentOutOfRangeException>(() => Planner.ChooseInitialTactics("4-4-2", aggression, directness, false, ovrDifference));
    }

    [Fact]
    public void InitialTacticsAcceptInclusiveInputBounds()
    {
        Assert.NotNull(Choose(0, 0, true, 0));
        Assert.NotNull(Choose(100, 100, false, 0));
    }

    // Home bonus +5 and ovrDifference 0 put the index at aggression + 5; away at aggression - 5.
    [Theory]
    [InlineData(30, "Balanced")]
    [InlineData(29, "Defensive")]
    [InlineData(60, "Attacking")]
    [InlineData(59, "Balanced")]
    public void InitialMentalityBoundariesAt35And65(int aggression, string expected) =>
        Assert.Equal(expected, Choose(aggression, 50, true, 0).Mentality.ToString());

    [Theory]
    [InlineData(40, "Balanced")] // away: index 35 exactly
    [InlineData(39, "Defensive")] // 34
    [InlineData(70, "Attacking")] // 65
    [InlineData(69, "Balanced")] // 64
    public void InitialMentalityBoundariesUseAwayPenalty(int aggression, string expected) =>
        Assert.Equal(expected, Choose(aggression, 50, false, 0).Mentality.ToString());

    [Theory]
    [InlineData(34.5, "Defensive")] // fractional index via the OVR term: 30 + 5 - 0.5
    [InlineData(35.0, "Balanced")]
    [InlineData(64.5, "Balanced")]
    [InlineData(65.0, "Attacking")]
    public void InitialMentalityBoundariesWithFractionalOvrTerm(double index, string expected)
    {
        var whole = (int)Math.Floor(index); // Home: whole - 5 + 5 + 2 x ovr == index, with ovr in [0, 0.5).
        Assert.Equal(expected, Choose(whole - 5, 50, true, (index - whole) / 2).Mentality.ToString());
    }

    [Theory]
    [InlineData(30, "Medium")]
    [InlineData(29, "LowBlock")]
    [InlineData(60, "High")]
    [InlineData(59, "Medium")]
    [InlineData(85, "Gegenpressing")]
    [InlineData(84, "High")]
    public void InitialPressingBoundariesAt35And65And90(int aggression, string expected) =>
        Assert.Equal(expected, Choose(aggression, 50, true, 0).Pressing.ToString());

    [Theory]
    [InlineData(34.5, "LowBlock", "Deep")]
    [InlineData(35.0, "Medium", "Normal")]
    [InlineData(64.5, "Medium", "Normal")]
    [InlineData(65.0, "High", "Normal")]
    [InlineData(89.5, "High", "Normal")]
    [InlineData(90.0, "Gegenpressing", "High")]
    public void InitialPressingAndLineBoundariesWithFractionalIndex(double index, string pressing, string line)
    {
        var whole = (int)Math.Floor(index);
        var t = Choose(whole - 5, 50, true, (index - whole) / 2);
        Assert.Equal(pressing, t.Pressing.ToString());
        Assert.Equal(line, t.DefensiveLine.ToString());
    }

    [Theory]
    [InlineData(20, "Short")]
    [InlineData(19, "VeryShort")]
    [InlineData(40, "Mixed")]
    [InlineData(39, "Short")]
    [InlineData(60, "Direct")]
    [InlineData(59, "Mixed")]
    [InlineData(80, "Long")]
    [InlineData(79, "Direct")]
    public void InitialPassingBoundariesAt20And40And60And80(int directness, string expected) =>
        Assert.Equal(expected, Choose(50, directness, true, 0).Passing.ToString());

    [Theory]
    [InlineData(20, 0.5, "VeryShort")] // 20 - 0.5 = 19.5
    [InlineData(20, -0.5, "Short")] // 20.5
    [InlineData(40, 0.5, "Short")]
    [InlineData(60, 0.5, "Mixed")]
    [InlineData(80, 0.5, "Direct")]
    [InlineData(80, -0.5, "Long")]
    public void InitialPassingBoundariesWithFractionalDirectnessIndex(int directness, double ovr, string expected) =>
        Assert.Equal(expected, Choose(50, directness, true, ovr).Passing.ToString());

    [Theory]
    [InlineData(5.0, "Wide")]
    [InlineData(4.99, "Normal")]
    [InlineData(-5.0, "Narrow")]
    [InlineData(-4.99, "Normal")]
    [InlineData(0.0, "Normal")]
    public void InitialWidthBoundariesAtPlusMinusFive(double ovr, string expected) =>
        Assert.Equal(expected, Choose(50, 50, true, ovr).Width.ToString());

    [Fact]
    public void InitialAttackingIndexOvrTermClampsAtPlusMinus20()
    {
        // Home, aggression 40: index 45 + clamp(2 x ovr, +-20). ovr +10 reaches the cap exactly (65).
        var atCap = Choose(40, 50, true, 10);
        var beyondCap = Choose(40, 50, true, 40);
        Assert.Equal((TacticalMentality.Attacking, PressingStyle.High), (atCap.Mentality, atCap.Pressing));
        // Without the clamp the index would be 125 and the pressing Gegenpressing.
        Assert.Equal((atCap.Mentality, atCap.Pressing, atCap.DefensiveLine), (beyondCap.Mentality, beyondCap.Pressing, beyondCap.DefensiveLine));

        // Away, aggression 60: index 55 + clamp(...). ovr -10 reaches -20 (35, Balanced/Medium).
        var lowCap = Choose(60, 50, false, -10);
        var belowCap = Choose(60, 50, false, -40);
        Assert.Equal((TacticalMentality.Balanced, PressingStyle.Medium), (lowCap.Mentality, lowCap.Pressing));
        // Without the clamp the index would be -25 and the team Defensive/LowBlock.
        Assert.Equal((lowCap.Mentality, lowCap.Pressing, lowCap.DefensiveLine), (belowCap.Mentality, belowCap.Pressing, belowCap.DefensiveLine));
        // Just inside the cap the term still grows: ovr +9.5 gives 64 (Medium), +10 gives 65 (High) for home aggression 40.
        Assert.Equal(PressingStyle.Medium, Choose(40, 50, true, 9.5).Pressing);
    }

    [Fact]
    public void InitialDirectnessOvrTermClampsAtPlusMinus10()
    {
        // directness 50: ovr +10 -> 40 (Mixed, cap). Unclamped ovr +30 would give 20 (Short).
        Assert.Equal(PassingStyle.Mixed, Choose(50, 50, true, 10).Passing);
        Assert.Equal(PassingStyle.Mixed, Choose(50, 50, true, 30).Passing);
        // directness 55: ovr -10 -> 65 (Direct, cap). Unclamped ovr -30 would give 85 (Long).
        Assert.Equal(PassingStyle.Direct, Choose(55, 55, true, -10).Passing);
        Assert.Equal(PassingStyle.Direct, Choose(55, 55, true, -30).Passing);
        // Inside the cap the term is linear (1 per OVR point): 49 - 10 = 39 (Short).
        Assert.Equal(PassingStyle.Short, Choose(49, 49, true, 10).Passing); // 49 - 10 = 39
    }
}
