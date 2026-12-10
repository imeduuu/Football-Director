using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using BT.Core;
using BT.Core.Domain;
using BT.Core.Sim;
using Xunit;
using PlayerAttribute = BT.Core.Domain.Attribute;

namespace BT.Core.Tests;

public sealed class SimulationFormulasTests
{
    // GDD 10.5 (V10_11) reference values: base 0.34, exponent 3.0, log cap 0.3.
    [Theory]
    [InlineData(1.0, 0.340000)]
    [InlineData(1.03, 0.360106)]
    [InlineData(1.075, 0.389256)]
    [InlineData(70.0 / 60.0, 0.440863)]
    [InlineData(60.0 / 70.0, 0.251820)]
    [InlineData(80.0 / 60.0, 0.501532)]
    [InlineData(60.0 / 80.0, 0.208710)]
    [InlineData(0.5, 0.175701)]
    [InlineData(2.0, 0.554572)]
    [InlineData(0.0, 0.0)]
    public void ShotProbabilityMatchesGddReferenceExamples(double progression, double expected)
    {
        Assert.Equal(expected, SimulationFormulas.CalculateShotProbability(progression, 0.34, 3.0, 0.3), 6);
    }

    [Fact]
    public void ShotProbabilityIsMonotonicSymmetricInOddsAndSaturatesAwayFromZeroAndOne()
    {
        const double baseProbability = 0.34, exponent = 3.0, cap = 0.3;
        var baseOdds = baseProbability / (1.0 - baseProbability);
        var minimum = baseOdds * DetMath.Exp(-exponent * cap) / (1.0 + baseOdds * DetMath.Exp(-exponent * cap));
        var maximum = baseOdds * DetMath.Exp(exponent * cap) / (1.0 + baseOdds * DetMath.Exp(exponent * cap));
        var previous = 0.0;
        for (var progression = 0.01; progression <= 20.0; progression += 0.01)
        {
            var p = SimulationFormulas.CalculateShotProbability(progression, baseProbability, exponent, cap);
            Assert.True(p >= previous, $"not monotonic at {progression}");
            Assert.InRange(p, minimum - 1e-12, maximum + 1e-12);
            var mirrored = SimulationFormulas.CalculateShotProbability(1.0 / progression, baseProbability, exponent, cap);
            Assert.Equal(baseOdds * baseOdds, p / (1.0 - p) * (mirrored / (1.0 - mirrored)), 9);
            previous = p;
        }
        Assert.True(minimum > 0.17 && maximum < 0.56);
    }

