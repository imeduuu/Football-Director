using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BT.Core;
using BT.Core.Sim;
using Xunit;

namespace BT.Core.Tests;

/// <summary>E06-04 evidence: GDD 22.1 (daily risk, Slice states) and 3.2 (difficulty multiplier).</summary>
public sealed class InjuryTests
{
    private const double Tolerance = 1e-12;

    private static readonly ParamsConfig Config =
        ParamsConfig.Load(Path.Combine(AppContext.BaseDirectory, "config", "params.json"));
    private static InjuryParams Injuries => Config.Injuries;

    private static readonly double[] BaseRisks = { 0.0, 0.0005, 0.002, 0.01, 0.05, 0.2, 0.5, 1.0 };
    private static readonly double[] Factors = { 0.0, 0.5, 1.0, 1.5, 2.0, 3.0, 5.0 };
    private static readonly int[] LesValues = { 1, 25, 50, 75, 99 };
    private static readonly double[] Difficulties = { 0.75, 1.00, 1.20 };

    // --- Risk range ---------------------------------------------------------------------------

    [Fact]
    public void ProbabilityIsInHalfOpenUnitIntervalForWholeInputGrid()
    {
        var violations = new List<string>();
        foreach (var baseRisk in BaseRisks)
            foreach (var load in Factors)
                foreach (var fatigue in Factors)
                    foreach (var contact in Factors)
                        foreach (var les in LesValues)
                            foreach (var difficulty in Difficulties)
                            {
                                var p = DailyInjuryRisk.Calculate(Injuries, baseRisk, load, fatigue, contact, les, difficulty).Probability;
                                if (!(p >= 0.0 && p < 1.0))
                                    violations.Add($"base={baseRisk} load={load} fat={fatigue} con={contact} les={les} diff={difficulty} -> {p}");
                            }

        Assert.True(violations.Count == 0,
            $"{violations.Count} combinations outside [0,1). First: {(violations.Count > 0 ? violations[0] : "")}");
    }

    [Fact]
    public void ExtremeFatigueNeverYieldsCertainInjury()
    {
        // GDD 22.1 / E06-04: risk rises with low FIT but is never 100%.
        var p = DailyInjuryRisk.Calculate(Injuries, 0.5, 2.0, 3.0, 2.0, 99, 1.20).Probability;
        Assert.True(p < 1.0, $"Probability reached {p}.");
    }

    [Fact]
    public void ZeroBaseRiskGivesZeroProbability()
    {
        Assert.Equal(0.0, DailyInjuryRisk.Calculate(Injuries, 0.0, 2.0, 3.0, 2.0, 99, 1.20).Probability);
    }

    // --- Monotonicity with fatigue (low FIT => higher fatigue multiplier) ---------------------

    [Fact]
    public void ProbabilityIncreasesStrictlyAsFatigueMultiplierRises()
    {
        double previous = -1.0;
        for (var step = 0; step <= 40; step++)
        {
            var fatigue = 1.0 + step * 0.05; // 1.00 .. 3.00
            var p = DailyInjuryRisk.Calculate(Injuries, 0.002, 1.2, fatigue, 1.1, 50, 1.0).Probability;
            Assert.True(p > previous, $"fatigue={fatigue}: {p} <= {previous}");
            previous = p;
        }
    }

    [Fact]
    public void ProbabilityIsNonDecreasingInFatigueAcrossGrid()
    {
        foreach (var baseRisk in BaseRisks)
            foreach (var les in LesValues)
                foreach (var difficulty in Difficulties)
                {
                    double previous = -1.0;
                    foreach (var fatigue in Factors) // ascending
                    {
                        var p = DailyInjuryRisk.Calculate(Injuries, baseRisk, 1.0, fatigue, 1.0, les, difficulty).Probability;
                        Assert.True(p >= previous, $"base={baseRisk} les={les} diff={difficulty} fat={fatigue}");
                        previous = p;
                    }
                }
    }

    // --- LES bounds ---------------------------------------------------------------------------

