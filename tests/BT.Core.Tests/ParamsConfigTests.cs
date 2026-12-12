using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using BT.Core;
using BT.Core.Domain;
using BT.Core.Sim;
using Xunit;
using PlayerAttribute = BT.Core.Domain.Attribute;

namespace BT.Core.Tests;

public sealed class ParamsConfigTests
{
    private static string ParamsPath => Path.Combine(AppContext.BaseDirectory, "config", "params.json");

    [Fact]
    public void LoadsProductionParamsAndApprovedAttributeGenerationSettings()
    {
        var config = ParamsConfig.Load(ParamsPath);
        var generation = config.AttributeGeneration;

        Assert.Equal(1, generation.Minimum);
        Assert.Equal(99, generation.Maximum);
        Assert.Equal(7, generation.StandardDeviation);
        Assert.Equal(2, generation.ReferenceDivisionLevel);
        Assert.Equal(60, generation.ReferenceMean); // Provisional calibration fixture, not final balance.
        Assert.Equal(2, generation.DivisionMeanGap);
        Assert.Equal(1, generation.PositionScale);
        Assert.Equal(50.5, generation.Reputation.Neutral);
        Assert.Equal(30, generation.Reputation.Scale);
        Assert.Equal(1, generation.Reputation.MaximumShift);
        Assert.Equal(15, generation.PositionAffinities.Count);
        Assert.Equal(18, generation.Attributes.Count);
        Assert.Equal(75, config.Fitness.PreseasonTarget);
        Assert.Equal(60, config.BoardConfidence.Initial);
        Assert.Equal(6, config.ExpectedPoints.HomeAdvantage);
        Assert.Equal(40, config.ExpectedPoints.ReputationScale);
        Assert.Equal(0.37, config.ExpectedPoints.BasePoints);
        Assert.Equal(2, config.ExpectedPoints.WinPoints);
        Assert.Equal(70, config.PositionalFamiliarity.Minimum);
        Assert.Equal(100, config.PositionalFamiliarity.Primary);
        Assert.Equal(92, config.PositionalFamiliarity.SecondaryHigh);
        Assert.Equal(85, config.PositionalFamiliarity.SecondaryLow);
        Assert.Equal(80, config.EffectivePerformance.FitnessNeutral);
        Assert.Equal(0.006, config.EffectivePerformance.FitnessDeclinePerPoint);
        Assert.Equal(0.70, config.EffectivePerformance.FitnessMinimumFactor);
        Assert.Equal(0.90, config.EffectivePerformance.MoraleBaseFactor);
        Assert.Equal(0.20, config.EffectivePerformance.MoraleRangeFactor);
        Assert.Equal(0.60, config.EffectivePerformance.TotalFactorMinimum);
        Assert.Equal(1.15, config.EffectivePerformance.TotalFactorMaximum);
        Assert.Equal(1.00, config.EffectivePerformance.CohesionFactor);
        Assert.Equal(1.00, config.EffectivePerformance.RelationsFactor);
        Assert.Equal(1.00, config.EffectivePerformance.TacticalFamiliarityFactor);
        Assert.Equal(15, config.MatchSimulation.MaximumAddedTimeMinutesPerHalf);
        Assert.Equal(1.0, config.MatchSimulation.FitnessIntensity);
        Assert.Equal(1.08, config.MatchSimulation.PassingStyleMultipliers[BT.Core.Sim.PassingStyle.VeryShort]);
    }

    [Fact]
    public void AttributeFamilyMappingCoversEnumExactlyAndIsReadOnly()
    {
        Assert.Equal(Enum.GetValues(typeof(PlayerAttribute)).Cast<PlayerAttribute>().OrderBy(x => x).ToArray(),
            ParamsConfig.AttributeFamilies.Keys.OrderBy(x => x).ToArray());
        Assert.Equal(8, ParamsConfig.AttributeFamilies.Count(x => x.Value == AttributeFamily.Technical));
        Assert.Equal(6, ParamsConfig.AttributeFamilies.Count(x => x.Value == AttributeFamily.Mental));
        Assert.Equal(4, ParamsConfig.AttributeFamilies.Count(x => x.Value == AttributeFamily.Physical));
        Assert.Equal(AttributeFamily.Technical, ParamsConfig.AttributeFamilies[PlayerAttribute.Goalkeeping]);
        Assert.Throws<NotSupportedException>(() => ((System.Collections.Generic.IDictionary<PlayerAttribute, AttributeFamily>)ParamsConfig.AttributeFamilies)
            .Add((PlayerAttribute)999, AttributeFamily.Technical));
    }

    [Fact]
    public void PositionalAffinitiesCenterToZeroUsingConfiguredOvrWeights()
    {
        var config = ParamsConfig.Load(ParamsPath);
        var rolesPath = Path.Combine(AppContext.BaseDirectory, "config", "roles.json");
        var profiles = RoleProfiles.Load(rolesPath);

        foreach (var affinity in config.AttributeGeneration.PositionAffinities)
        {
            var profile = profiles[affinity.Role];
            var weightedAffinity = profile.Weights.Sum(pair => pair.Value *
                affinity.Values[(int)pair.Key]);
            var centeredSum = profile.Weights.Sum(pair => pair.Value *
                (affinity.Values[(int)pair.Key] - weightedAffinity));
            Assert.InRange(Math.Abs(centeredSum), 0, 1e-12);
        }
    }

    [Fact]
    public void LoadsProductionEmergencyGoalkeeperWeights()
    {
        var weights = ParamsConfig.Load(ParamsPath).LineupSelection.EmergencyGoalkeeper;

        Assert.Equal(0.60, weights.GoalkeepingWeight);
        Assert.Equal(0.40, weights.PositioningWeight);
        Assert.Equal(0.80, weights.RatingFactor);
    }