    [Fact]
    public void ShotProbabilityRejectsInvalidArguments()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SimulationFormulas.CalculateShotProbability(-0.1, 0.34, 3.0, 0.3));
        Assert.Throws<ArgumentOutOfRangeException>(() => SimulationFormulas.CalculateShotProbability(1.0, 0.0, 3.0, 0.3));
        Assert.Throws<ArgumentOutOfRangeException>(() => SimulationFormulas.CalculateShotProbability(1.0, 1.0, 3.0, 0.3));
        Assert.Throws<ArgumentOutOfRangeException>(() => SimulationFormulas.CalculateShotProbability(1.0, 0.34, double.NaN, 0.3));
        Assert.Throws<ArgumentOutOfRangeException>(() => SimulationFormulas.CalculateShotProbability(1.0, 0.34, 3.0, 0.0));
    }

    [Fact]
    public void ClampAlwaysStaysWithinBoundsAndPreservesInteriorValues()
    {
        for (var i = -200; i <= 200; i++)
        {
            var value = i / 4.0;
            var clamped = SimulationFormulas.Clamp(value, -10.0, 10.0);
            Assert.InRange(clamped, -10.0, 10.0);
            Assert.Equal(value < -10.0 ? -10.0 : value > 10.0 ? 10.0 : value, clamped);
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => SimulationFormulas.Clamp(1.0, 2.0, 0.0));
    }

    [Fact]
    public void LinearInterpolationIsBoundedByAdjacentNodeValuesAndHitsNodes()
    {
        var ageFactors = new (double X, double Y)[]
        {
            (16, 1.00), (18, 1.10), (21, 1.10), (24, 1.05), (27, 1.00),
            (29, 0.85), (31, 0.62), (33, 0.38), (35, 0.20), (38, 0.10)
        };
        foreach (var node in ageFactors)
            Assert.Equal(node.Y, SimulationFormulas.LinearInterpolate(ageFactors, node.X));
        Assert.Equal(1.0, SimulationFormulas.LinearInterpolate(ageFactors, 15.0));
        Assert.Equal(0.10, SimulationFormulas.LinearInterpolate(ageFactors, 40.0));

        for (var age = 16.0; age <= 38.0; age += 0.125)
        {
            var result = SimulationFormulas.LinearInterpolate(ageFactors, age);
            Assert.InRange(result, 0.10, 1.10);
        }
        Assert.Throws<ArgumentException>(() => SimulationFormulas.LinearInterpolate(new[] { (1.0, 1.0), (1.0, 2.0) }, 1.0));
    }

    [Fact]
    public void ExpectedPointsStayInGddRangeAndMatchEqualReputationExamples()
    {
        var parameters = ParamsConfig.Load(Path.Combine(AppContext.BaseDirectory, "config", "params.json")).ExpectedPoints;
        Assert.Equal(1.54, SimulationFormulas.ExpectedPoints(50.0, 50.0, true, parameters), 2);
        Assert.Equal(1.20, SimulationFormulas.ExpectedPoints(50.0, 50.0, false, parameters), 2);
        for (var club = 0; club <= 100; club++)
            for (var rival = 0; rival <= 100; rival++)
                foreach (var home in new[] { false, true })
                    Assert.InRange(SimulationFormulas.ExpectedPoints(club, rival, home, parameters), 0.37, 2.37);
    }

    [Fact]
    public void ExponentialMovingAverageIsConvexAndHasIdentityEndpoints()
    {
        for (var previous = -20; previous <= 20; previous++)
            for (var observation = -20; observation <= 20; observation++)
                for (var step = 0; step <= 100; step++)
                {
                    var alpha = step / 100.0;
                    var average = SimulationFormulas.ExponentialMovingAverage(previous, observation, alpha);
                    Assert.InRange(average, Math.Min(previous, observation), Math.Max(previous, observation));
                    Assert.Equal(previous, SimulationFormulas.ExponentialMovingAverage(previous, observation, 0.0));
                    Assert.Equal(observation, SimulationFormulas.ExponentialMovingAverage(previous, observation, 1.0));
                }
        Assert.Throws<ArgumentOutOfRangeException>(() => SimulationFormulas.ExponentialMovingAverage(0, 1, 1.1));
    }

    [Fact]
    public void EffectiveAttributeAppliesFitnessToAllAndMoraleOnlyToTechnicalAndMentalAttributes()
    {
        var parameters = LoadParams();

        Assert.Equal(83.2, SimulationFormulas.CalculateEffectiveAttribute(
            80, PlayerAttribute.Passing, 95, 70, parameters), 10);
        Assert.Equal(83.2, SimulationFormulas.CalculateEffectiveAttribute(
            80, PlayerAttribute.Positioning, 95, 70, parameters), 10);
        Assert.Equal(80.0, SimulationFormulas.CalculateEffectiveAttribute(
            80, PlayerAttribute.Pace, 95, 0, parameters), 10);
        Assert.Equal(56.0, SimulationFormulas.CalculateEffectiveAttribute(
            80, PlayerAttribute.Passing, 30, 50, parameters), 10);
    }

    [Fact]
    public void EffectiveSoftFactorsAreNeutralInTheSliceAndTotalFactorIsBounded()
    {
        var parameters = LoadParams();
        Assert.Equal(1.0, parameters.EffectivePerformance.CohesionFactor);
        Assert.Equal(1.0, parameters.EffectivePerformance.RelationsFactor);
        Assert.Equal(1.0, parameters.EffectivePerformance.TacticalFamiliarityFactor);
        Assert.Equal(1.0, SimulationFormulas.CalculateEffectiveAttributeFactor(
            PlayerAttribute.Passing, 80, 50, parameters));

        var adjusted = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        adjusted["effectivePerformance"]!["moraleBaseFactor"] = 0.1;
        var lowParameters = ParamsConfig.LoadJson(adjusted.ToJsonString());
        Assert.Equal(0.60, SimulationFormulas.CalculateEffectiveAttributeFactor(
            PlayerAttribute.Passing, 0, 0, lowParameters), 10);

        adjusted["effectivePerformance"]!["moraleBaseFactor"] = 2.0;
        adjusted["effectivePerformance"]!["cohesionFactor"] = 2.0;
        adjusted["effectivePerformance"]!["softFactorMaximum"] = 1.5;
        var highParameters = ParamsConfig.LoadJson(adjusted.ToJsonString());
        Assert.Equal(1.15, SimulationFormulas.CalculateEffectiveAttributeFactor(
            PlayerAttribute.Passing, 100, 100, highParameters), 10);
    }

    [Fact]
    public void EffectiveRoleRatingAppliesRoleFamiliarityAfterWeightedAttributes()
    {
        var parameters = LoadParams();
        var roles = RoleProfiles.Load(Path.Combine(AppContext.BaseDirectory, "config", "roles.json"));
        var attributes = new Dictionary<PlayerAttribute, int>();
        foreach (PlayerAttribute attribute in Enum.GetValues(typeof(PlayerAttribute)))
            attributes.Add(attribute, 80);

        var rating = SimulationFormulas.CalculateEffectiveRoleRating(attributes,
            roles[Role.CentreBackMarker], 80, 50, 70, parameters);

        Assert.Equal(56.0, rating, 10);
        Assert.All(attributes.Values, value => Assert.Equal(80, value));
    }

    [Fact]
    public void ZoneMembershipMatchesGddExamplesAndSumsToOneAcrossThePitch()
    {
        Assert.Equal(1.0, SimulationFormulas.WDef(25));
        Assert.Equal(0.5, SimulationFormulas.WDef(35));
        Assert.Equal(0.5, SimulationFormulas.WMed(35));
        Assert.Equal(0.2, SimulationFormulas.WDef(38));
        Assert.Equal(0.8, SimulationFormulas.WMed(38));
        Assert.Equal(0.5, SimulationFormulas.WMed(70));
        Assert.Equal(0.5, SimulationFormulas.WAta(70));
        Assert.Equal(1.0, SimulationFormulas.WAta(78));

        Assert.Equal(1.0, SimulationFormulas.WIzq(25));
        Assert.Equal(0.5, SimulationFormulas.WIzq(33));
        Assert.Equal(0.5, SimulationFormulas.WCen(33));
        Assert.Equal(0.2, SimulationFormulas.WIzq(36));
        Assert.Equal(0.8, SimulationFormulas.WCen(36));
        Assert.Equal(0.5, SimulationFormulas.WCen(67));
        Assert.Equal(0.5, SimulationFormulas.WDer(67));
        Assert.Equal(1.0, SimulationFormulas.WDer(75));

        for (var coordinate = 0; coordinate <= 100; coordinate++)
        {
            var sectorWeights = new[]
            {
                SimulationFormulas.WDef(coordinate),
                SimulationFormulas.WMed(coordinate),
                SimulationFormulas.WAta(coordinate)
            };
            var laneWeights = new[]
            {
                SimulationFormulas.WIzq(coordinate),
                SimulationFormulas.WCen(coordinate),
                SimulationFormulas.WDer(coordinate)
            };
            Assert.All(sectorWeights, weight => Assert.InRange(weight, 0.0, 1.0));
            Assert.All(laneWeights, weight => Assert.InRange(weight, 0.0, 1.0));
            Assert.Equal(1.0, sectorWeights[0] + sectorWeights[1] + sectorWeights[2], 12);
            Assert.Equal(1.0, laneWeights[0] + laneWeights[1] + laneWeights[2], 12);
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => SimulationFormulas.WDef(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => SimulationFormulas.WDer(101));
    }

    [Fact]
    public void ZonalStrengthsMirrorLanesAndExcludeGoalkeepers()
    {
        var players = new[]
        {
            new ZonalStrengthContribution(Position.LeftBack, 15, 25, 80),
            new ZonalStrengthContribution(Position.Goalkeeper, 15, 25, 500)
        };

        var teamStrengths = SimulationFormulas.CalculateZonalStrengths(players);
        var mirroredStrengths = SimulationFormulas.CalculateZonalStrengths(players, mirrorLanes: true);

        Assert.Equal(80.0, teamStrengths[MatchZone.DefenceLeft]);
        Assert.Equal(0.0, teamStrengths[MatchZone.DefenceRight]);
        Assert.Equal(0.0, mirroredStrengths[MatchZone.DefenceLeft]);
        Assert.Equal(80.0, mirroredStrengths[MatchZone.DefenceRight]);
        Assert.Equal(80.0, Sum(teamStrengths.Cells), 12);
        Assert.Equal(80.0, Sum(mirroredStrengths.Cells), 12);
        Assert.Equal(80.0, Sum(SimulationFormulas.CalculateZonalStrengths(
            new[] { players[0] }).Cells), 12);
        Assert.Equal(85.0, SimulationFormulas.MirrorLaneX(15));
    }

    [Fact]
    public void ZonalStrengthsMultiplySectorAndLaneMembershipWeights()
    {
        var strengths = SimulationFormulas.CalculateZonalStrengths(new[]
        {
            new ZonalStrengthContribution(Position.CentralMidfielder, 33, 35, 100)
        });

        Assert.Equal(25.0, strengths[MatchZone.DefenceLeft]);
        Assert.Equal(25.0, strengths[MatchZone.DefenceCentre]);
        Assert.Equal(25.0, strengths[MatchZone.MidfieldLeft]);
        Assert.Equal(25.0, strengths[MatchZone.MidfieldCentre]);
        Assert.Equal(0.0, strengths[MatchZone.AttackLeft]);
        Assert.Equal(100.0, Sum(strengths.Cells), 12);
    }

    // Characterization (bit-exact) of the GDD 10.5 xG model; values recorded from the pre-externalisation code.
    [Theory]
    [InlineData(11.0, 0.0, ShotAssistType.None, 0.0, ShotSituation.Penalty, 4604029899060858061L)]
    [InlineData(20.0, 30.0, ShotAssistType.None, 0.0, ShotSituation.OpenPlay, 4596205947265514193L)]
    [InlineData(25.0, 40.0, ShotAssistType.None, 0.1, ShotSituation.OpenPlay, 4593847176863573102L)]
    [InlineData(25.0, 40.0, ShotAssistType.ThroughBall, 0.1, ShotSituation.OpenPlay, 4594408675652337623L)]
    [InlineData(25.0, 40.0, ShotAssistType.Cross, 0.1, ShotSituation.OpenPlay, 4592338237442946720L)]
    [InlineData(25.0, 40.0, ShotAssistType.Cutback, 0.1, ShotSituation.OpenPlay, 4594783008178180637L)]
    [InlineData(25.0, 40.0, ShotAssistType.LongPass, 0.1, ShotSituation.OpenPlay, 4593086902494632749L)]
    [InlineData(25.0, 40.0, ShotAssistType.Rebound, 0.1, ShotSituation.OpenPlay, 4594221509389416116L)]
    [InlineData(18.0, 35.0, ShotAssistType.None, 0.1, ShotSituation.OpenPlay, 4596352411549540364L)]
    [InlineData(18.0, 35.0, ShotAssistType.None, 0.1, ShotSituation.CounterAttack, 4596927162850260760L)]
    [InlineData(18.0, 35.0, ShotAssistType.None, 0.1, ShotSituation.SetPiece, 4595777660248819969L)]
    [InlineData(18.0, 35.0, ShotAssistType.None, 0.1, ShotSituation.Penalty, 4600856011176910860L)]
    [InlineData(22.0, 40.0, ShotAssistType.None, 0.18, ShotSituation.OpenPlay, 4594438412964851932L)]
    [InlineData(60.0, 90.0, ShotAssistType.Cross, 1.0, ShotSituation.SetPiece, 4584304132692975288L)]
    public void ExpectedGoalsIsBitExactForRecordedCases(double distance, double angle, ShotAssistType assist,
        double pressure, ShotSituation situation, long expectedBits)
    {
        var actual = ExpectedGoals(new ShotOpportunity(distance, angle, assist, pressure, situation));
        Assert.Equal(expectedBits, BitConverter.DoubleToInt64Bits(actual));
    }

    [Fact]
    public void ExpectedGoalsSaturatesPenaltyAtMaximumAndFloorsAtMinimum()
    {
        Assert.Equal(0.65, ExpectedGoals(new ShotOpportunity(11, 0, ShotAssistType.None, 0, ShotSituation.Penalty)));
        Assert.Equal(0.03, ExpectedGoals(new ShotOpportunity(60, 90, ShotAssistType.Cross, 1, ShotSituation.SetPiece)));
    }

    [Theory]
    [InlineData(PressingStyle.Gegenpressing, DefensiveLine.Deep, 4606641986844732948L, 4607385080783249080L, 4607182418800017408L, 4607182418800017408L, 1)]
    [InlineData(PressingStyle.LowBlock, DefensiveLine.High, 4607182418800017408L, 4607182418800017408L, 4606822130829827768L, 4607362562785112228L, 1)]
    [InlineData(PressingStyle.Medium, DefensiveLine.Normal, 4607182418800017408L, 4607182418800017408L, 4607182418800017408L, 4607182418800017408L, 0)]
    public void TacticalTensionIsBitExactForRecordedCases(PressingStyle pressing, DefensiveLine line,
        long pressureBits, long centralBits, long backlineBits, long throughBits, int alerts)
    {
        var tension = Tension(pressing, line);
        Assert.Equal(pressureBits, BitConverter.DoubleToInt64Bits(tension.PressureEffectivenessMultiplier));
        Assert.Equal(centralBits, BitConverter.DoubleToInt64Bits(tension.CentralProgressionMultiplier));
        Assert.Equal(backlineBits, BitConverter.DoubleToInt64Bits(tension.BacklineCoverageMultiplier));
        Assert.Equal(throughBits, BitConverter.DoubleToInt64Bits(tension.ThroughPassMultiplier));
        Assert.Equal(alerts, tension.Alerts.Count);
    }

    [Fact]
    public void TacticalTensionMatchesDocumentedMultipliers()
    {
        var i1 = Tension(PressingStyle.Gegenpressing, DefensiveLine.Deep);
        Assert.Equal(0.94, i1.PressureEffectivenessMultiplier, 12);
        Assert.Equal(1.045, i1.CentralProgressionMultiplier, 12);
        var i2 = Tension(PressingStyle.LowBlock, DefensiveLine.High);
        Assert.Equal(0.96, i2.BacklineCoverageMultiplier, 12);
        Assert.Equal(1.04, i2.ThroughPassMultiplier, 12);
        var neutral = Tension(PressingStyle.Medium, DefensiveLine.Normal);
        Assert.Equal(1.0, neutral.PressureEffectivenessMultiplier);
        Assert.Equal(1.0, neutral.ThroughPassMultiplier);
    }

    [Fact]
    public void TacticalTensionScalesEachEffectBySeverity()
    {
        // GDD 6.4: effect = magnitude at s = 1 × severity s.
        foreach (var severity in new[] { 1.0, 0.75, 0.5, 0.25, 0.0 })
        {
            var parameters = TensionParams(("i1Severity", severity), ("i2Severity", severity));
            var i1 = Tension(PressingStyle.Gegenpressing, DefensiveLine.Deep, parameters);
            Assert.Equal(1.0 - 0.08 * severity, i1.PressureEffectivenessMultiplier, 12);
            Assert.Equal(1.0 + 0.06 * severity, i1.CentralProgressionMultiplier, 12);
            Assert.Equal(1.0, i1.BacklineCoverageMultiplier);
            Assert.Equal(1.0, i1.ThroughPassMultiplier);

            var i2 = Tension(PressingStyle.LowBlock, DefensiveLine.High, parameters);
            Assert.Equal(1.0 - 0.08 * severity, i2.BacklineCoverageMultiplier, 12);
            Assert.Equal(1.0 + 0.08 * severity, i2.ThroughPassMultiplier, 12);
            Assert.Equal(1.0, i2.PressureEffectivenessMultiplier);
            Assert.Equal(1.0, i2.CentralProgressionMultiplier);
        }
    }

    [Fact]
    public void TacticalTensionUsesSliceSeveritiesFromConfig()
    {
        // Slice defaults: I1 s = 0.75 and I2 s = 0.5 (GDD 6.4 / 18.2), read from params.json.
        var tension = LoadParams().MatchSimulation.TacticalTension;
        Assert.Equal(0.75, tension.I1Severity);
        Assert.Equal(0.5, tension.I2Severity);
        var i1 = Tension(PressingStyle.Gegenpressing, DefensiveLine.Deep);
        Assert.Equal(1.0 - 0.08 * 0.75, i1.PressureEffectivenessMultiplier, 12);
        Assert.Equal(1.0 + 0.06 * 0.75, i1.CentralProgressionMultiplier, 12);
        var i2 = Tension(PressingStyle.LowBlock, DefensiveLine.High);
        Assert.Equal(1.0 - 0.08 * 0.5, i2.BacklineCoverageMultiplier, 12);
        Assert.Equal(1.0 + 0.08 * 0.5, i2.ThroughPassMultiplier, 12);
    }

    [Fact]
    public void TacticalTensionCapsCumulativeEffectAtTwelvePercentPerVariable()
    {
        // GDD 6.4: the cumulative effect on one intermediate variable never exceeds 12% relative.
        var parameters = TensionParams(("i1Severity", 1.0), ("i2Severity", 1.0),
            ("i1PressureEffectivenessPenalty", 0.5), ("i1RivalCentralProgressionBonus", 0.3),
            ("i2BacklineCoveragePenalty", 0.2), ("i2RivalThroughPassBonus", 0.9));
        Assert.Equal(0.12, parameters.MatchSimulation.TacticalTension.EffectCap);

        var i1 = Tension(PressingStyle.Gegenpressing, DefensiveLine.Deep, parameters);
        Assert.Equal(0.88, i1.PressureEffectivenessMultiplier, 12);
        Assert.Equal(1.12, i1.CentralProgressionMultiplier, 12);
        var i2 = Tension(PressingStyle.LowBlock, DefensiveLine.High, parameters);
        Assert.Equal(0.88, i2.BacklineCoverageMultiplier, 12);
        Assert.Equal(1.12, i2.ThroughPassMultiplier, 12);

        // Exactly at the cap stays unchanged; the cap itself comes from config.
        var atCap = Tension(PressingStyle.Gegenpressing, DefensiveLine.Deep,
            TensionParams(("i1Severity", 1.0), ("i1PressureEffectivenessPenalty", 0.12)));
        Assert.Equal(0.88, atCap.PressureEffectivenessMultiplier, 12);
        var tighter = Tension(PressingStyle.LowBlock, DefensiveLine.High,
            TensionParams(("effectCap", 0.05), ("i2Severity", 1.0)));
        Assert.Equal(0.95, tighter.BacklineCoverageMultiplier, 12);
        Assert.Equal(1.05, tighter.ThroughPassMultiplier, 12);
    }

    [Fact]
    public void TacticalTensionEmitsNoAlertWithoutIncompatibility()
    {
        foreach (var pressing in Enum.GetValues<PressingStyle>())
            foreach (var line in Enum.GetValues<DefensiveLine>())
            {
                var tension = Tension(pressing, line);
                var isI1 = pressing == PressingStyle.Gegenpressing && line == DefensiveLine.Deep;
                var isI2 = pressing == PressingStyle.LowBlock && line == DefensiveLine.High;
                if (isI1) Assert.Equal(new[] { TacticalTension.I1AlertKey }, tension.Alerts);
                else if (isI2) Assert.Equal(new[] { TacticalTension.I2AlertKey }, tension.Alerts);
                else
                {
                    Assert.Empty(tension.Alerts);
                    Assert.Equal(1.0, tension.PressureEffectivenessMultiplier);
                    Assert.Equal(1.0, tension.CentralProgressionMultiplier);
                    Assert.Equal(1.0, tension.BacklineCoverageMultiplier);
                    Assert.Equal(1.0, tension.ThroughPassMultiplier);
                }
            }
    }

    [Fact]
    public void TacticalTensionAlertsAreLocalizationKeysOnly()
    {
        Assert.Equal("match.tactics.tension.i1", TacticalTension.I1AlertKey);
        Assert.Equal("match.tactics.tension.i2", TacticalTension.I2AlertKey);
        Assert.Equal(new[] { "match.tactics.tension.i1" }, Tension(PressingStyle.Gegenpressing, DefensiveLine.Deep).Alerts);
        Assert.Equal(new[] { "match.tactics.tension.i2" }, Tension(PressingStyle.LowBlock, DefensiveLine.High).Alerts);
    }

    private static ParamsConfig TensionParams(params (string Name, double Value)[] overrides)
    {
        var adjusted = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        foreach (var (name, value) in overrides) adjusted["matchSimulation"]!["tacticalTension"]![name] = value;
        return ParamsConfig.LoadJson(adjusted.ToJsonString());
    }

    private static TacticalTension Tension(PressingStyle pressing, DefensiveLine line, ParamsConfig parameters) =>
        SimulationFormulas.CalculateTacticalTension(new MatchTactics("4-4-2", TacticalMentality.Balanced,
            PassingStyle.Mixed, pressing, line, TeamWidth.Normal), parameters);

    private static double ExpectedGoals(ShotOpportunity opportunity) => SimulationFormulas.CalculateExpectedGoals(opportunity, LoadParams());

    private static TacticalTension Tension(PressingStyle pressing, DefensiveLine line) =>
        SimulationFormulas.CalculateTacticalTension(new MatchTactics("4-4-2", TacticalMentality.Balanced,
            PassingStyle.Mixed, pressing, line, TeamWidth.Normal), LoadParams());

    private static double Sum(System.Collections.Generic.IReadOnlyList<double> values)
    {
        var total = 0.0;
        for (var index = 0; index < values.Count; index++) total += values[index];
        return total;
    }

    private static string ParamsPath => Path.Combine(AppContext.BaseDirectory, "config", "params.json");

    private static ParamsConfig LoadParams() => ParamsConfig.Load(ParamsPath);
}