    [Fact]
    public void LesMultiplierIsNeutralAtFiftyAndBoundedToTwentyFivePercent()
    {
        double previous = 0.0;
        for (var les = 1; les <= 99; les++)
        {
            var risk = DailyInjuryRisk.Calculate(Injuries, 0.01, 1.0, 1.0, 1.0, les, 1.0);
            Assert.InRange(risk.LesMultiplier, 0.75, 1.25);
            Assert.True(risk.LesMultiplier >= previous, $"LES={les} not monotone");
            Assert.Equal(0.01 * risk.LesMultiplier, risk.Probability, Tolerance);
            previous = risk.LesMultiplier;
        }

        Assert.Equal(1.0, DailyInjuryRisk.Calculate(Injuries, 0.01, 1, 1, 1, 50, 1).LesMultiplier, Tolerance);
        Assert.Equal(0.755, DailyInjuryRisk.Calculate(Injuries, 0.01, 1, 1, 1, 1, 1).LesMultiplier, Tolerance);
        Assert.Equal(1.245, DailyInjuryRisk.Calculate(Injuries, 0.01, 1, 1, 1, 99, 1).LesMultiplier, Tolerance);
    }

    [Fact]
    public void LesCannotMoveRiskBeyondBoundsRelativeToNeutral()
    {
        var neutral = DailyInjuryRisk.Calculate(Injuries, 0.004, 1.3, 1.4, 1.2, 50, 1.0).Probability;
        var low = DailyInjuryRisk.Calculate(Injuries, 0.004, 1.3, 1.4, 1.2, 1, 1.0).Probability;
        var high = DailyInjuryRisk.Calculate(Injuries, 0.004, 1.3, 1.4, 1.2, 99, 1.0).Probability;
        Assert.InRange(low / neutral, 0.75, 1.0);
        Assert.InRange(high / neutral, 1.0, 1.25);
    }

    // --- Difficulty multiplier (GDD 3.2: 0.75x / 1.00x / 1.20x) -------------------------------

    [Theory]
    [InlineData(0.75, 0.0075)]
    [InlineData(1.00, 0.0100)]
    [InlineData(1.20, 0.0120)]
    public void DifficultyMultiplierScalesRiskAndIsExposed(double difficulty, double expected)
    {
        var risk = DailyInjuryRisk.Calculate(Injuries, 0.01, 1.0, 1.0, 1.0, 50, difficulty);
        Assert.Equal(expected, risk.Probability, Tolerance);
        Assert.Equal(difficulty, risk.DifficultyMultiplier);
    }

    [Fact]
    public void ProductMatchesGddFormulaForCombinedFactors()
    {
        // 0.002 × 1.5 × 1.4 × 1.2 × LES(70)=1.10 × 1.20 = 0.0066528
        var risk = DailyInjuryRisk.Calculate(Injuries, 0.002, 1.5, 1.4, 1.2, 70, 1.20);
        Assert.Equal(0.0066528, risk.Probability, Tolerance);
    }

    // --- Input validation ---------------------------------------------------------------------