    [Theory]
    [InlineData(-0.1, 1.1, 0.8)]
    [InlineData(0.7, 0.4, 0.8)]
    [InlineData(0.6, 0.4, 0.0)]
    [InlineData(0.6, 0.4, 1.1)]
    public void RejectsInvalidEmergencyGoalkeeperWeights(double goalkeeping, double positioning, double ratingFactor)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        var section = node["lineupSelection"]!["emergencyGoalkeeper"]!;
        section["goalkeepingWeight"] = goalkeeping;
        section["positioningWeight"] = positioning;
        section["ratingFactor"] = ratingFactor;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }

    [Fact]
    public void LoadsProductionEmergencyGoalkeeperSaveFactor()
    {
        Assert.Equal(0.80, ParamsConfig.Load(ParamsPath).MatchSimulation.EmergencyGoalkeeperSaveFactor);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-0.1)]
    [InlineData(1.01)]
    public void RejectsInvalidEmergencyGoalkeeperSaveFactor(double factor)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["matchSimulation"]!["emergencyGoalkeeperSaveFactor"] = factor;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }

    [Fact]
    public void AcceptsTheUpperBoundAndRequiresTheEmergencyGoalkeeperSaveFactor()
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["matchSimulation"]!["emergencyGoalkeeperSaveFactor"] = 1.0;
        Assert.Equal(1.0, ParamsConfig.LoadJson(node.ToJsonString()).MatchSimulation.EmergencyGoalkeeperSaveFactor);

        var missing = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        missing["matchSimulation"]!.AsObject().Remove("emergencyGoalkeeperSaveFactor");
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(missing.ToJsonString()));
    }

    [Fact]
    public void RejectsMissingOrUnknownEmergencyGoalkeeperProperties()
    {
        var missing = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        missing["lineupSelection"]!.AsObject().Remove("emergencyGoalkeeper");
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(missing.ToJsonString()));

        var incomplete = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        incomplete["lineupSelection"]!["emergencyGoalkeeper"]!.AsObject().Remove("ratingFactor");
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(incomplete.ToJsonString()));

        var unknown = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        unknown["lineupSelection"]!["emergencyGoalkeeper"]!["unexpected"] = 1.0;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(unknown.ToJsonString()));
    }

    [Fact]
    public void RejectsDuplicateJsonPropertiesBeforeDeserialization()
    {
        var json = File.ReadAllText(ParamsPath).Replace("\"version\": \"1.6.0\",", "\"version\": \"1.6.0\",\"version\": \"duplicate\",");
        var error = Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(json));
        Assert.Contains("duplicate property", error.Message);
    }

    [Theory]
    [InlineData("standardDeviation", -1)]
    [InlineData("referenceDivisionLevel", 0)]
    [InlineData("positionScale", 2.1)]
    public void RejectsInvalidAttributeGenerationScalars(string property, double value)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["attributeGeneration"]![property] = value;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }

    [Fact]
    public void RejectsInvalidExpectedPointsConfiguration()
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["expectedPoints"]!["reputationScale"] = 0;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }

    [Fact]
    public void RejectsPositionalFamiliarityValuesOutsideConfiguredBounds()
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["positionalFamiliarity"]!["secondaryLow"] = 60;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }

    [Fact]
    public void RejectsInvalidEffectivePerformanceFactorBounds()
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["effectivePerformance"]!["totalFactorMinimum"] = 1.2;
        node["effectivePerformance"]!["totalFactorMaximum"] = 1.1;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }

    [Fact]
    public void RejectsIncompleteOrInvalidMatchSimulationParameters()
    {
        var incompleteStyles = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        incompleteStyles["matchSimulation"]!["passingStyleMultipliers"]!.AsObject().Remove("Long");
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(incompleteStyles.ToJsonString()));

        var invalidAddedTime = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        invalidAddedTime["matchSimulation"]!["maximumAddedTimeMinutesPerHalf"] = 31;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(invalidAddedTime.ToJsonString()));
    }

    [Fact]
    public void LoadsShotCreationParametersFromConfiguration()
    {
        var shot = ParamsConfig.Load(ParamsPath).MatchSimulation.ShotCreation;
        Assert.Equal(1.15, shot.LegacyThreshold);
        Assert.Equal(0.25, shot.LegacyThresholdVariability);
        Assert.Equal(0.34, shot.BaseShotProbability);
        Assert.Equal(3.0, shot.ProgressionExponent);
        Assert.Equal(0.3, shot.ProgressionLogCap);
        Assert.Equal(1.075, shot.VenueProgressionFactor);
        Assert.Equal(1.06, shot.PressingFactors[PressingStyle.High]);
        Assert.Equal(1.03, shot.MentalityFactors[TacticalMentality.Attacking]);
        Assert.Equal(1.04, shot.DefensiveLineFactors[DefensiveLine.High]);
    }

    [Theory]
    [InlineData("baseShotProbability", 1.0)]
    [InlineData("baseShotProbability", 0.0)]
    [InlineData("progressionExponent", 0.0)]
    [InlineData("progressionLogCap", 0.0)]
    [InlineData("venueProgressionFactor", 0.99)]
    [InlineData("legacyThreshold", -0.1)]
    public void RejectsInvalidShotCreationValues(string property, double value)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["matchSimulation"]!["shotCreation"]![property] = value;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }

    [Fact]
    public void RejectsMissingShotCreationOrIncompleteFactorTables()
    {
        var missing = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        missing["matchSimulation"]!.AsObject().Remove("shotCreation");
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(missing.ToJsonString()));

        var incomplete = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        incomplete["matchSimulation"]!["shotCreation"]!["mentalityFactors"]!.AsObject().Remove("Overload");
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(incomplete.ToJsonString()));

        var unknown = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        unknown["matchSimulation"]!["shotCreation"]!["pressingFactors"]!["Unknown"] = 1.0;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(unknown.ToJsonString()));

        var nonPositive = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        nonPositive["matchSimulation"]!["shotCreation"]!["defensiveLineFactors"]!["Deep"] = 0.0;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(nonPositive.ToJsonString()));
    }

    [Fact]
    public void LoadsMatchModelConstantsBitExactToFormerLiterals()
    {
        var match = ParamsConfig.Load(ParamsPath).MatchSimulation;
        static void Same(double expected, double actual) =>
            Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(actual));

        var xg = match.ExpectedGoals;
        Same(0.65, xg.Scale); Same(18.0, xg.DistanceDecayMetres); Same(0.35, xg.AngleBaseFactor);
        Same(0.65, xg.AngleCosineWeight); Same(0.55, xg.PressureWeight); Same(0.03, xg.Minimum); Same(0.65, xg.Maximum);
        Same(1.0, xg.AssistFactors[ShotAssistType.None]); Same(1.12, xg.AssistFactors[ShotAssistType.ThroughBall]);
        Same(0.82, xg.AssistFactors[ShotAssistType.Cross]); Same(1.20, xg.AssistFactors[ShotAssistType.Cutback]);
        Same(0.90, xg.AssistFactors[ShotAssistType.LongPass]); Same(1.08, xg.AssistFactors[ShotAssistType.Rebound]);
        Same(1.0, xg.SituationFactors[ShotSituation.OpenPlay]); Same(1.08, xg.SituationFactors[ShotSituation.CounterAttack]);
        Same(0.92, xg.SituationFactors[ShotSituation.SetPiece]); Same(2.0, xg.SituationFactors[ShotSituation.Penalty]);

        var shot = match.ShotResolution;
        Same(30.0, shot.DistanceBaseMetres); Same(0.22, shot.DistancePerPitchUnit); Same(8.0, shot.DistanceRandomRangeMetres);
        Same(7.0, shot.DistanceMinimumMetres); Same(55.0, shot.AngleRandomRangeDegrees); Same(0.30, shot.ClearChanceThreshold);
        Same(0.30, shot.OnTargetBase); Same(0.35, shot.OnTargetXgWeight); Same(0.002, shot.OnTargetFinishingWeight);
        Same(0.25, shot.OnTargetMinimum); Same(0.75, shot.OnTargetMaximum); Same(0.015, shot.OwnGoalProbability);

        Same(0.85, match.WidthFactors[TeamWidth.Narrow]); Same(1.0, match.WidthFactors[TeamWidth.Normal]);
        Same(1.15, match.WidthFactors[TeamWidth.Wide]);

        var tension = match.TacticalTension;
        Same(0.12, tension.EffectCap); Same(0.75, tension.I1Severity); Same(0.08, tension.I1PressureEffectivenessPenalty);
        Same(0.06, tension.I1RivalCentralProgressionBonus); Same(0.5, tension.I2Severity);
        Same(0.08, tension.I2BacklineCoveragePenalty); Same(0.08, tension.I2RivalThroughPassBonus);
    }

    [Theory]
    [InlineData("expectedGoals", "scale", 0.0)]
    [InlineData("expectedGoals", "scale", 1.1)]
    [InlineData("expectedGoals", "distanceDecayMetres", 0.0)]
    [InlineData("expectedGoals", "pressureWeight", 1.1)]
    [InlineData("expectedGoals", "minimum", 0.7)]
    [InlineData("shotResolution", "onTargetMaximum", 1.1)]
    [InlineData("shotResolution", "ownGoalProbability", -0.01)]
    [InlineData("shotResolution", "distanceBaseMetres", 60.0)]
    [InlineData("shotResolution", "angleRandomRangeDegrees", 91.0)]
    [InlineData("tacticalTension", "effectCap", 1.0)]
    [InlineData("tacticalTension", "i1Severity", 1.5)]
    public void RejectsInvalidMatchModelValues(string section, string property, double value)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["matchSimulation"]![section]![property] = value;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }

    [Theory]
    [InlineData("expectedGoals")]
    [InlineData("shotResolution")]
    [InlineData("widthFactors")]
    [InlineData("tacticalTension")]
    public void RejectsMissingMatchModelSections(string section)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["matchSimulation"]!.AsObject().Remove(section);
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }

    [Fact]
    public void RejectsIncompleteMatchModelFactorTables()
    {
        var assist = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        assist["matchSimulation"]!["expectedGoals"]!["assistFactors"]!.AsObject().Remove("Rebound");
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(assist.ToJsonString()));

        var situation = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        situation["matchSimulation"]!["expectedGoals"]!["situationFactors"]!.AsObject().Remove("Penalty");
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(situation.ToJsonString()));

        var width = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        width["matchSimulation"]!["widthFactors"]!.AsObject().Remove("Wide");
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(width.ToJsonString()));
    }

    [Theory]
    [InlineData("expectedGoals", "scale", -0.1)]
    [InlineData("expectedGoals", "distanceDecayMetres", -1.0)]
    [InlineData("expectedGoals", "angleBaseFactor", -0.01)]
    [InlineData("expectedGoals", "angleCosineWeight", -0.01)]
    [InlineData("expectedGoals", "pressureWeight", -0.01)]
    [InlineData("expectedGoals", "minimum", -0.01)]
    [InlineData("expectedGoals", "maximum", 1.01)]
    [InlineData("expectedGoals", "maximum", 0.02)]
    [InlineData("shotResolution", "distanceBaseMetres", 52.01)]
    [InlineData("shotResolution", "distancePerPitchUnit", -0.01)]
    [InlineData("shotResolution", "distanceRandomRangeMetres", -0.01)]
    [InlineData("shotResolution", "distanceRandomRangeMetres", 30.01)]
    [InlineData("shotResolution", "distanceMinimumMetres", -0.01)]
    [InlineData("shotResolution", "distanceMinimumMetres", 60.01)]
    [InlineData("shotResolution", "angleRandomRangeDegrees", -0.01)]
    [InlineData("shotResolution", "clearChanceThreshold", -0.01)]
    [InlineData("shotResolution", "clearChanceThreshold", 1.01)]
    [InlineData("shotResolution", "onTargetBase", -0.01)]
    [InlineData("shotResolution", "onTargetXgWeight", -0.01)]
    [InlineData("shotResolution", "onTargetFinishingWeight", -0.01)]
    [InlineData("shotResolution", "onTargetMinimum", -0.01)]
    [InlineData("shotResolution", "onTargetMinimum", 0.76)]
    [InlineData("shotResolution", "ownGoalProbability", 1.01)]
    [InlineData("tacticalTension", "effectCap", -0.01)]
    [InlineData("tacticalTension", "i1Severity", -0.01)]
    [InlineData("tacticalTension", "i2Severity", 1.01)]
    [InlineData("tacticalTension", "i2Severity", -0.01)]
    [InlineData("tacticalTension", "i1PressureEffectivenessPenalty", -0.01)]
    [InlineData("tacticalTension", "i1RivalCentralProgressionBonus", -0.01)]
    [InlineData("tacticalTension", "i2BacklineCoveragePenalty", -0.01)]
    [InlineData("tacticalTension", "i2RivalThroughPassBonus", -0.01)]
    public void RejectsOutOfRangeMatchModelValuesOnEachBound(string section, string property, double value)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["matchSimulation"]![section]![property] = value;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }

    [Theory]
    [InlineData("expectedGoals", "scale")]
    [InlineData("shotResolution", "distanceBaseMetres")]
    [InlineData("shotResolution", "ownGoalProbability")]
    [InlineData("tacticalTension", "i1PressureEffectivenessPenalty")]
    public void RejectsNonFiniteMatchModelValues(string section, string property)
    {
        var json = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        json["matchSimulation"]![section]![property] = 0.5;
        var text = json.ToJsonString();
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(text.Replace($"\"{property}\":0.5", $"\"{property}\":1e999")));
    }

    public static TheoryData<string, string> MatchModelPropertyNames()
    {
        var data = new TheoryData<string, string>();
        foreach (var name in new[] { "scale", "distanceDecayMetres", "angleBaseFactor", "angleCosineWeight", "pressureWeight",
            "minimum", "maximum", "assistFactors", "situationFactors" }) data.Add("expectedGoals", name);
        foreach (var name in new[] { "distanceBaseMetres", "distancePerPitchUnit", "distanceRandomRangeMetres",
            "distanceMinimumMetres", "angleRandomRangeDegrees", "clearChanceThreshold", "onTargetBase", "onTargetXgWeight",
            "onTargetFinishingWeight", "onTargetMinimum", "onTargetMaximum", "ownGoalProbability" }) data.Add("shotResolution", name);
        foreach (var name in new[] { "effectCap", "i1Severity", "i1PressureEffectivenessPenalty", "i1RivalCentralProgressionBonus",
            "i2Severity", "i2BacklineCoveragePenalty", "i2RivalThroughPassBonus" }) data.Add("tacticalTension", name);
        return data;
    }

    [Theory]
    [MemberData(nameof(MatchModelPropertyNames))]
    public void RejectsMissingMatchModelProperty(string section, string property)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["matchSimulation"]![section]!.AsObject().Remove(property);
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }

    [Theory]
    [InlineData("expectedGoals/assistFactors", "None")]
    [InlineData("expectedGoals/assistFactors", "ThroughBall")]
    [InlineData("expectedGoals/assistFactors", "Cross")]
    [InlineData("expectedGoals/assistFactors", "Cutback")]
    [InlineData("expectedGoals/assistFactors", "LongPass")]
    [InlineData("expectedGoals/assistFactors", "Rebound")]
    [InlineData("expectedGoals/situationFactors", "OpenPlay")]
    [InlineData("expectedGoals/situationFactors", "CounterAttack")]
    [InlineData("expectedGoals/situationFactors", "SetPiece")]
    [InlineData("expectedGoals/situationFactors", "Penalty")]
    [InlineData("widthFactors", "Narrow")]
    [InlineData("widthFactors", "Normal")]
    [InlineData("widthFactors", "Wide")]
    public void RejectsInvalidMatchModelTableEntries(string tablePath, string key)
    {
        foreach (var bad in new[] { "0", "-1", "1e999" })
        {
            var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
            var table = node["matchSimulation"]!;
            foreach (var part in tablePath.Split('/')) table = table[part]!;
            table[key] = 0.5;
            var text = node.ToJsonString().Replace($"\"{key}\":0.5", $"\"{key}\":{bad}");
            Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(text));
        }
    }

    [Theory]
    [InlineData("expectedGoals/assistFactors")]
    [InlineData("expectedGoals/situationFactors")]
    [InlineData("widthFactors")]
    public void RejectsUnknownMatchModelTableKeysAndNonObjectTables(string tablePath)
    {
        var unknown = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        var table = unknown["matchSimulation"]!;
        foreach (var part in tablePath.Split('/')) table = table[part]!;
        table["Bogus"] = 1.0;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(unknown.ToJsonString()));

        var replaced = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        var parent = replaced["matchSimulation"]!;
        var parts = tablePath.Split('/');
        for (var i = 0; i < parts.Length - 1; i++) parent = parent[parts[i]]!;
        parent[parts[^1]] = 1.0;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(replaced.ToJsonString()));
    }

    [Theory]
    [InlineData("expectedGoals", "scale", 1.0)]
    [InlineData("expectedGoals", "pressureWeight", 0.0)]
    [InlineData("expectedGoals", "pressureWeight", 1.0)]
    [InlineData("expectedGoals", "angleBaseFactor", 0.0)]
    [InlineData("expectedGoals", "angleCosineWeight", 0.0)]
    [InlineData("expectedGoals", "minimum", 0.0)]
    [InlineData("expectedGoals", "maximum", 1.0)]
    [InlineData("expectedGoals", "maximum", 0.03)]
    [InlineData("shotResolution", "distanceBaseMetres", 52.0)]
    [InlineData("shotResolution", "distanceRandomRangeMetres", 0.0)]
    [InlineData("shotResolution", "distancePerPitchUnit", 0.0)]
    [InlineData("shotResolution", "distanceMinimumMetres", 0.0)]
    [InlineData("shotResolution", "distanceMinimumMetres", 60.0)]
    [InlineData("shotResolution", "angleRandomRangeDegrees", 0.0)]
    [InlineData("shotResolution", "angleRandomRangeDegrees", 90.0)]
    [InlineData("shotResolution", "clearChanceThreshold", 0.0)]
    [InlineData("shotResolution", "clearChanceThreshold", 1.0)]
    [InlineData("shotResolution", "ownGoalProbability", 0.0)]
    [InlineData("shotResolution", "ownGoalProbability", 1.0)]
    [InlineData("shotResolution", "onTargetMinimum", 0.75)]
    [InlineData("shotResolution", "onTargetMaximum", 1.0)]
    [InlineData("shotResolution", "onTargetBase", 0.0)]
    [InlineData("shotResolution", "onTargetXgWeight", 0.0)]
    [InlineData("shotResolution", "onTargetFinishingWeight", 0.0)]
    [InlineData("tacticalTension", "effectCap", 0.0)]
    [InlineData("tacticalTension", "effectCap", 0.999)]
    [InlineData("tacticalTension", "i1Severity", 0.0)]
    [InlineData("tacticalTension", "i1Severity", 1.0)]
    [InlineData("tacticalTension", "i2Severity", 0.0)]
    [InlineData("tacticalTension", "i2Severity", 1.0)]
    [InlineData("tacticalTension", "i1PressureEffectivenessPenalty", 0.0)]
    [InlineData("tacticalTension", "i1RivalCentralProgressionBonus", 0.0)]
    [InlineData("tacticalTension", "i2BacklineCoveragePenalty", 0.0)]
    [InlineData("tacticalTension", "i2RivalThroughPassBonus", 0.0)]
    public void AcceptsMatchModelValuesOnValidBoundary(string section, string property, double value)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["matchSimulation"]![section]![property] = value;
        var loaded = ParamsConfig.LoadJson(node.ToJsonString());
        Assert.NotNull(loaded.MatchSimulation);
    }

    [Fact]
    public void AcceptsEqualOrderedBoundsAndMaximumDistanceBudget()
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["matchSimulation"]!["expectedGoals"]!["minimum"] = 0.5;
        node["matchSimulation"]!["expectedGoals"]!["maximum"] = 0.5;
        node["matchSimulation"]!["shotResolution"]!["onTargetMinimum"] = 0.5;
        node["matchSimulation"]!["shotResolution"]!["onTargetMaximum"] = 0.5;
        node["matchSimulation"]!["shotResolution"]!["distanceBaseMetres"] = 40.0;
        node["matchSimulation"]!["shotResolution"]!["distanceRandomRangeMetres"] = 20.0;
        var match = ParamsConfig.LoadJson(node.ToJsonString()).MatchSimulation;
        Assert.Equal(0.5, match.ExpectedGoals.Minimum);
        Assert.Equal(0.5, match.ShotResolution.OnTargetMaximum);
    }

    [Fact]
    public void RejectsIncompleteAttributeWeightMap()
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["attributeGeneration"]!["reputation"]!["attributeWeights"]!.AsObject().Remove("Passing");
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }

    [Fact]
    public void RejectsUnknownAttributeAndMissingOrDuplicatedRoles()
    {
        var unknownAttribute = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        unknownAttribute["attributeGeneration"]!["reputation"]!["attributeWeights"]!["Unknown"] = 0.5;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(unknownAttribute.ToJsonString()));

        var duplicateRole = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        duplicateRole["attributeGeneration"]!["positionAffinities"]![1]!["role"] = "Goalkeeper";
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(duplicateRole.ToJsonString()));

        var missingRole = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        missingRole["attributeGeneration"]!["positionAffinities"]!.AsArray().RemoveAt(0);
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(missingRole.ToJsonString()));
    }

    [Fact]
    public void RejectsIncompleteAffinityVectorAndInvalidAgeCurve()
    {
        var shortVector = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        shortVector["attributeGeneration"]!["positionAffinities"]![0]!["values"]!.AsArray().RemoveAt(0);
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(shortVector.ToJsonString()));

        var invalidCurve = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        invalidCurve["attributeGeneration"]!["ageCurve"]!["declineStartAge"] = 20;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(invalidCurve.ToJsonString()));
    }

    [Fact]
    public void RejectsInvalidReputationWeightsAgeAmplitudesAndAttributeCoverage()
    {
        var invalidReputation = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        invalidReputation["attributeGeneration"]!["reputation"]!["scale"] = 0;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(invalidReputation.ToJsonString()));

        var invalidWeight = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        invalidWeight["attributeGeneration"]!["reputation"]!["attributeWeights"]!["Passing"] = 1.5;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(invalidWeight.ToJsonString()));

        var invalidAmplitude = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        invalidAmplitude["attributeGeneration"]!["ageCurve"]!["growthAmplitudes"]!["technical"] = 2.1;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(invalidAmplitude.ToJsonString()));

        var invalidAttributeSet = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        invalidAttributeSet["attributeGeneration"]!["attributes"]![0] = "Unknown";
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(invalidAttributeSet.ToJsonString()));

        var invalidAffinityValue = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        invalidAffinityValue["attributeGeneration"]!["positionAffinities"]![0]!["values"]![0] = 0.25;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(invalidAffinityValue.ToJsonString()));
    }

    [Fact]
    public void RejectsNonFiniteNumbersAndDuplicateNestedKeys()
    {
        var nonFinite = File.ReadAllText(ParamsPath).Replace("\"standardDeviation\": 7", "\"standardDeviation\": 1e999");
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(nonFinite));

        var duplicateNested = File.ReadAllText(ParamsPath).Replace("\"neutral\": 50.5,", "\"neutral\": 50.5,\"neutral\": 51,");
        var error = Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(duplicateNested));
        Assert.Contains("duplicate property", error.Message);
    }

    [Fact]
    public void RejectsUnknownPropertiesAndSchemaIsValidJson()
    {
        var unknownProperty = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        unknownProperty["attributeGeneration"]!["notAParameter"] = 1;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(unknownProperty.ToJsonString()));

        using var schema = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "config", "params.schema.json")));
        Assert.Equal(JsonValueKind.Object, schema.RootElement.ValueKind);
    }

    [Fact]
    public void LoadsProductionInjuryParameters()
    {
        var injuries = ParamsConfig.Load(ParamsPath).Injuries;
        Assert.Equal(0.20, injuries.MaxDailyProbability); // Provisional, uncalibrated.
        Assert.Equal(80, injuries.FatigueThreshold);
        Assert.Equal(0.02, injuries.FatigueSlopePerPoint);
        Assert.Equal(30, injuries.MaximumRecoveryDays);
        Assert.Equal(3, injuries.TouchingMaximumDays);
        Assert.Equal(0.75, injuries.AmateurDifficultyMultiplier);
        Assert.Equal(1.00, injuries.ProfessionalDifficultyMultiplier);
        Assert.Equal(1.20, injuries.EliteRealisticDifficultyMultiplier);
        Assert.Equal(7, injuries.MatchMaximumDaysHighContact);
        Assert.Equal(4, injuries.MatchMaximumDaysLowContact);
    }

    [Theory]
    [InlineData("firstReactionMinute", "0")]
    [InlineData("firstReactionMinute", "75")]
    [InlineData("secondReactionMinute", "91")]
    [InlineData("secondReactionMinute", "60")]
    [InlineData("firstReactionMinute", "60.5")]
    [InlineData("raiseWhenLosingMinimumAggression", "-1")]
    [InlineData("lowerWhenWinningMaximumAggression", "101")]
    [InlineData("doublePressingMinimumAggression", "101")]
    [InlineData("losingMentalityStepFirst", "0")]
    [InlineData("losingMentalityStepSecond", "5")]
    [InlineData("losingPressingStep", "0")]
    [InlineData("losingPressingStepAggressive", "4")]
    [InlineData("winningMentalityStep", "0")]
    [InlineData("winningPressingStep", "4")]
    [InlineData("defaultFormationSuitability", "1e999")]
    [InlineData("defaultFormationSuitability", "\"0\"")]
    public void RejectsInvalidTacticalAiParameters(string name, string literal)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["tacticalAi"]![name] = JsonNode.Parse(literal);
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }

    [Fact]
    public void RejectsMissingTacticalAiSectionOrProperty()
    {
        var missingSection = JsonNode.Parse(File.ReadAllText(ParamsPath))!.AsObject();
        missingSection.Remove("tacticalAi");
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(missingSection.ToJsonString()));

        var missingProperty = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        missingProperty["tacticalAi"]!.AsObject().Remove("secondReactionMinute");
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(missingProperty.ToJsonString()));

        var unknownProperty = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        unknownProperty["tacticalAi"]!["notAParameter"] = 1;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(unknownProperty.ToJsonString()));
    }

    [Fact]
    public void LoadsProductionInitialTacticsParameters()
    {
        var p = ParamsConfig.Load(ParamsPath).TacticalAi.InitialTactics; // Provisional, uncalibrated.
        Assert.Equal(5, p.HomeIndexBonus);
        Assert.Equal(-5, p.AwayIndexBonus);
        Assert.Equal(2, p.IndexPerOvrPoint);
        Assert.Equal(20, p.IndexOvrTermCap);
        Assert.Equal(35, p.MentalityDefensiveBelow);
        Assert.Equal(65, p.MentalityAttackingFrom);
        Assert.Equal(35, p.PressingMediumFrom);
        Assert.Equal(65, p.PressingHighFrom);
        Assert.Equal(90, p.PressingGegenpressingFrom);
        Assert.Equal(1, p.DirectnessPerOvrPoint);
        Assert.Equal(10, p.DirectnessOvrTermCap);
        Assert.Equal(20, p.PassingShortFrom);
        Assert.Equal(40, p.PassingMixedFrom);
        Assert.Equal(60, p.PassingDirectFrom);
        Assert.Equal(80, p.PassingLongFrom);
        Assert.Equal(5, p.WidthWideFromOvrDifference);
        Assert.Equal(-5, p.WidthNarrowAtOrBelowOvrDifference);
    }

    [Theory]
    [InlineData("mentalityDefensiveBelow", "65")]
    [InlineData("mentalityDefensiveBelow", "70")]
    [InlineData("mentalityAttackingFrom", "35")]
    [InlineData("pressingMediumFrom", "65")]
    [InlineData("pressingHighFrom", "35")]
    [InlineData("pressingHighFrom", "90")]
    [InlineData("pressingGegenpressingFrom", "65")]
    [InlineData("passingShortFrom", "40")]
    [InlineData("passingMixedFrom", "20")]
    [InlineData("passingMixedFrom", "60")]
    [InlineData("passingDirectFrom", "40")]
    [InlineData("passingDirectFrom", "80")]
    [InlineData("passingLongFrom", "60")]
    [InlineData("widthNarrowAtOrBelowOvrDifference", "5")]
    [InlineData("widthWideFromOvrDifference", "-5")]
    [InlineData("indexPerOvrPoint", "-1")]
    [InlineData("indexOvrTermCap", "-1")]
    [InlineData("directnessPerOvrPoint", "-1")]
    [InlineData("directnessOvrTermCap", "-1")]
    [InlineData("homeIndexBonus", "1e999")]
    [InlineData("awayIndexBonus", "-1e999")]
    [InlineData("indexPerOvrPoint", "1e999")]
    [InlineData("widthWideFromOvrDifference", "\"5\"")]
    public void RejectsInvalidInitialTacticsParameters(string name, string literal)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["tacticalAi"]!["initialTactics"]![name] = JsonNode.Parse(literal);
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }

    [Theory]
    [InlineData("homeIndexBonus")]
    [InlineData("awayIndexBonus")]
    [InlineData("indexPerOvrPoint")]
    [InlineData("indexOvrTermCap")]
    [InlineData("mentalityDefensiveBelow")]
    [InlineData("mentalityAttackingFrom")]
    [InlineData("pressingMediumFrom")]
    [InlineData("pressingHighFrom")]
    [InlineData("pressingGegenpressingFrom")]
    [InlineData("directnessPerOvrPoint")]
    [InlineData("directnessOvrTermCap")]
    [InlineData("passingShortFrom")]
    [InlineData("passingMixedFrom")]
    [InlineData("passingDirectFrom")]
    [InlineData("passingLongFrom")]
    [InlineData("widthWideFromOvrDifference")]
    [InlineData("widthNarrowAtOrBelowOvrDifference")]
    public void RejectsMissingInitialTacticsProperty(string name)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["tacticalAi"]!["initialTactics"]!.AsObject().Remove(name);
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }

    [Fact]
    public void RejectsMissingOrNonObjectInitialTactics()
    {
        var missing = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        missing["tacticalAi"]!.AsObject().Remove("initialTactics");
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(missing.ToJsonString()));
        var notObject = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        notObject["tacticalAi"]!["initialTactics"] = 5;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(notObject.ToJsonString()));
    }

    [Theory]
    [InlineData("injuries")]
    [InlineData("injuries.difficultyMultipliers")]
    [InlineData("injuries.matchInjury")]
    [InlineData("matchSimulation")]
    [InlineData("matchSimulation.playerRating")]
    [InlineData("matchSimulation.passingStyleMultipliers")]
    [InlineData("matchSimulation.shotCreation")]
    [InlineData("matchSimulation.shotCreation.pressingFactors")]
    [InlineData("matchSimulation.shotCreation.mentalityFactors")]
    [InlineData("matchSimulation.shotCreation.defensiveLineFactors")]
    [InlineData("matchSimulation.expectedGoals")]
    [InlineData("matchSimulation.expectedGoals.assistFactors")]
    [InlineData("matchSimulation.expectedGoals.situationFactors")]
    [InlineData("matchSimulation.shotResolution")]
    [InlineData("matchSimulation.widthFactors")]
    [InlineData("matchSimulation.tacticalTension")]
    [InlineData("tacticalAi.initialTactics")]
    [InlineData("tacticalAi.clubProfiles")]
    [InlineData("worldGeneration")]
    [InlineData("worldGeneration.clubGeneration")]
    [InlineData("worldGeneration.contracts")]
    public void RejectsUnknownPropertiesInNestedParameterObjects(string path)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        var target = node;
        foreach (var segment in path.Split('.')) target = target![segment];
        target!["notAParameter"] = 1;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }

    [Theory]
    [InlineData("maxDailyProbability", "0")]
    [InlineData("maxDailyProbability", "-0.1")]
    [InlineData("maxDailyProbability", "1")]
    [InlineData("maxDailyProbability", "1.5")]
    [InlineData("maxDailyProbability", "1e999")]
    [InlineData("fatigueThreshold", "-1")]
    [InlineData("fatigueThreshold", "100.5")]
    [InlineData("fatigueThreshold", "1e999")]
    [InlineData("fatigueSlopePerPoint", "-0.02")]
    [InlineData("fatigueSlopePerPoint", "1e999")]
    [InlineData("lesSlopePerPoint", "-0.001")]
    [InlineData("lesNeutral", "0")]
    [InlineData("lesNeutral", "100")]
    [InlineData("lesNeutral", "50.5")]
    [InlineData("lesMultiplierMinimum", "0")]
    [InlineData("lesMultiplierMaximum", "0.5")]
    [InlineData("maximumRecoveryDays", "0")]
    [InlineData("touchingMaximumDays", "-1")]
    [InlineData("touchingMaximumDays", "31")]
    public void RejectsInvalidInjuryParameters(string name, string literal)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["injuries"]![name] = JsonNode.Parse(literal);
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }

    [Theory]
    [InlineData("amateur", "0")]
    [InlineData("professional", "-1")]
    [InlineData("eliteRealistic", "0")]
    public void RejectsNonPositiveDifficultyMultipliers(string name, string literal)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["injuries"]!["difficultyMultipliers"]![name] = JsonNode.Parse(literal);
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }

    [Theory]
    [InlineData("baseProbability", "-0.1")]
    [InlineData("fitnessRiskPerPoint", "-0.1")]
    [InlineData("maximumProbability", "1")]
    [InlineData("maximumProbability", "0")]
    [InlineData("minimumProbability", "0.5")]
    [InlineData("highContactThreshold", "101")]
    [InlineData("maximumDaysHighContact", "0")]
    [InlineData("maximumDaysLowContact", "31")]
    [InlineData("maximumProbability", "1.5")]
    [InlineData("maximumProbability", "-0.1")]
    [InlineData("maximumProbability", "1e999")]
    [InlineData("minimumProbability", "-0.001")]
    [InlineData("maximumDaysHighContact", "31")]
    [InlineData("maximumDaysLowContact", "0")]
    [InlineData("maximumDaysHighContact", "7.5")]
    [InlineData("highContactThreshold", "-1")]
    public void RejectsInvalidMatchInjuryParameters(string name, string literal)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["injuries"]!["matchInjury"]![name] = JsonNode.Parse(literal);
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }

    [Fact]
    public void RejectsHighContactDaysBelowLowContactDays()
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["injuries"]!["matchInjury"]!["maximumDaysHighContact"] = 3;
        node["injuries"]!["matchInjury"]!["maximumDaysLowContact"] = 4;
        var exception = Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
        Assert.Contains("injuries.matchInjury.maximumDaysHighContact", exception.Message);
    }

    [Fact]
    public void AcceptsEqualHighAndLowContactDays()
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["injuries"]!["matchInjury"]!["maximumDaysHighContact"] = 4;
        node["injuries"]!["matchInjury"]!["maximumDaysLowContact"] = 4;
        var injuries = ParamsConfig.LoadJson(node.ToJsonString()).Injuries;
        Assert.Equal(4, injuries.MatchMaximumDaysHighContact);
        Assert.Equal(4, injuries.MatchMaximumDaysLowContact);
    }

    [Theory]
    [InlineData("injuries", "maxDailyProbability", "\"0.2\"")]
    [InlineData("injuries", "lesNeutral", "\"50\"")]
    [InlineData("injuries", "maximumRecoveryDays", "true")]
    [InlineData("injuries.difficultyMultipliers", "amateur", "null")]
    [InlineData("injuries.matchInjury", "baseProbability", "\"abc\"")]
    [InlineData("injuries.matchInjury", "maximumDaysHighContact", "[7]")]
    public void NonNumericInjuryValueIsInvalidDataWithFieldPath(string path, string name, string literal)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        JsonNode section = node;
        foreach (var segment in path.Split('.')) section = section[segment]!;
        section[name] = JsonNode.Parse(literal);
        var exception = Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
        Assert.Contains(path + "." + name, exception.Message);
    }

    [Theory]
    [InlineData("fitnessIntensity", "\"0.5\"")]
    [InlineData("maximumAddedTimeMinutesPerHalf", "\"5\"")]
    public void NonNumericValueInOtherSectionIsInvalidData(string name, string literal)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["matchSimulation"]![name] = JsonNode.Parse(literal);
        var exception = Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
        Assert.Contains(name, exception.Message);
    }

    [Fact]
    public void RejectsMissingInjurySectionAndMissingKeys()
    {
        var missing = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        missing.AsObject().Remove("injuries");
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(missing.ToJsonString()));

        var incomplete = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        incomplete["injuries"]!.AsObject().Remove("touchingMaximumDays");
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(incomplete.ToJsonString()));
    }

    [Theory]
    [InlineData(5, 7, 4)]   // high-contact maximum exceeds a shorter recovery limit
    [InlineData(5, 4, 7)]   // low-contact maximum exceeds it
    public void RejectsMatchInjuryDaysBeyondConfiguredRecoveryLimit(int recoveryDays, int high, int low)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["injuries"]!["maximumRecoveryDays"] = recoveryDays;
        node["injuries"]!["touchingMaximumDays"] = 1;
        node["injuries"]!["matchInjury"]!["maximumDaysHighContact"] = high;
        node["injuries"]!["matchInjury"]!["maximumDaysLowContact"] = low;
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }

    [Fact]
    public void AcceptsMatchInjuryDaysEqualToConfiguredRecoveryLimit()
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["injuries"]!["maximumRecoveryDays"] = 7;
        node["injuries"]!["matchInjury"]!["maximumDaysHighContact"] = 7;
        var injuries = ParamsConfig.LoadJson(node.ToJsonString()).Injuries;
        Assert.Equal(7, injuries.MatchMaximumDaysHighContact);
    }

    [Fact]
    public void LoadsProductionClubTacticalProfiles()
    {
        var p = ParamsConfig.Load(ParamsPath).TacticalAi.ClubProfiles; // Provisional, uncalibrated.
        Assert.Equal(10, p.VariationRange);
        Assert.Equal(4, p.Profiles.Count);
        Assert.Equal((65, 40), (p.Profiles[SquadProfile.Favorite].Aggression, p.Profiles[SquadProfile.Favorite].Directness));
        Assert.Equal((55, 45), (p.Profiles[SquadProfile.UpperHalf].Aggression, p.Profiles[SquadProfile.UpperHalf].Directness));
        Assert.Equal((45, 55), (p.Profiles[SquadProfile.LowerHalf].Aggression, p.Profiles[SquadProfile.LowerHalf].Directness));
        Assert.Equal((40, 65), (p.Profiles[SquadProfile.RelegationCandidate].Aggression, p.Profiles[SquadProfile.RelegationCandidate].Directness));
    }

    [Fact]
    public void LoadsProductionInitialMorale() =>
        Assert.Equal(70, ParamsConfig.Load(ParamsPath).Morale.Initial);

    [Theory]
    [InlineData("variationRange", "-1")]
    [InlineData("variationRange", "51")]
    [InlineData("variationRange", "10.5")]
    [InlineData("variationRange", "\"10\"")]
    [InlineData("profiles", "5")]
    [InlineData("profiles", "[]")]
    [InlineData("profiles.0.name", "\"Unknown\"")]
    [InlineData("profiles.1.name", "\"Favorite\"")]
    [InlineData("profiles.0.name", "5")]
    [InlineData("profiles.0.aggression", "-1")]
    [InlineData("profiles.0.aggression", "101")]
    [InlineData("profiles.0.aggression", "50.5")]
    [InlineData("profiles.3.directness", "101")]
    public void RejectsInvalidClubTacticalProfiles(string path, string literal)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        JsonNode target = node["tacticalAi"]!["clubProfiles"]!;
        var segments = path.Split('.');
        foreach (var segment in segments.Take(segments.Length - 1))
            target = int.TryParse(segment, out var index) ? target[index]! : target[segment]!;
        target[segments[^1]] = JsonNode.Parse(literal);
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }

    [Fact]
    public void RejectsMissingClubTacticalProfileAndMissingSection()
    {
        var missingProfile = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        missingProfile["tacticalAi"]!["clubProfiles"]!["profiles"]!.AsArray().RemoveAt(3);
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(missingProfile.ToJsonString()));
        var missingSection = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        missingSection["tacticalAi"]!.AsObject().Remove("clubProfiles");
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(missingSection.ToJsonString()));
    }

    [Theory]
    [InlineData("70.5")]
    [InlineData("-1")]
    [InlineData("101")]
    [InlineData("\"70\"")]
    public void RejectsInvalidInitialMorale(string literal)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        node["morale"]!["initial"] = JsonNode.Parse(literal);
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(node.ToJsonString()));
        var missing = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        missing["morale"]!.AsObject().Remove("initial");
        Assert.Throws<InvalidDataException>(() => ParamsConfig.LoadJson(missing.ToJsonString()));
    }

    [Fact]
    public void LoadsProductionWorldGenerationParameters()
    {
        var world = ParamsConfig.Load(ParamsPath).WorldGeneration;
        Assert.Equal("1.6.0", world.GeneratorVersion);
        Assert.Equal(25, world.SquadSize);
        Assert.Equal("Lumenia", world.Country);
        Assert.Equal("Lumenia", world.Nationality);
        Assert.Equal(0.2, world.ConcentrationWarningThreshold);
        Assert.Equal(5000, world.ClubGeneration.StadiumCapacityMinimum);
        Assert.Equal(85000, world.ClubGeneration.StadiumCapacityMaximum);
        Assert.Equal(4, world.ClubGeneration.Profiles.Count);
        var favorite = world.ClubGeneration.Profiles[SquadProfile.Favorite];
        Assert.Equal((75, 95, 20000000L, 50000000L, 100000L, 300000L),
            (favorite.ReputationMinimum, favorite.ReputationMaximum, favorite.TransferBudgetMinimum, favorite.TransferBudgetMaximum,
                favorite.WeeklyWageBudgetMinimum, favorite.WeeklyWageBudgetMaximum));
        var contracts = world.Contracts;
        Assert.Equal((1, 5, 100, 1000, 50000, 5000, 5000),
            (contracts.DurationMinimum, contracts.DurationMaximum, contracts.WeeklyWageMinimum, contracts.WeeklyWageMaximum,
                contracts.SigningBonusMaximum, contracts.GoalBonusMaximum, contracts.CleanSheetBonusMaximum));
    }

    [Theory]
    [InlineData("worldGeneration.generatorVersion", "\"\"")]
    [InlineData("worldGeneration.squadSize", "10")]
    [InlineData("worldGeneration.concentrationWarningThreshold", "-1")]
    [InlineData("worldGeneration.contracts.durationMaximum", "6")]
    [InlineData("worldGeneration.contracts.weeklyWageMaximum", "50")]
    [InlineData("worldGeneration.clubGeneration.stadiumCapacityMinimum", "100")]
    public void RejectsInvalidWorldGenerationValues(string path, string literal)
    {
        var node = JsonNode.Parse(File.ReadAllText(ParamsPath))!;
        var segments = path.Split('.');
        var target = node;
        for (var i = 0; i < segments.Length - 1; i++) target = target![segments[i]];
        target![segments[^1]] = JsonNode.Parse(literal);
        // Invalid values surface as InvalidDataException or as the argument exceptions of the domain constructors.
        Assert.ThrowsAny<Exception>(() => ParamsConfig.LoadJson(node.ToJsonString()));
    }
}
