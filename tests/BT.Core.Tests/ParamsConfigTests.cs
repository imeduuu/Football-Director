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
    public void RejectsDuplicateJsonPropertiesBeforeDeserialization()
    {
        var json = File.ReadAllText(ParamsPath).Replace("\"version\": \"1.4.0\",", "\"version\": \"1.4.0\",\"version\": \"duplicate\",");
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
}