    [Theory]
    [InlineData(-0.001, 1, 1, 1, 50, 1)]
    [InlineData(double.NaN, 1, 1, 1, 50, 1)]
    [InlineData(0.01, -1, 1, 1, 50, 1)]
    [InlineData(0.01, 1, double.PositiveInfinity, 1, 50, 1)]
    [InlineData(0.01, 1, 1, -0.5, 50, 1)]
    [InlineData(0.01, 1, 1, 1, 0, 1)]
    [InlineData(0.01, 1, 1, 1, 100, 1)]
    [InlineData(0.01, 1, 1, 1, 50, 0)]
    [InlineData(0.01, 1, 1, 1, 50, double.NaN)]
    public void InvalidInputsAreRejected(double baseRisk, double load, double fatigue, double contact,
        int les, double difficulty)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            DailyInjuryRisk.Calculate(Injuries, baseRisk, load, fatigue, contact, les, difficulty));
    }

    // --- Slice states: Disponible / Tocando / Lesionado --------------------------------------

    [Fact]
    public void DefaultStateIsAvailableWithZeroDays()
    {
        var state = new PlayerInjuryState(Injuries);
        Assert.Equal(PlayerAvailability.Disponible, state.Availability);
        Assert.Equal(0, state.DaysRemaining);
        var next = state.AdvanceDay();
        Assert.Equal(PlayerAvailability.Disponible, next.Availability);
        Assert.Equal(0, next.DaysRemaining);
    }

    [Theory]
    [InlineData(PlayerAvailability.Tocando)]
    [InlineData(PlayerAvailability.Lesionado)]
    public void EveryInjuryReturnsToAvailableInExactlyDaysRemainingDays(PlayerAvailability availability)
    {
        for (var days = 1; days <= 30; days++)
        {
            var state = new PlayerInjuryState(Injuries, availability, days);
            var elapsed = 0;
            while (state.Availability != PlayerAvailability.Disponible)
            {
                Assert.True(elapsed < 31, $"{availability}/{days} did not recover in finite time");
                Assert.Equal(availability, state.Availability);
                Assert.Equal(days - elapsed, state.DaysRemaining);
                state = state.AdvanceDay();
                elapsed++;
            }
            Assert.Equal(days, elapsed);
            Assert.Equal(0, state.DaysRemaining);
        }
    }

    [Theory]
    [InlineData(PlayerAvailability.Disponible, 1)]
    [InlineData(PlayerAvailability.Tocando, 0)]
    [InlineData(PlayerAvailability.Lesionado, 0)]
    [InlineData(PlayerAvailability.Lesionado, 31)]
    [InlineData(PlayerAvailability.Tocando, -1)]
    public void InconsistentOrUnboundedStatesAreRejected(PlayerAvailability availability, int days)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PlayerInjuryState(Injuries, availability, days));
    }

    [Theory]
    [InlineData(1, PlayerAvailability.Tocando)]
    [InlineData(2, PlayerAvailability.Tocando)]
    [InlineData(3, PlayerAvailability.Tocando)]
    [InlineData(4, PlayerAvailability.Lesionado)]
    [InlineData(5, PlayerAvailability.Lesionado)]
    [InlineData(7, PlayerAvailability.Lesionado)]
    public void MatchInjuryMapsToTocandoOrLesionadoByDays(int days, PlayerAvailability expected)
    {
        var injury = new MatchEvent(30, MatchEventType.Injury, "home", "home-5", injuryDays: days);
        var state = SliceIncidentResolver.StateFor(injury, Injuries);
        Assert.Equal(expected, state.Availability);
        Assert.Equal(days, state.DaysRemaining);
    }

    [Fact]
    public void StateForRejectsNonInjuryEvents()
    {
        Assert.Throws<ArgumentException>(() =>
            SliceIncidentResolver.StateFor(new MatchEvent(30, MatchEventType.Corner, "home"), Injuries));
        Assert.Throws<ArgumentNullException>(() => SliceIncidentResolver.StateFor(null!, Injuries));
    }

    // --- Configurable daily cap, history multiplier, recovery limit and threshold (E06-04) ----------

    private static InjuryParams With(Action<System.Text.Json.Nodes.JsonNode> change)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "config", "params.json")))!;
        change(node["injuries"]!);
        return ParamsConfig.LoadJson(node.ToJsonString()).Injuries;
    }

    [Fact]
    public void ProductionParamsCarryTheApprovedInjuryValues()
    {
        var p = Injuries;
        Assert.Equal(0.20, p.MaxDailyProbability);
        Assert.Equal(0.005, p.LesSlopePerPoint);
        Assert.Equal(50, p.LesNeutral);
        Assert.Equal(0.75, p.LesMultiplierMinimum);
        Assert.Equal(1.25, p.LesMultiplierMaximum);
        Assert.Equal(0.75, p.AmateurDifficultyMultiplier);
        Assert.Equal(1.00, p.ProfessionalDifficultyMultiplier);
        Assert.Equal(1.20, p.EliteRealisticDifficultyMultiplier);
        Assert.Equal(30, p.MaximumRecoveryDays);
        Assert.Equal(3, p.TouchingMaximumDays);
        Assert.Equal(0.004, p.MatchBaseProbability);
        Assert.Equal(0.0007, p.MatchFitnessRiskPerPoint);
        Assert.Equal(0.00012, p.MatchContactRiskPerPoint);
        Assert.Equal(0.006, p.MatchPressureRisk);
        Assert.Equal(0.000025, p.MatchStaminaRiskReductionPerPoint);
        Assert.Equal(0.001, p.MatchMinimumProbability);
        Assert.Equal(0.035, p.MatchMaximumProbability);
        Assert.Equal(65, p.MatchHighContactThreshold);
        Assert.Equal(7, p.MatchMaximumDaysHighContact);
        Assert.Equal(4, p.MatchMaximumDaysLowContact);
    }

    [Fact]
    public void ExtremeInputsAreCappedExactlyAtTheConfiguredMaximum()
    {
        var risk = DailyInjuryRisk.Calculate(Injuries, 1.0, 5.0, 5.0, 5.0, 99, 1.20);
        Assert.Equal(Injuries.MaxDailyProbability, risk.Probability);

        var tighter = With(i => i["maxDailyProbability"] = 0.05);
        Assert.Equal(0.05, DailyInjuryRisk.Calculate(tighter, 1.0, 5.0, 5.0, 5.0, 99, 1.20).Probability);
        // Below the cap the value is untouched.
        Assert.Equal(0.0075, DailyInjuryRisk.Calculate(tighter, 0.01, 1, 1, 1, 50, 0.75).Probability, Tolerance);
    }

    [Fact]
    public void HistoryMultiplierIsNeutralByDefaultAndScalesRiskBelowTheCap()
    {
        var neutral = DailyInjuryRisk.Calculate(Injuries, 0.01, 1.0, 1.0, 1.0, 50, 1.0);
        var explicitNeutral = DailyInjuryRisk.Calculate(Injuries, 0.01, 1.0, 1.0, 1.0, 50, 1.0, 1.0);
        var doubled = DailyInjuryRisk.Calculate(Injuries, 0.01, 1.0, 1.0, 1.0, 50, 1.0, 2.0);
        Assert.Equal(neutral.Probability, explicitNeutral.Probability);
        Assert.Equal(1.0, neutral.HistoryMultiplier);
        Assert.Equal(2.0, doubled.HistoryMultiplier);
        Assert.Equal(2 * neutral.Probability, doubled.Probability, Tolerance);
        Assert.Equal(Injuries.MaxDailyProbability,
            DailyInjuryRisk.Calculate(Injuries, 0.15, 1.0, 1.0, 1.0, 50, 1.0, 2.0).Probability);
        Assert.Equal(0.0, DailyInjuryRisk.Calculate(Injuries, 0.01, 1.0, 1.0, 1.0, 50, 1.0, 0.0).Probability);
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void InvalidHistoryMultiplierIsRejected(double history)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            DailyInjuryRisk.Calculate(Injuries, 0.01, 1, 1, 1, 50, 1, history));
    }

    [Fact]
    public void LesBoundsAndDifficultyComeFromParameters()
    {
        var wide = With(i => { i["lesMultiplierMinimum"] = 0.5; i["lesMultiplierMaximum"] = 2.0; i["lesSlopePerPoint"] = 0.05; });
        Assert.Equal(2.0, DailyInjuryRisk.Calculate(wide, 0.01, 1, 1, 1, 99, 1).LesMultiplier, Tolerance);
        Assert.Equal(0.5, DailyInjuryRisk.Calculate(wide, 0.01, 1, 1, 1, 1, 1).LesMultiplier, Tolerance);
        Assert.Equal(1.5, DailyInjuryRisk.Calculate(wide, 0.01, 1, 1, 1, 60, 1).LesMultiplier, Tolerance);
        Assert.Equal(0.0075, DailyInjuryRisk.Calculate(Injuries, 0.01, 1, 1, 1, 50,
            Injuries.AmateurDifficultyMultiplier).Probability, Tolerance);
        Assert.Equal(0.0120, DailyInjuryRisk.Calculate(Injuries, 0.01, 1, 1, 1, 50,
            Injuries.EliteRealisticDifficultyMultiplier).Probability, Tolerance);
    }

    [Fact]
    public void RecoveryDayLimitIsConfigurableAndKeptWhenAdvancing()
    {
        var short10 = With(i => { i["maximumRecoveryDays"] = 10; i["matchInjury"]!["maximumDaysHighContact"] = 7; });
        _ = new PlayerInjuryState(short10, PlayerAvailability.Lesionado, 10);
        Assert.Throws<ArgumentOutOfRangeException>(() => new PlayerInjuryState(short10, PlayerAvailability.Lesionado, 11));
        var advanced = new PlayerInjuryState(short10, PlayerAvailability.Lesionado, 10).AdvanceDay();
        Assert.Equal(9, advanced.DaysRemaining);
        var long45 = With(i => i["maximumRecoveryDays"] = 45);
        _ = new PlayerInjuryState(long45, PlayerAvailability.Lesionado, 45);
        Assert.Throws<ArgumentNullException>(() => new PlayerInjuryState(null!));
    }

    [Theory]
    [InlineData(1, 5, PlayerAvailability.Tocando)]
    [InlineData(5, 5, PlayerAvailability.Tocando)]
    [InlineData(6, 5, PlayerAvailability.Lesionado)]
    [InlineData(1, 0, PlayerAvailability.Lesionado)]
    public void TouchingThresholdIsOneParameterSharedByStateForAndAvailabilityFor(int days, int threshold,
        PlayerAvailability expected)
    {
        var p = With(i => i["touchingMaximumDays"] = threshold);
        var injury = new MatchEvent(30, MatchEventType.Injury, "home", "home-5", injuryDays: days);
        Assert.Equal(expected, SliceIncidentResolver.AvailabilityFor(days, p));
        Assert.Equal(expected, SliceIncidentResolver.StateFor(injury, p).Availability);
    }

    // --- FIT -> fatigue multiplier (GDD 22.1 clarification) --------------------------------------

    [Theory]
    [InlineData(100, 1.00)]
    [InlineData(90, 1.00)]
    [InlineData(80, 1.00)]
    [InlineData(55, 1.50)]
    [InlineData(30, 2.00)]
    [InlineData(0, 2.60)]
    public void FatigueMultiplierMatchesApprovedValues(double fit, double expected)
    {
        Assert.Equal(expected, DailyInjuryRisk.FatigueMultiplier(Injuries, fit), Tolerance);
    }

    [Fact]
    public void FatigueMultiplierIsMonotoneInFit()
    {
        var previous = double.PositiveInfinity;
        for (var fit = 0; fit <= 100; fit++)
        {
            var m = DailyInjuryRisk.FatigueMultiplier(Injuries, fit);
            Assert.True(m <= previous, $"FIT={fit}");
            if (fit < 80 && fit > 0) Assert.True(m < DailyInjuryRisk.FatigueMultiplier(Injuries, fit - 1), $"FIT={fit} not strict");
            previous = m;
        }
    }

    [Fact]
    public void CombinedDailyRiskNeverReachesCertaintyAndGrowsAsFitFalls()
    {
        foreach (var baseRisk in BaseRisks)
            foreach (var difficulty in Difficulties)
            {
                var previous = double.PositiveInfinity;
                for (var fit = 100; fit >= 0; fit--)
                {
                    var fatigue = DailyInjuryRisk.FatigueMultiplier(Injuries, fit);
                    var p = DailyInjuryRisk.Calculate(Injuries, baseRisk, 5.0, fatigue, 5.0, 99, difficulty, 5.0).Probability;
                    Assert.True(p < 1.0 && p <= Injuries.MaxDailyProbability);
                    if (fit < 100) Assert.True(p >= previous, $"base={baseRisk} diff={difficulty} FIT={fit}");
                    previous = p;
                }
            }
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(100.1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void FatigueMultiplierRejectsInvalidFit(double fit)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DailyInjuryRisk.FatigueMultiplier(Injuries, fit));
        Assert.Throws<ArgumentNullException>(() => DailyInjuryRisk.FatigueMultiplier(null!, 50));
    }

    // --- Gap-filling tests (E06-04 review) ---------------------------------------------------------

    [Theory]
    [InlineData(1, PlayerAvailability.Tocando)]
    [InlineData(3, PlayerAvailability.Tocando)]
    [InlineData(4, PlayerAvailability.Lesionado)]
    [InlineData(30, PlayerAvailability.Lesionado)]
    public void AvailabilityForHonoursProductionThresholdAtTheBorder(int days, PlayerAvailability expected)
    {
        Assert.Equal(expected, SliceIncidentResolver.AvailabilityFor(days, Injuries));
        Assert.Throws<ArgumentNullException>(() => SliceIncidentResolver.AvailabilityFor(1, null!));
    }

    [Theory]
    [InlineData(1e-9)]
    [InlineData(1e6)]
    [InlineData(1e300)]
    public void ExtremeHistoryMultiplierIsCappedAndNeverCertain(double history)
    {
        var p = DailyInjuryRisk.Calculate(Injuries, 0.01, 1.0, 1.0, 1.0, 50, 1.0, history).Probability;
        Assert.True(p < 1.0 && p <= Injuries.MaxDailyProbability);
        if (history >= 1e6) Assert.Equal(Injuries.MaxDailyProbability, p);
        else Assert.Equal(0.01 * history, p, Tolerance);
    }

    [Theory]
    [InlineData(1e300, 1e300, 0.0, 1.0)]
    [InlineData(1e300, 1e300, 1.0, 0.0)]
    [InlineData(1e300, 0.0, 1e300, 1.0)]
    public void OverflowTimesZeroIsCappedInsteadOfNaN(double load, double fatigue, double contact, double history)
    {
        var p = DailyInjuryRisk.Calculate(Injuries, 1e300, load, fatigue, contact, 50, 1.0, history).Probability;
        Assert.False(double.IsNaN(p));
        Assert.Equal(Injuries.MaxDailyProbability, p);
    }

    [Fact]
    public void OverflowingProductIsCappedAtConfiguredMaximum()
    {
        // Finite but huge factors whose product overflows to +Infinity must not escape the cap.
        var p = DailyInjuryRisk.Calculate(Injuries, 1e300, 1e300, 1e300, 1e300, 99, 1.2, 1e300).Probability;
        Assert.Equal(Injuries.MaxDailyProbability, p);
    }

    [Theory]
    [InlineData(55, 1.50)]
    [InlineData(30, 2.00)]
    [InlineData(80, 1.00)]
    public void GddFitnessExamplesFeedTheDailyRiskFormula(double fit, double gddFatigueMultiplier)
    {
        // risk = 0.002 x load 1.5 x fatigue(FIT) x contact 1.2 x LES(70)=1.10 x difficulty 1.20
        var fatigue = DailyInjuryRisk.FatigueMultiplier(Injuries, fit);
        Assert.Equal(gddFatigueMultiplier, fatigue, Tolerance);
        var expected = 0.002 * 1.5 * gddFatigueMultiplier * 1.2 * 1.10 * 1.20;
        Assert.Equal(expected, DailyInjuryRisk.Calculate(Injuries, 0.002, 1.5, fatigue, 1.2, 70, 1.20).Probability, Tolerance);
    }

    [Theory]
    [InlineData(45, 10)]
    [InlineData(1, 0)]
    [InlineData(60, 60)]
    [InlineData(7, 3)]
    public void EveryValidStateRecoversWithNonDefaultParameters(int maximumRecoveryDays, int touching)
    {
        var p = With(i =>
        {
            i["maximumRecoveryDays"] = maximumRecoveryDays; i["touchingMaximumDays"] = touching;
            i["matchInjury"]!["maximumDaysHighContact"] = 1; i["matchInjury"]!["maximumDaysLowContact"] = 1;
        });
        foreach (var availability in new[] { PlayerAvailability.Tocando, PlayerAvailability.Lesionado })
            for (var days = 1; days <= maximumRecoveryDays; days++)
            {
                var state = new PlayerInjuryState(p, availability, days);
                var steps = 0;
                while (state.Availability != PlayerAvailability.Disponible)
                {
                    state = state.AdvanceDay();
                    Assert.True(++steps <= maximumRecoveryDays, $"{availability}/{days} stuck");
                }
                Assert.Equal(days, steps);
                Assert.Equal(0, state.DaysRemaining);
                Assert.Equal(PlayerAvailability.Disponible, state.AdvanceDay().Availability);
            }
        Assert.Throws<ArgumentOutOfRangeException>(() => new PlayerInjuryState(p, PlayerAvailability.Lesionado, maximumRecoveryDays + 1));
    }

    [Fact]
    public void ParamsJsonConformsToTheInjuriesSectionOfTheSchema()
    {
        // No JSON-Schema library is referenced, so the injuries subtree is checked with a minimal
        // validator (type, bounds, required, additionalProperties) against the shipped schema.
        var dir = Path.Combine(AppContext.BaseDirectory, "config");
        using var data = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "params.json")));
        using var schema = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "params.schema.json")));
        var errors = new List<string>();
        Validate(data.RootElement.GetProperty("injuries"),
            schema.RootElement.GetProperty("properties").GetProperty("injuries"), "injuries", errors);
        Assert.True(errors.Count == 0, string.Join("; ", errors));
        Assert.Contains("injuries", schema.RootElement.GetProperty("required").EnumerateArray().Select(e => e.GetString()));

        // Sanity: the validator itself rejects an out-of-range cap.
        using var bad = System.Text.Json.JsonDocument.Parse("{\"maxDailyProbability\":1}");
        var badErrors = new List<string>();
        Validate(bad.RootElement.GetProperty("maxDailyProbability"),
            schema.RootElement.GetProperty("properties").GetProperty("injuries").GetProperty("properties").GetProperty("maxDailyProbability"),
            "maxDailyProbability", badErrors);
        Assert.NotEmpty(badErrors);
    }

    private static void Validate(System.Text.Json.JsonElement value, System.Text.Json.JsonElement rule, string path, List<string> errors)
    {
        var kind = rule.TryGetProperty("type", out var t) ? t.GetString() : null;
        if (kind == "object")
        {
            if (value.ValueKind != System.Text.Json.JsonValueKind.Object) { errors.Add($"{path}: not an object"); return; }
            var props = rule.TryGetProperty("properties", out var pr) ? pr : default;
            if (rule.TryGetProperty("required", out var req))
                foreach (var name in req.EnumerateArray())
                    if (!value.TryGetProperty(name.GetString()!, out _)) errors.Add($"{path}: missing {name.GetString()}");
            foreach (var member in value.EnumerateObject())
            {
                if (props.ValueKind == System.Text.Json.JsonValueKind.Object && props.TryGetProperty(member.Name, out var child))
                    Validate(member.Value, child, $"{path}.{member.Name}", errors);
                else if (rule.TryGetProperty("additionalProperties", out var ap) && ap.ValueKind == System.Text.Json.JsonValueKind.False)
                    errors.Add($"{path}: unexpected {member.Name}");
            }
            return;
        }
        if (kind is "number" or "integer")
        {
            if (value.ValueKind != System.Text.Json.JsonValueKind.Number) { errors.Add($"{path}: not a number"); return; }
            var d = value.GetDouble();
            if (kind == "integer" && d != Math.Floor(d)) errors.Add($"{path}: not an integer");
            if (rule.TryGetProperty("minimum", out var min) && d < min.GetDouble()) errors.Add($"{path}: below minimum");
            if (rule.TryGetProperty("maximum", out var max) && d > max.GetDouble()) errors.Add($"{path}: above maximum");
            if (rule.TryGetProperty("exclusiveMinimum", out var emin) && d <= emin.GetDouble()) errors.Add($"{path}: not above exclusiveMinimum");
            if (rule.TryGetProperty("exclusiveMaximum", out var emax) && d >= emax.GetDouble()) errors.Add($"{path}: not below exclusiveMaximum");
        }
    }
}
