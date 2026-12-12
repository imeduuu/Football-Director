using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using BT.Core.Domain;
using BT.Core.Sim;
using PlayerAttribute = BT.Core.Domain.Attribute;

namespace BT.Core;

/// <summary>Typed, validated balance parameters loaded from a versioned JSON document.</summary>
public sealed class ParamsConfig
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    };

    private ParamsConfig(string version, FitnessParams fitness, MoraleParams morale,
        IReadOnlyList<AgeRecoveryFactor> ageRecoveryFactors, BoardConfidenceParams boardConfidence,
        AttributeGenerationParams attributeGeneration, SquadGenerationParams squadGeneration,
        ExpectedPointsParams expectedPoints, PositionalFamiliarityParams positionalFamiliarity,
        EffectivePerformanceParams effectivePerformance, MatchSimulationParams matchSimulation,
        LineupSelectionWeights lineupSelection, InjuryParams injuries, TacticalAiParams tacticalAi,
        WorldGenerationParams worldGeneration)
    {
        Version = version;
        Fitness = fitness;
        Morale = morale;
        AgeRecoveryFactors = ageRecoveryFactors;
        BoardConfidence = boardConfidence;
        AttributeGeneration = attributeGeneration;
        SquadGeneration = squadGeneration;
        ExpectedPoints = expectedPoints;
        PositionalFamiliarity = positionalFamiliarity;
        EffectivePerformance = effectivePerformance;
        MatchSimulation = matchSimulation;
        LineupSelection = lineupSelection;
        Injuries = injuries;
        TacticalAi = tacticalAi;
        WorldGeneration = worldGeneration;
    }

    public string Version { get; }
    public FitnessParams Fitness { get; }
    public MoraleParams Morale { get; }
    public IReadOnlyList<AgeRecoveryFactor> AgeRecoveryFactors { get; }
    public BoardConfidenceParams BoardConfidence { get; }
    public AttributeGenerationParams AttributeGeneration { get; }
    public SquadGenerationParams SquadGeneration { get; }
    public ExpectedPointsParams ExpectedPoints { get; }
    public PositionalFamiliarityParams PositionalFamiliarity { get; }
    public EffectivePerformanceParams EffectivePerformance { get; }
    public MatchSimulationParams MatchSimulation { get; }
    public LineupSelectionWeights LineupSelection { get; }
    public InjuryParams Injuries { get; }
    public TacticalAiParams TacticalAi { get; }
    public WorldGenerationParams WorldGeneration { get; }
    public PlayerRatingParams PlayerRating => MatchSimulation.PlayerRating;

    public static IReadOnlyDictionary<PlayerAttribute, AttributeFamily> AttributeFamilies { get; } =
        new ReadOnlyDictionary<PlayerAttribute, AttributeFamily>(new Dictionary<PlayerAttribute, AttributeFamily>
        {
            [PlayerAttribute.Passing] = AttributeFamily.Technical,
            [PlayerAttribute.Dribbling] = AttributeFamily.Technical,
            [PlayerAttribute.Finishing] = AttributeFamily.Technical,
            [PlayerAttribute.LongShots] = AttributeFamily.Technical,
            [PlayerAttribute.Tackling] = AttributeFamily.Technical,
            [PlayerAttribute.Marking] = AttributeFamily.Technical,
            [PlayerAttribute.Aerial] = AttributeFamily.Technical,
            [PlayerAttribute.Goalkeeping] = AttributeFamily.Technical,
            [PlayerAttribute.Vision] = AttributeFamily.Mental,
            [PlayerAttribute.Positioning] = AttributeFamily.Mental,
            [PlayerAttribute.Concentration] = AttributeFamily.Mental,
            [PlayerAttribute.Aggression] = AttributeFamily.Mental,
            [PlayerAttribute.Leadership] = AttributeFamily.Mental,
            [PlayerAttribute.Composure] = AttributeFamily.Mental,
            [PlayerAttribute.Pace] = AttributeFamily.Physical,
            [PlayerAttribute.Stamina] = AttributeFamily.Physical,
            [PlayerAttribute.Strength] = AttributeFamily.Physical,
            [PlayerAttribute.Agility] = AttributeFamily.Physical
        });

    public static ParamsConfig Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A path is required.", nameof(path));
        return LoadJson(File.ReadAllText(path));
    }

    public static ParamsConfig LoadJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) throw new ArgumentException("JSON content is required.", nameof(json));
        Dto dto;
        SquadGenerationParams squadGeneration;
        MatchSimulationParams matchSimulation;
        InjuryParams injuries;
        TacticalAiParams tacticalAi;
        WorldGenerationParams worldGeneration;
        try
        {
            using var document = JsonDocument.Parse(json);
            RejectDuplicateProperties(document.RootElement, "$");
            EnsureRequiredProperties(document.RootElement, "version", "fitness", "morale", "ageRecoveryFactors", "boardConfidence", "attributeGeneration", "squadGeneration", "expectedPoints", "positionalFamiliarity", "lineupSelection", "effectivePerformance", "matchSimulation", "worldGeneration", "injuries", "tacticalAi");
            var root = document.RootElement;
            EnsureRequiredProperties(root.GetProperty("fitness"), "minimum", "maximum", "preseasonTarget");
            EnsureRequiredProperties(root.GetProperty("morale"), "minimum", "maximum", "initial");
            foreach (var band in root.GetProperty("ageRecoveryFactors").EnumerateArray())
                EnsureRequiredProperties(band, "maximumAge", "factor");
            EnsureRequiredProperties(root.GetProperty("boardConfidence"), "minimum", "maximum", "initial",
                "leagueWeight", "cupWeight", "friendlyWeight", "matchChangeMinimum", "matchChangeMaximum");
            EnsureRequiredProperties(root.GetProperty("expectedPoints"), "homeAdvantage", "reputationScale", "basePoints", "winPoints");
            EnsureRequiredProperties(root.GetProperty("positionalFamiliarity"), "minimum", "maximum", "primary", "secondaryHigh", "secondaryLow");
            EnsureRequiredProperties(root.GetProperty("lineupSelection"), "ovrWeight", "familiarityWeight", "fitnessWeight", "moraleWeight", "recentLoadWeight", "emergencyGoalkeeper");
            EnsureRequiredProperties(root.GetProperty("lineupSelection").GetProperty("emergencyGoalkeeper"), "goalkeepingWeight", "positioningWeight", "ratingFactor");
            EnsureRequiredProperties(root.GetProperty("effectivePerformance"), "fitnessNeutral", "fitnessDeclinePerPoint",
                "fitnessMinimumFactor", "moraleBaseFactor", "moraleRangeFactor", "softFactorMinimum", "softFactorMaximum",
                "totalFactorMinimum", "totalFactorMaximum", "cohesionFactor", "relationsFactor", "tacticalFamiliarityFactor");
            EnsureExactProperties(root.GetProperty("matchSimulation"), "matchSimulation", "addedTimeMinutesPerGoal",
                "addedTimeMinutesPerInjury", "addedTimeMinutesPerSubstitution", "addedTimeMinutesPerOtherEvent",
                "maximumAddedTimeMinutesPerHalf", "fitnessIntensity", "emergencyGoalkeeperSaveFactor", "passingStyleMultipliers",
                "goalAttributeEffectPerPoint", "goalModifierMinimum", "goalModifierMaximum", "playerRating", "shotCreation",
                "expectedGoals", "shotResolution", "widthFactors", "tacticalTension");
            matchSimulation = ParseMatchSimulation(root.GetProperty("matchSimulation"));
            injuries = ParseInjuries(root.GetProperty("injuries"));
            tacticalAi = ParseTacticalAi(root.GetProperty("tacticalAi"));
            worldGeneration = ParseWorldGeneration(root.GetProperty("worldGeneration"));
            var generation = root.GetProperty("attributeGeneration");
            var squad = root.GetProperty("squadGeneration");
            EnsureRequiredProperties(squad, "minimumBandCoverage", "maxAttempts", "reputationMeanShift", "divisionMeanShift", "referenceReputation", "referenceDivisionLevel", "referenceOvr", "profiles");
            foreach (var profile in squad.GetProperty("profiles").EnumerateArray())
                EnsureRequiredProperties(profile, "name", "meanMinimum", "meanMaximum", "starterMinimum", "starterMaximum", "benchMinimum", "benchMaximum");
            squadGeneration = ParseSquadGeneration(squad);
            EnsureRequiredProperties(generation, "minimum", "maximum", "standardDeviation", "talentCorrelation", "referenceDivisionLevel", "referenceMean",
                "divisionMeanGap", "reputation", "ageCurve", "positionScale", "attributes", "positionAffinities");
            EnsureRequiredProperties(generation.GetProperty("reputation"), "minimum", "maximum", "neutral", "scale", "maximumShift", "attributeWeights");
            EnsureRequiredProperties(generation.GetProperty("ageCurve"), "growthStartAge", "growthEndAge", "declineStartAge", "declineEndAge",
                "growthAmplitudes", "declineAmplitudes");
            EnsureRequiredProperties(generation.GetProperty("ageCurve").GetProperty("growthAmplitudes"), "technical", "mental", "physical");
            EnsureRequiredProperties(generation.GetProperty("ageCurve").GetProperty("declineAmplitudes"), "technical", "mental", "physical");
            foreach (var profile in generation.GetProperty("positionAffinities").EnumerateArray())
                EnsureRequiredProperties(profile, "role", "values");
            dto = JsonSerializer.Deserialize<Dto>(json, JsonOptions)
                ?? throw new InvalidDataException("The parameter document is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The parameter document is not valid JSON or has an invalid shape.", exception);
        }

        Validate(dto);
        var generationDto = dto.AttributeGeneration!;
        var generationParams = new AttributeGenerationParams(generationDto.Minimum, generationDto.Maximum,
            generationDto.StandardDeviation, generationDto.TalentCorrelation, generationDto.ReferenceDivisionLevel, generationDto.ReferenceMean,
            generationDto.DivisionMeanGap,
            new ReputationGenerationParams(generationDto.Reputation!.Minimum, generationDto.Reputation.Maximum,
                generationDto.Reputation.Neutral, generationDto.Reputation.Scale, generationDto.Reputation.MaximumShift,
                ToAttributeMap(generationDto.Reputation.AttributeWeights!)),
            new AttributeAgeCurveParams(generationDto.AgeCurve!.GrowthStartAge, generationDto.AgeCurve.GrowthEndAge,
                generationDto.AgeCurve.DeclineStartAge, generationDto.AgeCurve.DeclineEndAge,
                ToAmplitudes(generationDto.AgeCurve.GrowthAmplitudes!), ToAmplitudes(generationDto.AgeCurve.DeclineAmplitudes!)),
            generationDto.PositionScale,
            Array.AsReadOnly(generationDto.Attributes!.Select(ParseAttribute).ToArray()),
            Array.AsReadOnly(generationDto.PositionAffinities!.Select(profile =>
                new PositionAffinityProfile(ParseRole(profile.Role!), Array.AsReadOnly(profile.Values!.ToArray()))).ToArray()));

        return new ParamsConfig(dto.Version!,
            new FitnessParams(dto.Fitness!.Minimum, dto.Fitness.Maximum, dto.Fitness.PreseasonTarget),
            new MoraleParams(dto.Morale!.Minimum, dto.Morale.Maximum, dto.Morale.Initial),
            Array.AsReadOnly(dto.AgeRecoveryFactors!.Select(x => new AgeRecoveryFactor(x.MaximumAge, x.Factor)).ToArray()),
            new BoardConfidenceParams(dto.BoardConfidence!.Minimum, dto.BoardConfidence.Maximum,
                dto.BoardConfidence.Initial, dto.BoardConfidence.LeagueWeight, dto.BoardConfidence.CupWeight,
                dto.BoardConfidence.FriendlyWeight, dto.BoardConfidence.MatchChangeMinimum,
                dto.BoardConfidence.MatchChangeMaximum), generationParams, squadGeneration,
            new ExpectedPointsParams(dto.ExpectedPoints!.HomeAdvantage, dto.ExpectedPoints.ReputationScale,
                dto.ExpectedPoints.BasePoints, dto.ExpectedPoints.WinPoints),
            new PositionalFamiliarityParams(dto.PositionalFamiliarity!.Minimum, dto.PositionalFamiliarity.Maximum,
                dto.PositionalFamiliarity.Primary, dto.PositionalFamiliarity.SecondaryHigh, dto.PositionalFamiliarity.SecondaryLow),
            new EffectivePerformanceParams(dto.EffectivePerformance!.FitnessNeutral, dto.EffectivePerformance.FitnessDeclinePerPoint,
                dto.EffectivePerformance.FitnessMinimumFactor, dto.EffectivePerformance.MoraleBaseFactor,
                dto.EffectivePerformance.MoraleRangeFactor, dto.EffectivePerformance.SoftFactorMinimum,
                dto.EffectivePerformance.SoftFactorMaximum, dto.EffectivePerformance.TotalFactorMinimum,
                dto.EffectivePerformance.TotalFactorMaximum, dto.EffectivePerformance.CohesionFactor,
                dto.EffectivePerformance.RelationsFactor, dto.EffectivePerformance.TacticalFamiliarityFactor),
            matchSimulation, new LineupSelectionWeights(dto.LineupSelection!.OvrWeight, dto.LineupSelection.FamiliarityWeight,
                dto.LineupSelection.FitnessWeight, dto.LineupSelection.MoraleWeight, dto.LineupSelection.RecentLoadWeight,
                dto.EffectivePerformance!.FitnessNeutral, dto.EffectivePerformance.FitnessDeclinePerPoint,
                dto.EffectivePerformance.FitnessMinimumFactor, dto.EffectivePerformance.MoraleBaseFactor,
                dto.EffectivePerformance.MoraleRangeFactor,
                new EmergencyGoalkeeperWeights(dto.LineupSelection.EmergencyGoalkeeper!.GoalkeepingWeight,
                    dto.LineupSelection.EmergencyGoalkeeper.PositioningWeight, dto.LineupSelection.EmergencyGoalkeeper.RatingFactor)),
            injuries, tacticalAi, worldGeneration);
    }

    private static InjuryParams ParseInjuries(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid parameter configuration: injuries must be an object.");
        EnsureExactProperties(element, "injuries", "maxDailyProbability", "fatigueThreshold", "fatigueSlopePerPoint", "lesSlopePerPoint", "lesNeutral", "lesMultiplierMinimum",
            "lesMultiplierMaximum", "difficultyMultipliers", "maximumRecoveryDays", "touchingMaximumDays", "matchInjury");
        var difficulty = element.GetProperty("difficultyMultipliers");
        EnsureExactProperties(difficulty, "injuries.difficultyMultipliers", "amateur", "professional", "eliteRealistic");
        var match = element.GetProperty("matchInjury");
        EnsureExactProperties(match, "injuries.matchInjury", "baseProbability", "fitnessRiskPerPoint", "contactRiskPerPoint", "pressureRisk",
            "staminaRiskReductionPerPoint", "minimumProbability", "maximumProbability", "highContactThreshold",
            "maximumDaysHighContact", "maximumDaysLowContact");
        double D(JsonElement e, string path, string name) => ReadDouble(e.GetProperty(name), path + "." + name);
        int I(JsonElement e, string path, string name) => ReadInt32(e.GetProperty(name), path + "." + name);
        var maxDaily = D(element, "injuries", "maxDailyProbability");
        var fatigueThreshold = D(element, "injuries", "fatigueThreshold");
        var fatigueSlope = D(element, "injuries", "fatigueSlopePerPoint");
        var lesSlope = D(element, "injuries", "lesSlopePerPoint");
        var lesNeutral = I(element, "injuries", "lesNeutral");
        var lesMinimum = D(element, "injuries", "lesMultiplierMinimum");
        var lesMaximum = D(element, "injuries", "lesMultiplierMaximum");
        var amateur = D(difficulty, "injuries.difficultyMultipliers", "amateur");
        var professional = D(difficulty, "injuries.difficultyMultipliers", "professional");
        var elite = D(difficulty, "injuries.difficultyMultipliers", "eliteRealistic");
        var maximumRecoveryDays = I(element, "injuries", "maximumRecoveryDays");
        var touchingMaximumDays = I(element, "injuries", "touchingMaximumDays");
        var baseProbability = D(match, "injuries.matchInjury", "baseProbability");
        var fitnessRisk = D(match, "injuries.matchInjury", "fitnessRiskPerPoint");
        var contactRisk = D(match, "injuries.matchInjury", "contactRiskPerPoint");
        var pressureRisk = D(match, "injuries.matchInjury", "pressureRisk");
        var staminaReduction = D(match, "injuries.matchInjury", "staminaRiskReductionPerPoint");
        var minimumProbability = D(match, "injuries.matchInjury", "minimumProbability");
        var maximumProbability = D(match, "injuries.matchInjury", "maximumProbability");
        var contactThreshold = I(match, "injuries.matchInjury", "highContactThreshold");
        var daysHigh = I(match, "injuries.matchInjury", "maximumDaysHighContact");
        var daysLow = I(match, "injuries.matchInjury", "maximumDaysLowContact");
        if (!double.IsFinite(maxDaily) || maxDaily <= 0 || maxDaily >= 1)
            throw new InvalidDataException("Invalid parameter configuration: injuries.maxDailyProbability must be finite and in the open interval (0,1).");
        if (!double.IsFinite(fatigueThreshold) || fatigueThreshold < 0 || fatigueThreshold > 100 ||
            !double.IsFinite(fatigueSlope) || fatigueSlope < 0)
            throw new InvalidDataException("Invalid parameter configuration: injuries.fatigueThreshold must be finite and in [0,100] and fatigueSlopePerPoint finite and non-negative.");
        if (!double.IsFinite(lesSlope) || lesSlope < 0 || lesNeutral is < 1 or > 99 ||
            !double.IsFinite(lesMinimum) || lesMinimum <= 0 || !double.IsFinite(lesMaximum) || lesMaximum < lesMinimum)
            throw new InvalidDataException("Invalid parameter configuration: injuries LES values require a non-negative slope, a neutral value in [1,99] and ordered positive multiplier bounds.");
        if (!double.IsFinite(amateur) || amateur <= 0 || !double.IsFinite(professional) || professional <= 0 ||
            !double.IsFinite(elite) || elite <= 0)
            throw new InvalidDataException("Invalid parameter configuration: injuries.difficultyMultipliers must be finite and positive.");
        if (maximumRecoveryDays < 1 || touchingMaximumDays < 0 || touchingMaximumDays > maximumRecoveryDays)
            throw new InvalidDataException("Invalid parameter configuration: injuries.maximumRecoveryDays must be at least 1 and touchingMaximumDays must be within [0,maximumRecoveryDays].");
        if (!double.IsFinite(baseProbability) || baseProbability < 0 || !double.IsFinite(fitnessRisk) || fitnessRisk < 0 ||
            !double.IsFinite(contactRisk) || contactRisk < 0 || !double.IsFinite(pressureRisk) || pressureRisk < 0 ||
            !double.IsFinite(staminaReduction) || staminaReduction < 0 ||
            !double.IsFinite(minimumProbability) || minimumProbability < 0 ||
            !double.IsFinite(maximumProbability) || maximumProbability <= 0 || maximumProbability >= 1 ||
            minimumProbability > maximumProbability ||
            contactThreshold is < 0 or > 100 ||
            daysHigh < 1 || daysHigh > maximumRecoveryDays || daysLow < 1 || daysLow > maximumRecoveryDays)
            throw new InvalidDataException("Invalid parameter configuration: injuries.matchInjury requires non-negative coefficients, probability bounds ordered within [0,1), a contact threshold in [0,100] and maximum days within [1,maximumRecoveryDays].");
        if (daysHigh < daysLow)
            throw new InvalidDataException("Invalid parameter configuration: 'injuries.matchInjury.maximumDaysHighContact' must be greater than or equal to 'injuries.matchInjury.maximumDaysLowContact'.");
        return new InjuryParams(maxDaily, fatigueThreshold, fatigueSlope, lesSlope, lesNeutral, lesMinimum, lesMaximum, amateur, professional, elite,
            maximumRecoveryDays, touchingMaximumDays, baseProbability, fitnessRisk, contactRisk, pressureRisk,
            staminaReduction, minimumProbability, maximumProbability, contactThreshold, daysHigh, daysLow);
    }

    private static WorldGenerationParams ParseWorldGeneration(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid parameter configuration: worldGeneration must be an object.");
        EnsureExactProperties(element, "worldGeneration", "generatorVersion", "squadSize", "country", "nationality",
            "clubGeneration", "contracts", "concentrationWarningThreshold");
        string Text(JsonElement e, string path, string name)
        {
            var property = e.GetProperty(name);
            if (property.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(property.GetString()))
                throw new InvalidDataException($"Invalid parameter configuration: '{path}.{name}' must be a non-empty string.");
            return property.GetString()!;
        }
        long Long(JsonElement e, string path, string name)
        {
            var property = e.GetProperty(name);
            if (property.ValueKind != JsonValueKind.Number || !property.TryGetInt64(out var value))
                throw new InvalidDataException($"Invalid parameter configuration: '{path}.{name}' must be an integer.");
            return value;
        }
        var generatorVersion = Text(element, "worldGeneration", "generatorVersion");
        var squadSize = ReadInt32(element.GetProperty("squadSize"), "worldGeneration.squadSize");
        if (squadSize < 11)
            throw new InvalidDataException("Invalid parameter configuration: worldGeneration.squadSize must be at least 11.");
        var country = Text(element, "worldGeneration", "country");
        var nationality = Text(element, "worldGeneration", "nationality");
        var threshold = ReadDouble(element.GetProperty("concentrationWarningThreshold"), "worldGeneration.concentrationWarningThreshold");
        if (!double.IsFinite(threshold) || threshold < 0)
            throw new InvalidDataException("Invalid parameter configuration: worldGeneration.concentrationWarningThreshold must be finite and non-negative.");

        var clubElement = element.GetProperty("clubGeneration");
        if (clubElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid parameter configuration: worldGeneration.clubGeneration must be an object.");
        EnsureExactProperties(clubElement, "worldGeneration.clubGeneration", "stadiumCapacityMinimum", "stadiumCapacityMaximum", "profiles");
        var profiles = new Dictionary<SquadProfile, ClubProfileGenerationParameters>();
        var profileItems = clubElement.GetProperty("profiles");
        if (profileItems.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Invalid parameter configuration: worldGeneration.clubGeneration.profiles must be an array.");
        foreach (var item in profileItems.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Invalid parameter configuration: each club-generation profile must be an object.");
            EnsureExactProperties(item, "worldGeneration.clubGeneration.profiles[]", "name", "reputationMinimum", "reputationMaximum",
                "transferBudgetMinimum", "transferBudgetMaximum", "weeklyWageBudgetMinimum", "weeklyWageBudgetMaximum");
            var name = Text(item, "worldGeneration.clubGeneration.profiles[]", "name");
            if (!Enum.TryParse<SquadProfile>(name, false, out var profile) || !Enum.IsDefined(typeof(SquadProfile), profile))
                throw new InvalidDataException($"Invalid parameter configuration: unknown club-generation profile '{name}'.");
            if (profiles.ContainsKey(profile))
                throw new InvalidDataException($"Invalid parameter configuration: duplicate club-generation profile '{name}'.");
            const string path = "worldGeneration.clubGeneration.profiles[]";
            profiles.Add(profile, new ClubProfileGenerationParameters(ReadInt32(item.GetProperty("reputationMinimum"), path + ".reputationMinimum"),
                ReadInt32(item.GetProperty("reputationMaximum"), path + ".reputationMaximum"), Long(item, path, "transferBudgetMinimum"),
                Long(item, path, "transferBudgetMaximum"), Long(item, path, "weeklyWageBudgetMinimum"), Long(item, path, "weeklyWageBudgetMaximum")));
        }
        var clubGeneration = new ClubGenerationParameters(ReadInt32(clubElement.GetProperty("stadiumCapacityMinimum"), "worldGeneration.clubGeneration.stadiumCapacityMinimum"),
            ReadInt32(clubElement.GetProperty("stadiumCapacityMaximum"), "worldGeneration.clubGeneration.stadiumCapacityMaximum"), profiles);

        var contractElement = element.GetProperty("contracts");
        if (contractElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid parameter configuration: worldGeneration.contracts must be an object.");
        EnsureExactProperties(contractElement, "worldGeneration.contracts", "durationMinimum", "durationMaximum", "weeklyWageMinimum",
            "weeklyWageMaximum", "signingBonusMaximum", "goalBonusMaximum", "cleanSheetBonusMaximum");
        int C(string name) => ReadInt32(contractElement.GetProperty(name), "worldGeneration.contracts." + name);
        var contracts = new ContractGenerationParams(C("durationMinimum"), C("durationMaximum"), C("weeklyWageMinimum"),
            C("weeklyWageMaximum"), C("signingBonusMaximum"), C("goalBonusMaximum"), C("cleanSheetBonusMaximum"));
        return new WorldGenerationParams(generatorVersion, squadSize, country, nationality, clubGeneration, contracts, threshold);
    }

    private static TacticalAiParams ParseTacticalAi(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid parameter configuration: tacticalAi must be an object.");
        EnsureExactProperties(element, "tacticalAi", "firstReactionMinute", "secondReactionMinute", "raiseWhenLosingMinimumAggression",
            "lowerWhenWinningMaximumAggression", "doublePressingMinimumAggression", "losingMentalityStepFirst",
            "losingMentalityStepSecond", "losingPressingStep", "losingPressingStepAggressive", "winningMentalityStep",
            "winningPressingStep", "defaultFormationSuitability", "clubProfiles", "initialTactics");
        int I(string name) => ReadInt32(element.GetProperty(name), "tacticalAi." + name);
        var firstMinute = I("firstReactionMinute");
        var secondMinute = I("secondReactionMinute");
        var raiseMinimum = I("raiseWhenLosingMinimumAggression");
        var lowerMaximum = I("lowerWhenWinningMaximumAggression");
        var doublePressingMinimum = I("doublePressingMinimumAggression");
        var losingMentalityFirst = I("losingMentalityStepFirst");
        var losingMentalitySecond = I("losingMentalityStepSecond");
        var losingPressing = I("losingPressingStep");
        var losingPressingAggressive = I("losingPressingStepAggressive");
        var winningMentality = I("winningMentalityStep");
        var winningPressing = I("winningPressingStep");
        var defaultSuitability = ReadDouble(element.GetProperty("defaultFormationSuitability"), "tacticalAi.defaultFormationSuitability");
        if (firstMinute is < 1 or > 90 || secondMinute is < 1 or > 90 || firstMinute >= secondMinute)
            throw new InvalidDataException("Invalid parameter configuration: tacticalAi reaction minutes must be within [1,90] and firstReactionMinute must be lower than secondReactionMinute.");
        if (raiseMinimum is < 0 or > 100 || lowerMaximum is < 0 or > 100 || doublePressingMinimum is < 0 or > 100)
            throw new InvalidDataException("Invalid parameter configuration: tacticalAi aggression thresholds must be within [0,100].");
        if (losingMentalityFirst is < 1 or > 4 || losingMentalitySecond is < 1 or > 4 || winningMentality is < 1 or > 4 ||
            losingPressing is < 1 or > 3 || losingPressingAggressive is < 1 or > 3 || winningPressing is < 1 or > 3)
            throw new InvalidDataException("Invalid parameter configuration: tacticalAi mentality steps must be within [1,4] and pressing steps within [1,3].");
        if (!double.IsFinite(defaultSuitability))
            throw new InvalidDataException("Invalid parameter configuration: tacticalAi.defaultFormationSuitability must be finite.");
        return new TacticalAiParams(firstMinute, secondMinute, raiseMinimum, lowerMaximum, doublePressingMinimum,
            losingMentalityFirst, losingMentalitySecond, losingPressing, losingPressingAggressive, winningMentality,
            winningPressing, defaultSuitability, ParseInitialTactics(element.GetProperty("initialTactics")),
            ParseClubTacticalProfiles(element.GetProperty("clubProfiles")));
    }

    private static ClubTacticalProfileParams ParseClubTacticalProfiles(JsonElement element)
    {
        const string path = "tacticalAi.clubProfiles";
        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"Invalid parameter configuration: {path} must be an object.");
        EnsureExactProperties(element, path, "variationRange", "profiles");
        var range = ReadInt32(element.GetProperty("variationRange"), path + ".variationRange");
        if (range is < 0 or > 50)
            throw new InvalidDataException($"Invalid parameter configuration: {path}.variationRange must be within [0,50].");
        var items = element.GetProperty("profiles");
        if (items.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"Invalid parameter configuration: {path}.profiles must be an array.");
        var profiles = new Dictionary<SquadProfile, ClubTacticalBase>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"Invalid parameter configuration: each {path}.profiles entry must be an object.");
            EnsureExactProperties(item, path + ".profiles[]", "name", "aggression", "directness");
            var nameElement = item.GetProperty("name");
            if (nameElement.ValueKind != JsonValueKind.String)
                throw new InvalidDataException($"Invalid parameter configuration: {path}.profiles[].name must be a string.");
            var name = nameElement.GetString()!;
            if (!Enum.TryParse<SquadProfile>(name, false, out var profile) || !Enum.IsDefined(typeof(SquadProfile), profile))
                throw new InvalidDataException($"Invalid parameter configuration: unknown club tactical profile '{name}'.");
            if (profiles.ContainsKey(profile))
                throw new InvalidDataException($"Invalid parameter configuration: duplicate club tactical profile '{name}'.");
            var aggression = ReadInt32(item.GetProperty("aggression"), path + ".profiles[].aggression");
            var directness = ReadInt32(item.GetProperty("directness"), path + ".profiles[].directness");
            if (aggression is < 0 or > 100 || directness is < 0 or > 100)
                throw new InvalidDataException($"Invalid parameter configuration: {path} aggression and directness must be within [0,100].");
            profiles.Add(profile, new ClubTacticalBase(aggression, directness));
        }
        foreach (SquadProfile profile in Enum.GetValues(typeof(SquadProfile)))
            if (!profiles.ContainsKey(profile))
                throw new InvalidDataException($"Invalid parameter configuration: {path} is missing profile '{profile}'.");
        return new ClubTacticalProfileParams(range, profiles);
    }

    private static InitialTacticsParams ParseInitialTactics(JsonElement element)
    {
        const string path = "tacticalAi.initialTactics";
        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"Invalid parameter configuration: {path} must be an object.");
        EnsureExactProperties(element, path, "homeIndexBonus", "awayIndexBonus", "indexPerOvrPoint", "indexOvrTermCap",
            "mentalityDefensiveBelow", "mentalityAttackingFrom", "pressingMediumFrom", "pressingHighFrom",
            "pressingGegenpressingFrom", "directnessPerOvrPoint", "directnessOvrTermCap", "passingShortFrom",
            "passingMixedFrom", "passingDirectFrom", "passingLongFrom", "widthWideFromOvrDifference",
            "widthNarrowAtOrBelowOvrDifference");
        double D(string name) => ReadDouble(element.GetProperty(name), path + "." + name);
        var homeBonus = D("homeIndexBonus");
        var awayBonus = D("awayIndexBonus");
        var indexPerOvr = D("indexPerOvrPoint");
        var indexCap = D("indexOvrTermCap");
        var defensiveBelow = D("mentalityDefensiveBelow");
        var attackingFrom = D("mentalityAttackingFrom");
        var pressingMedium = D("pressingMediumFrom");
        var pressingHigh = D("pressingHighFrom");
        var pressingGegen = D("pressingGegenpressingFrom");
        var directnessPerOvr = D("directnessPerOvrPoint");
        var directnessCap = D("directnessOvrTermCap");
        var passingShort = D("passingShortFrom");
        var passingMixed = D("passingMixedFrom");
        var passingDirect = D("passingDirectFrom");
        var passingLong = D("passingLongFrom");
        var widthWide = D("widthWideFromOvrDifference");
        var widthNarrow = D("widthNarrowAtOrBelowOvrDifference");
        if (new[] { homeBonus, awayBonus, indexPerOvr, indexCap, defensiveBelow, attackingFrom, pressingMedium, pressingHigh,
                pressingGegen, directnessPerOvr, directnessCap, passingShort, passingMixed, passingDirect, passingLong,
                widthWide, widthNarrow }.Any(x => !double.IsFinite(x)))
            throw new InvalidDataException($"Invalid parameter configuration: {path} values must be finite.");
        if (indexPerOvr < 0 || indexCap < 0 || directnessPerOvr < 0 || directnessCap < 0)
            throw new InvalidDataException($"Invalid parameter configuration: {path} per-point coefficients and caps must be non-negative.");
        if (defensiveBelow >= attackingFrom)
            throw new InvalidDataException($"Invalid parameter configuration: {path}.mentalityDefensiveBelow must be lower than mentalityAttackingFrom.");
        if (pressingMedium >= pressingHigh || pressingHigh >= pressingGegen)
            throw new InvalidDataException($"Invalid parameter configuration: {path} pressing thresholds must be strictly ascending.");
        if (passingShort >= passingMixed || passingMixed >= passingDirect || passingDirect >= passingLong)
            throw new InvalidDataException($"Invalid parameter configuration: {path} passing thresholds must be strictly ascending.");
        if (widthNarrow >= widthWide)
            throw new InvalidDataException($"Invalid parameter configuration: {path}.widthNarrowAtOrBelowOvrDifference must be lower than widthWideFromOvrDifference.");
        return new InitialTacticsParams(homeBonus, awayBonus, indexPerOvr, indexCap, defensiveBelow, attackingFrom,
            pressingMedium, pressingHigh, pressingGegen, directnessPerOvr, directnessCap, passingShort, passingMixed,
            passingDirect, passingLong, widthWide, widthNarrow);
    }

    private static MatchSimulationParams ParseMatchSimulation(JsonElement element)
    {
        var rating = element.GetProperty("playerRating");
        EnsureExactProperties(rating, "matchSimulation.playerRating", "base", "minimum", "maximum", "minutesMinimumScale", "goal", "goalCap", "assist", "assistCap", "shotOnTarget", "shotOnTargetCap", "passAccuracyTarget", "passAccuracyScale", "passAccuracyCap", "defensiveAction", "defensiveActionCap", "save", "saveCap", "cleanSheetGoalkeeper", "cleanSheetDefender", "cleanSheetMidfielder", "concededGoalGoalkeeper", "concededGoalDefender", "concededGoalMidfielder", "errorShot", "errorGoal", "yellowCard", "redCard", "penaltyConceded", "penaltyMissed", "win", "loss");
        var multipliersElement = element.GetProperty("passingStyleMultipliers");
        if (multipliersElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid parameter configuration: passingStyleMultipliers must be an object.");
        var multipliers = new Dictionary<PassingStyle, double>();
        foreach (var property in multipliersElement.EnumerateObject())
        {
            if (!property.Value.TryGetDouble(out var multiplier))
                throw new InvalidDataException($"Invalid parameter configuration: passing-style multiplier '{property.Name}' must be numeric.");
            if (!Enum.TryParse(property.Name, false, out PassingStyle style) ||
                !Enum.IsDefined(typeof(PassingStyle), style) ||
                !multipliers.TryAdd(style, multiplier))
                throw new InvalidDataException($"Invalid parameter configuration: unknown or duplicate passing style '{property.Name}'.");
        }

        if (multipliers.Count != Enum.GetValues(typeof(PassingStyle)).Length ||
            multipliers.Any(pair => !double.IsFinite(pair.Value) || pair.Value <= 0))
            throw new InvalidDataException("Invalid parameter configuration: passingStyleMultipliers must define every passing style with a finite positive value.");

        var addedTimePerGoal = ReadDouble(element.GetProperty("addedTimeMinutesPerGoal"), "addedTimeMinutesPerGoal");
        var addedTimePerInjury = ReadDouble(element.GetProperty("addedTimeMinutesPerInjury"), "addedTimeMinutesPerInjury");
        var addedTimePerSubstitution = ReadDouble(element.GetProperty("addedTimeMinutesPerSubstitution"), "addedTimeMinutesPerSubstitution");
        var addedTimePerOtherEvent = ReadDouble(element.GetProperty("addedTimeMinutesPerOtherEvent"), "addedTimeMinutesPerOtherEvent");
        var maximumAddedTime = ReadInt32(element.GetProperty("maximumAddedTimeMinutesPerHalf"), "maximumAddedTimeMinutesPerHalf");
        var fitnessIntensity = ReadDouble(element.GetProperty("fitnessIntensity"), "fitnessIntensity");
        var emergencySaveFactor = ReadDouble(element.GetProperty("emergencyGoalkeeperSaveFactor"), "emergencyGoalkeeperSaveFactor");
        var goalAttributeEffect = ReadDouble(element.GetProperty("goalAttributeEffectPerPoint"), "goalAttributeEffectPerPoint");
        var goalModifierMinimum = ReadDouble(element.GetProperty("goalModifierMinimum"), "goalModifierMinimum");
        var goalModifierMaximum = ReadDouble(element.GetProperty("goalModifierMaximum"), "goalModifierMaximum");
        if (!double.IsFinite(addedTimePerGoal) || addedTimePerGoal < 0 ||
            !double.IsFinite(addedTimePerInjury) || addedTimePerInjury < 0 ||
            !double.IsFinite(addedTimePerSubstitution) || addedTimePerSubstitution < 0 ||
            !double.IsFinite(addedTimePerOtherEvent) || addedTimePerOtherEvent < 0 ||
            maximumAddedTime < 0 || maximumAddedTime > 15 ||
            !double.IsFinite(fitnessIntensity) || fitnessIntensity < 0 ||
            !double.IsFinite(emergencySaveFactor) || emergencySaveFactor <= 0 || emergencySaveFactor > 1 ||
            !double.IsFinite(goalAttributeEffect) || goalAttributeEffect < 0 ||
            !double.IsFinite(goalModifierMinimum) || goalModifierMinimum < 0 ||
            !double.IsFinite(goalModifierMaximum) || goalModifierMaximum < goalModifierMinimum)
            throw new InvalidDataException("Invalid parameter configuration: matchSimulation values must be finite and non-negative, added time must be capped at 15 minutes per half, and goal modifier bounds must be ordered, and emergencyGoalkeeperSaveFactor must be in (0,1].");

        return new MatchSimulationParams(addedTimePerGoal, addedTimePerInjury,
            addedTimePerSubstitution, addedTimePerOtherEvent, maximumAddedTime, fitnessIntensity, emergencySaveFactor,
            new ReadOnlyDictionary<PassingStyle, double>(multipliers), goalAttributeEffect,
            goalModifierMinimum, goalModifierMaximum, ParsePlayerRating(rating),
            ParseShotCreation(element.GetProperty("shotCreation")),
            ParseExpectedGoals(element.GetProperty("expectedGoals")),
            ParseShotResolution(element.GetProperty("shotResolution")),
            ReadFactorTable<TeamWidth>(element.GetProperty("widthFactors"), "widthFactors"),
            ParseTacticalTension(element.GetProperty("tacticalTension")));
    }

    private static ExpectedGoalsParams ParseExpectedGoals(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid parameter configuration: expectedGoals must be an object.");
        EnsureExactProperties(element, "matchSimulation.expectedGoals", "scale", "distanceDecayMetres", "angleBaseFactor", "angleCosineWeight",
            "pressureWeight", "minimum", "maximum", "assistFactors", "situationFactors");
        double D(string name) => ReadDouble(element.GetProperty(name), name);
        var scale = D("scale");
        var decay = D("distanceDecayMetres");
        var angleBase = D("angleBaseFactor");
        var angleCosine = D("angleCosineWeight");
        var pressureWeight = D("pressureWeight");
        var minimum = D("minimum");
        var maximum = D("maximum");
        if (!double.IsFinite(scale) || scale <= 0 || scale > 1 ||
            !double.IsFinite(decay) || decay <= 0 ||
            !double.IsFinite(angleBase) || angleBase < 0 ||
            !double.IsFinite(angleCosine) || angleCosine < 0 ||
            !double.IsFinite(pressureWeight) || pressureWeight < 0 || pressureWeight > 1 ||
            !double.IsFinite(minimum) || minimum < 0 ||
            !double.IsFinite(maximum) || maximum > 1 || minimum > maximum)
            throw new InvalidDataException("Invalid parameter configuration: expectedGoals requires a scale in (0,1], a positive distance decay, non-negative angle weights, a pressure weight in [0,1], and ordered bounds within [0,1].");
        return new ExpectedGoalsParams(scale, decay, angleBase, angleCosine, pressureWeight, minimum, maximum,
            ReadFactorTable<ShotAssistType>(element.GetProperty("assistFactors"), "assistFactors"),
            ReadFactorTable<ShotSituation>(element.GetProperty("situationFactors"), "situationFactors"));
    }

    private static ShotResolutionParams ParseShotResolution(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid parameter configuration: shotResolution must be an object.");
        EnsureExactProperties(element, "matchSimulation.shotResolution", "distanceBaseMetres", "distancePerPitchUnit", "distanceRandomRangeMetres",
            "distanceMinimumMetres", "angleRandomRangeDegrees", "clearChanceThreshold", "onTargetBase",
            "onTargetXgWeight", "onTargetFinishingWeight", "onTargetMinimum", "onTargetMaximum", "ownGoalProbability");
        double D(string name) => ReadDouble(element.GetProperty(name), name);
        var distanceBase = D("distanceBaseMetres");
        var perUnit = D("distancePerPitchUnit");
        var distanceRange = D("distanceRandomRangeMetres");
        var distanceMinimum = D("distanceMinimumMetres");
        var angleRange = D("angleRandomRangeDegrees");
        var clearChance = D("clearChanceThreshold");
        var onTargetBase = D("onTargetBase");
        var onTargetXg = D("onTargetXgWeight");
        var onTargetFinishing = D("onTargetFinishingWeight");
        var onTargetMinimum = D("onTargetMinimum");
        var onTargetMaximum = D("onTargetMaximum");
        var ownGoal = D("ownGoalProbability");
        // ShotOpportunity rejects distances above 60 m, so the largest generated raw distance must stay within it.
        if (!double.IsFinite(distanceBase) || !double.IsFinite(distanceRange) || !double.IsFinite(perUnit) ||
            !double.IsFinite(distanceMinimum) || distanceMinimum < 0 || distanceMinimum > 60 ||
            perUnit < 0 || distanceRange < 0 || distanceBase + distanceRange > 60 ||
            !double.IsFinite(angleRange) || angleRange < 0 || angleRange > 90 ||
            !double.IsFinite(clearChance) || clearChance < 0 || clearChance > 1 ||
            !double.IsFinite(onTargetBase) || onTargetBase < 0 ||
            !double.IsFinite(onTargetXg) || onTargetXg < 0 ||
            !double.IsFinite(onTargetFinishing) || onTargetFinishing < 0 ||
            !double.IsFinite(onTargetMinimum) || onTargetMinimum < 0 ||
            !double.IsFinite(onTargetMaximum) || onTargetMaximum > 1 || onTargetMinimum > onTargetMaximum ||
            !double.IsFinite(ownGoal) || ownGoal < 0 || ownGoal > 1)
            throw new InvalidDataException("Invalid parameter configuration: shotResolution requires a distance model within [0,60] m, an angle range in [0,90], probabilities in [0,1], non-negative weights and ordered on-target bounds.");
        return new ShotResolutionParams(distanceBase, perUnit, distanceRange, distanceMinimum, angleRange, clearChance,
            onTargetBase, onTargetXg, onTargetFinishing, onTargetMinimum, onTargetMaximum, ownGoal);
    }

    private static TacticalTensionParams ParseTacticalTension(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid parameter configuration: tacticalTension must be an object.");
        EnsureExactProperties(element, "matchSimulation.tacticalTension", "effectCap", "i1Severity", "i1PressureEffectivenessPenalty",
            "i1RivalCentralProgressionBonus", "i2Severity", "i2BacklineCoveragePenalty", "i2RivalThroughPassBonus");
        double D(string name) => ReadDouble(element.GetProperty(name), name);
        var cap = D("effectCap");
        var i1Severity = D("i1Severity");
        var i1Pressure = D("i1PressureEffectivenessPenalty");
        var i1Central = D("i1RivalCentralProgressionBonus");
        var i2Severity = D("i2Severity");
        var i2Backline = D("i2BacklineCoveragePenalty");
        var i2Through = D("i2RivalThroughPassBonus");
        if (!double.IsFinite(cap) || cap < 0 || cap >= 1 ||
            !double.IsFinite(i1Severity) || i1Severity < 0 || i1Severity > 1 ||
            !double.IsFinite(i2Severity) || i2Severity < 0 || i2Severity > 1 ||
            !double.IsFinite(i1Pressure) || i1Pressure < 0 ||
            !double.IsFinite(i1Central) || i1Central < 0 ||
            !double.IsFinite(i2Backline) || i2Backline < 0 ||
            !double.IsFinite(i2Through) || i2Through < 0)
            throw new InvalidDataException("Invalid parameter configuration: tacticalTension requires an effect cap in [0,1), severities in [0,1] and non-negative effect magnitudes.");
        return new TacticalTensionParams(cap, i1Severity, i1Pressure, i1Central, i2Severity, i2Backline, i2Through);
    }

    private static ShotCreationParams ParseShotCreation(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid parameter configuration: shotCreation must be an object.");
        EnsureExactProperties(element, "matchSimulation.shotCreation", "legacyThreshold", "legacyThresholdVariability", "baseShotProbability",
            "progressionExponent", "progressionLogCap", "venueProgressionFactor", "pressingFactors", "mentalityFactors", "defensiveLineFactors");
        double D(string name) => ReadDouble(element.GetProperty(name), name);
        var legacyThreshold = D("legacyThreshold");
        var legacyVariability = D("legacyThresholdVariability");
        var baseProbability = D("baseShotProbability");
        var exponent = D("progressionExponent");
        var logCap = D("progressionLogCap");
        var venueFactor = D("venueProgressionFactor");
        if (!double.IsFinite(legacyThreshold) || legacyThreshold < 0 ||
            !double.IsFinite(legacyVariability) || legacyVariability < 0 ||
            !double.IsFinite(baseProbability) || baseProbability <= 0 || baseProbability >= 1 ||
            !double.IsFinite(exponent) || exponent <= 0 ||
            !double.IsFinite(logCap) || logCap <= 0 ||
            !double.IsFinite(venueFactor) || venueFactor < 1)
            throw new InvalidDataException("Invalid parameter configuration: shotCreation requires non-negative legacy threshold values, a base shot probability in (0,1), a positive progression exponent and log cap, and a venue progression factor of at least 1.");
        return new ShotCreationParams(legacyThreshold, legacyVariability, baseProbability, exponent, logCap, venueFactor,
            ReadFactorTable<PressingStyle>(element.GetProperty("pressingFactors"), "pressingFactors"),
            ReadFactorTable<TacticalMentality>(element.GetProperty("mentalityFactors"), "mentalityFactors"),
            ReadFactorTable<DefensiveLine>(element.GetProperty("defensiveLineFactors"), "defensiveLineFactors"));
    }

    private static IReadOnlyDictionary<TEnum, double> ReadFactorTable<TEnum>(JsonElement element, string name)
        where TEnum : struct, Enum
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"Invalid parameter configuration: {name} must be an object.");
        var factors = new Dictionary<TEnum, double>();
        foreach (var property in element.EnumerateObject())
        {
            if (!property.Value.TryGetDouble(out var factor) || !double.IsFinite(factor) || factor <= 0 ||
                !Enum.TryParse(property.Name, false, out TEnum key) || !Enum.IsDefined(typeof(TEnum), key) ||
                !factors.TryAdd(key, factor))
                throw new InvalidDataException($"Invalid parameter configuration: {name} entry '{property.Name}' must be a known, unique key with a finite positive value.");
        }
        if (factors.Count != Enum.GetValues(typeof(TEnum)).Length)
            throw new InvalidDataException($"Invalid parameter configuration: {name} must define every value.");
        return new ReadOnlyDictionary<TEnum, double>(factors);
    }

    private static PlayerRatingParams ParsePlayerRating(JsonElement e)
    {
        double D(string name) => ReadDouble(e.GetProperty(name), name);
        var p = new PlayerRatingParams(D("base"), D("minimum"), D("maximum"), D("minutesMinimumScale"), D("goal"), D("goalCap"), D("assist"), D("assistCap"), D("shotOnTarget"), D("shotOnTargetCap"), D("passAccuracyTarget"), D("passAccuracyScale"), D("passAccuracyCap"), D("defensiveAction"), D("defensiveActionCap"), D("save"), D("saveCap"), D("cleanSheetGoalkeeper"), D("cleanSheetDefender"), D("cleanSheetMidfielder"), D("concededGoalGoalkeeper"), D("concededGoalDefender"), D("concededGoalMidfielder"), D("errorShot"), D("errorGoal"), D("yellowCard"), D("redCard"), D("penaltyConceded"), D("penaltyMissed"), D("win"), D("loss"));
        if (p.Minimum >= p.Maximum || p.Base < p.Minimum || p.Base > p.Maximum || p.MinutesMinimumScale < 0 || p.MinutesMinimumScale > 1 || p.All.Any(x => !double.IsFinite(x)) || new[] { p.GoalCap, p.AssistCap, p.ShotOnTargetCap, p.PassAccuracyCap, p.DefensiveActionCap, p.SaveCap }.Any(x => x < 0))
            throw new InvalidDataException("Invalid parameter configuration: playerRating coefficients must be finite, caps non-negative, and rating bounds ordered.");
        return p;
    }

    private static double ReadDouble(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Number || !element.TryGetDouble(out var value))
            throw new InvalidDataException($"Invalid parameter configuration: '{propertyName}' must be numeric.");
        return value;
    }

    private static int ReadInt32(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out var value))
            throw new InvalidDataException($"Invalid parameter configuration: '{propertyName}' must be an integer.");
        return value;
    }

    private static SquadGenerationParams ParseSquadGeneration(JsonElement element)
    {
        var profiles = new Dictionary<SquadProfile, SquadProfileBands>();
        foreach (var item in element.GetProperty("profiles").EnumerateArray())
        {
            var name = item.GetProperty("name").GetString();
            var bands = new SquadProfileBands(item.GetProperty("meanMinimum").GetDouble(),
                item.GetProperty("meanMaximum").GetDouble(), item.GetProperty("starterMinimum").GetInt32(),
                item.GetProperty("starterMaximum").GetInt32(), item.GetProperty("benchMinimum").GetInt32(),
                item.GetProperty("benchMaximum").GetInt32());
            if (!double.IsFinite(bands.MeanMinimum) || !double.IsFinite(bands.MeanMaximum) ||
                bands.MeanMinimum < 1 || bands.MeanMaximum > 99 || bands.MeanMinimum > bands.MeanMaximum ||
                bands.StarterMinimum < 1 || bands.StarterMaximum > 99 || bands.StarterMinimum > bands.StarterMaximum ||
                bands.BenchMinimum < 1 || bands.BenchMaximum > 99 || bands.BenchMinimum > bands.BenchMaximum)
                throw new InvalidDataException($"Invalid parameter configuration: invalid OVR bands for squad profile '{name}'.");
            if (!Enum.TryParse(name, false, out SquadProfile profile) || !Enum.IsDefined(typeof(SquadProfile), profile) ||
                !profiles.TryAdd(profile, bands))
                throw new InvalidDataException($"Invalid parameter configuration: unknown or duplicate squad profile '{name}'.");
        }
        if (profiles.Count != Enum.GetValues(typeof(SquadProfile)).Length)
            throw new InvalidDataException("Invalid parameter configuration: squadGeneration.profiles must define every profile.");
        var compositions = new Dictionary<int, SquadComposition>();
        foreach (var item in element.GetProperty("compositions").EnumerateArray())
        {
            var size = item.GetProperty("size").GetInt32();
            var composition = new SquadComposition(item.GetProperty("goalkeepers").GetInt32(),
                item.GetProperty("defenders").GetInt32(), item.GetProperty("midfielders").GetInt32(),
                item.GetProperty("forwards").GetInt32());
            if (size < 11 || composition.Goalkeepers < 1 || composition.Defenders < 2 ||
                composition.Midfielders < 2 || composition.Forwards < 2 ||
                composition.Goalkeepers + composition.Defenders + composition.Midfielders + composition.Forwards != size ||
                !compositions.TryAdd(size, composition))
                throw new InvalidDataException($"Invalid parameter configuration: invalid or duplicate squad composition for size {size}.");
        }
        if (compositions.Count == 0)
            throw new InvalidDataException("Invalid parameter configuration: squadGeneration.compositions must not be empty.");
        var coverage = element.GetProperty("minimumBandCoverage").GetDouble();
        var attempts = element.GetProperty("maxAttempts").GetInt32();
        var reputationShift = element.GetProperty("reputationMeanShift").GetDouble();
        var divisionShift = element.GetProperty("divisionMeanShift").GetDouble();
        var referenceReputation = element.GetProperty("referenceReputation").GetDouble();
        var referenceDivision = element.GetProperty("referenceDivisionLevel").GetInt32();
        var referenceOvr = element.GetProperty("referenceOvr").GetDouble();
        if (!double.IsFinite(coverage) || coverage is <= 0 or > 1 || attempts < 1 ||
            !double.IsFinite(reputationShift) || reputationShift < 0 || !double.IsFinite(divisionShift) || divisionShift < 0 ||
            !double.IsFinite(referenceReputation) || referenceReputation is < 1 or > 100 || referenceDivision < 1 ||
            !double.IsFinite(referenceOvr) || referenceOvr is < 1 or > 99)
            throw new InvalidDataException("Invalid parameter configuration: squad generation tuning values are invalid.");
        return new SquadGenerationParams(coverage, attempts, reputationShift, divisionShift,
            referenceReputation, referenceDivision, referenceOvr, profiles, compositions);
    }

    private static void Validate(Dto dto)
    {
        Require(!string.IsNullOrWhiteSpace(dto.Version), "version must be a non-empty string.");
        Require(dto.Fitness is not null, "fitness is required.");
        Require(dto.Morale is not null, "morale is required.");
        Require(dto.AgeRecoveryFactors is { Count: > 0 }, "ageRecoveryFactors must not be empty.");
        Require(dto.BoardConfidence is not null, "boardConfidence is required.");
        Require(dto.AttributeGeneration is not null, "attributeGeneration is required.");
        Require(dto.ExpectedPoints is not null, "expectedPoints is required.");
        Require(dto.PositionalFamiliarity is not null, "positionalFamiliarity is required.");
        Require(dto.EffectivePerformance is not null, "effectivePerformance is required.");
        Require(dto.LineupSelection is not null, "lineupSelection is required.");
        var emergency = dto.LineupSelection!.EmergencyGoalkeeper;
        Require(emergency is not null, "lineupSelection.emergencyGoalkeeper is required.");
        Require(double.IsFinite(emergency!.GoalkeepingWeight) && emergency.GoalkeepingWeight is >= 0 and <= 1 &&
            double.IsFinite(emergency.PositioningWeight) && emergency.PositioningWeight is >= 0 and <= 1,
            "lineupSelection.emergencyGoalkeeper weights must be finite and in [0,1].");
        Require(emergency.GoalkeepingWeight + emergency.PositioningWeight - 1.0 <= RoleProfiles.WeightSumTolerance &&
            1.0 - emergency.GoalkeepingWeight - emergency.PositioningWeight <= RoleProfiles.WeightSumTolerance,
            "lineupSelection.emergencyGoalkeeper weights must sum to 1.");
        Require(double.IsFinite(emergency.RatingFactor) && emergency.RatingFactor is > 0 and <= 1,
            "lineupSelection.emergencyGoalkeeper.ratingFactor must be finite and in (0,1].");

        var fitness = dto.Fitness!;
        var morale = dto.Morale!;
        var confidence = dto.BoardConfidence!;
        Require(fitness.Minimum <= fitness.Maximum, "fitness.minimum must not exceed fitness.maximum.");
        Require(InRange(fitness.PreseasonTarget, fitness.Minimum, fitness.Maximum), "fitness.preseasonTarget must be within its range.");
        Require(morale.Minimum <= morale.Maximum, "morale.minimum must not exceed morale.maximum.");
        Require(InRange(morale.Initial, morale.Minimum, morale.Maximum), "morale.initial must be within its range.");

        int? previousAge = null;
        var hasOpenEndedBand = false;
        foreach (var band in dto.AgeRecoveryFactors!)
        {
            Require(band.Factor > 0 && double.IsFinite(band.Factor), "age recovery factors must be finite and positive.");
            if (band.MaximumAge is null)
            {
                Require(!hasOpenEndedBand, "only one open-ended age band is allowed.");
                hasOpenEndedBand = true;
            }
            else
            {
                Require(!hasOpenEndedBand && (!previousAge.HasValue || band.MaximumAge > previousAge),
                    "age recovery bands must have strictly increasing maximumAge values, with any open-ended band last.");
                previousAge = band.MaximumAge;
            }
        }
        Require(dto.AgeRecoveryFactors!.Last().MaximumAge is null, "the final age recovery band must be open-ended.");

        Require(confidence.Minimum <= confidence.Maximum, "boardConfidence.minimum must not exceed its maximum.");
        Require(InRange(confidence.Initial, confidence.Minimum, confidence.Maximum), "boardConfidence.initial must be within its range.");
        Require(confidence.LeagueWeight >= 0 && double.IsFinite(confidence.LeagueWeight), "leagueWeight must be finite and non-negative.");
        Require(confidence.CupWeight >= 0 && double.IsFinite(confidence.CupWeight), "cupWeight must be finite and non-negative.");
        Require(confidence.FriendlyWeight >= 0 && double.IsFinite(confidence.FriendlyWeight), "friendlyWeight must be finite and non-negative.");
        Require(double.IsFinite(confidence.MatchChangeMinimum) && double.IsFinite(confidence.MatchChangeMaximum) &&
            confidence.MatchChangeMinimum <= confidence.MatchChangeMaximum, "board confidence match change bounds are invalid.");

        ValidateAttributeGeneration(dto.AttributeGeneration!);
        var expectedPoints = dto.ExpectedPoints!;
        Require(double.IsFinite(expectedPoints.HomeAdvantage) && expectedPoints.HomeAdvantage >= 0,
            "expectedPoints.homeAdvantage must be finite and non-negative.");
        Require(double.IsFinite(expectedPoints.ReputationScale) && expectedPoints.ReputationScale > 0,
            "expectedPoints.reputationScale must be finite and positive.");
        Require(double.IsFinite(expectedPoints.BasePoints) && expectedPoints.BasePoints >= 0,
            "expectedPoints.basePoints must be finite and non-negative.");
        Require(double.IsFinite(expectedPoints.WinPoints) && expectedPoints.WinPoints >= 0,
            "expectedPoints.winPoints must be finite and non-negative.");
        var familiarity = dto.PositionalFamiliarity!;
        Require(familiarity.Minimum is >= 0 and <= 100 && familiarity.Maximum is >= 0 and <= 100 && familiarity.Minimum <= familiarity.Maximum,
            "positionalFamiliarity bounds must be ordered within [0,100].");
        Require(familiarity.Primary >= familiarity.Minimum && familiarity.Primary <= familiarity.Maximum &&
            familiarity.SecondaryHigh >= familiarity.Minimum && familiarity.SecondaryHigh <= familiarity.Maximum &&
            familiarity.SecondaryLow >= familiarity.Minimum && familiarity.SecondaryLow <= familiarity.Maximum,
            "positional familiarity values must fit the configured bounds.");

        var performance = dto.EffectivePerformance!;
        Require(double.IsFinite(performance.FitnessNeutral) && performance.FitnessNeutral is >= 0 and <= 100,
            "effectivePerformance.fitnessNeutral must be finite and in [0,100].");
        Require(double.IsFinite(performance.FitnessDeclinePerPoint) && performance.FitnessDeclinePerPoint > 0,
            "effectivePerformance.fitnessDeclinePerPoint must be finite and positive.");
        Require(double.IsFinite(performance.FitnessMinimumFactor) && performance.FitnessMinimumFactor is > 0 and <= 1,
            "effectivePerformance.fitnessMinimumFactor must be finite and in (0,1].");
        Require(double.IsFinite(performance.MoraleBaseFactor) && performance.MoraleBaseFactor > 0,
            "effectivePerformance.moraleBaseFactor must be finite and positive.");
        Require(double.IsFinite(performance.MoraleRangeFactor) && performance.MoraleRangeFactor >= 0,
            "effectivePerformance.moraleRangeFactor must be finite and non-negative.");
        Require(double.IsFinite(performance.SoftFactorMinimum) && performance.SoftFactorMinimum > 0 &&
            double.IsFinite(performance.SoftFactorMaximum) && performance.SoftFactorMinimum <= performance.SoftFactorMaximum,
            "effectivePerformance soft factor bounds must be finite, positive, and ordered.");
        Require(double.IsFinite(performance.TotalFactorMinimum) && performance.TotalFactorMinimum > 0 &&
            double.IsFinite(performance.TotalFactorMaximum) && performance.TotalFactorMinimum <= performance.TotalFactorMaximum,
            "effectivePerformance total factor bounds must be finite, positive, and ordered.");
        Require(double.IsFinite(performance.CohesionFactor) && performance.CohesionFactor > 0 &&
            double.IsFinite(performance.RelationsFactor) && performance.RelationsFactor > 0 &&
            double.IsFinite(performance.TacticalFamiliarityFactor) && performance.TacticalFamiliarityFactor > 0 &&
            double.IsFinite(performance.CohesionFactor * performance.RelationsFactor * performance.TacticalFamiliarityFactor),
            "effectivePerformance soft factors must be finite and positive.");
    }

    private static void ValidateAttributeGeneration(AttributeGenerationDto generation)
    {
        Require(generation.Minimum == 1 && generation.Maximum == 99, "attributeGeneration bounds must be [1,99].");
        Require(generation.StandardDeviation > 0 && double.IsFinite(generation.StandardDeviation), "standardDeviation must be finite and positive.");
        Require(generation.TalentCorrelation >= 0 && double.IsFinite(generation.TalentCorrelation), "talentCorrelation must be finite and non-negative.");
        Require(generation.ReferenceDivisionLevel >= 1, "referenceDivisionLevel must be at least 1.");
        Require(InRange(generation.ReferenceMean, generation.Minimum, generation.Maximum), "referenceMean must be finite and within attribute bounds.");
        Require(generation.DivisionMeanGap > 0 && double.IsFinite(generation.DivisionMeanGap), "divisionMeanGap must be finite and positive.");
        Require(generation.PositionScale >= 0 && generation.PositionScale <= 2 && double.IsFinite(generation.PositionScale), "positionScale must be finite and in [0,2].");

        var expectedAttributes = Enum.GetValues(typeof(PlayerAttribute)).Cast<PlayerAttribute>().OrderBy(x => x).ToArray();
        Require(generation.Attributes is { Count: > 0 } && generation.Attributes.Count == expectedAttributes.Length,
            "attributeGeneration.attributes must list every PlayerAttribute exactly once.");
        var attributes = generation.Attributes!.Select(ParseAttribute).ToArray();
        Require(attributes.Distinct().Count() == attributes.Length && attributes.SequenceEqual(expectedAttributes),
            "attributeGeneration.attributes must match the PlayerAttribute enum order exactly.");

        var reputation = generation.Reputation ?? throw new InvalidDataException("Invalid parameter configuration: reputation is required.");
        Require(reputation.Minimum == 1 && reputation.Maximum == 100 && reputation.Minimum <= reputation.Maximum,
            "reputation bounds must be [1,100].");
        Require(InRange(reputation.Neutral, reputation.Minimum, reputation.Maximum), "reputation.neutral must be within its bounds.");
        Require(reputation.Scale > 0 && double.IsFinite(reputation.Scale), "reputation.scale must be finite and positive.");
        Require(reputation.MaximumShift >= 0 && double.IsFinite(reputation.MaximumShift), "reputation.maximumShift must be finite and non-negative.");
        ValidateAttributeMap(reputation.AttributeWeights, "reputation.attributeWeights", 0, 1);

        var age = generation.AgeCurve ?? throw new InvalidDataException("Invalid parameter configuration: ageCurve is required.");
        Require(age.GrowthStartAge >= 0 && age.GrowthStartAge < age.GrowthEndAge && age.GrowthEndAge <= age.DeclineStartAge &&
            age.DeclineStartAge < age.DeclineEndAge, "ageCurve ages must satisfy growthStart < growthEnd <= declineStart < declineEnd.");
        ValidateAmplitudes(age.GrowthAmplitudes, "growthAmplitudes");
        ValidateAmplitudes(age.DeclineAmplitudes, "declineAmplitudes");
        ValidateFamilyCoverage();

        var roles = Enum.GetValues(typeof(Role)).Cast<Role>().OrderBy(x => x).ToArray();
        Require(generation.PositionAffinities is { Count: > 0 } && generation.PositionAffinities.Count == roles.Length,
            "positionAffinities must contain every Role exactly once.");
        var seenRoles = new HashSet<Role>();
        foreach (var profile in generation.PositionAffinities!)
        {
            var role = ParseRole(profile.Role);
            Require(seenRoles.Add(role), $"positionAffinities contains duplicate role '{profile.Role}'.");
            Require(profile.Values is { Count: 18 }, $"position affinity '{profile.Role}' must contain 18 values.");
            foreach (var value in profile.Values!)
                Require(double.IsFinite(value) && (value == -0.5 || value == 0 || value == 0.5 || value == 1),
                    $"position affinity '{profile.Role}' contains an invalid value.");
        }
        Require(seenRoles.SetEquals(roles), "positionAffinities must cover every Role exactly once.");
    }

    private static void ValidateFamilyCoverage()
    {
        var enumAttributes = Enum.GetValues(typeof(PlayerAttribute)).Cast<PlayerAttribute>().ToHashSet();
        Require(AttributeFamilies.Count == enumAttributes.Count && AttributeFamilies.Keys.ToHashSet().SetEquals(enumAttributes),
            "attribute family mapping must cover every PlayerAttribute exactly once.");
        Require(Enum.GetValues(typeof(AttributeFamily)).Cast<AttributeFamily>().All(family => AttributeFamilies.Values.Contains(family)),
            "attribute family mapping must include Technical, Mental, and Physical.");
    }

    private static void ValidateAmplitudes(AmplitudesDto? amplitudes, string name)
    {
        Require(amplitudes is not null, $"ageCurve.{name} is required.");
        Require(amplitudes!.Technical >= 0 && amplitudes.Technical <= 2 && double.IsFinite(amplitudes.Technical) &&
            amplitudes.Mental >= 0 && amplitudes.Mental <= 2 && double.IsFinite(amplitudes.Mental) &&
            amplitudes.Physical >= 0 && amplitudes.Physical <= 2 && double.IsFinite(amplitudes.Physical),
            $"ageCurve.{name} values must be finite and in [0,2].");
    }

    private static void ValidateAttributeMap(Dictionary<string, double>? map, string name, double minimum, double maximum)
    {
        Require(map is not null, $"{name} is required.");
        var parsed = map!.Select(pair => (PlayerAttribute: ParseAttribute(pair.Key), pair.Value)).ToArray();
        Require(parsed.Length == Enum.GetValues(typeof(PlayerAttribute)).Length && parsed.Select(x => x.PlayerAttribute).Distinct().Count() == parsed.Length,
            $"{name} must contain every PlayerAttribute exactly once.");
        foreach (var value in parsed)
            Require(double.IsFinite(value.Value) && value.Value >= minimum && value.Value <= maximum,
                $"{name} values must be finite and in [{minimum},{maximum}].");
    }

    private static IReadOnlyDictionary<PlayerAttribute, double> ToAttributeMap(Dictionary<string, double> source) =>
        new ReadOnlyDictionary<PlayerAttribute, double>(source.ToDictionary(x => ParseAttribute(x.Key), x => x.Value));

    private static PlayerAttribute ParseAttribute(string? name)
    {
        if (name is null || !Enum.TryParse(name, false, out PlayerAttribute attribute) || Enum.GetName(typeof(PlayerAttribute), attribute) != name)
            throw new InvalidDataException($"Invalid parameter configuration: unknown attribute '{name}'.");
        return attribute;
    }

    private static Role ParseRole(string? name)
    {
        if (name is null || !Enum.TryParse(name, false, out Role role) || Enum.GetName(typeof(Role), role) != name)
            throw new InvalidDataException($"Invalid parameter configuration: unknown role '{name}'.");
        return role;
    }

    private static AttributeFamilyAmplitudes ToAmplitudes(AmplitudesDto value) =>
        new(value.Technical, value.Mental, value.Physical);

    private static bool InRange(double value, double minimum, double maximum) =>
        double.IsFinite(value) && value >= minimum && value <= maximum;

    private static void EnsureRequiredProperties(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid parameter configuration: expected an object.");
        foreach (var name in names)
            if (!element.TryGetProperty(name, out _))
                throw new InvalidDataException($"Invalid parameter configuration: required property '{name}' is missing.");
    }

    private static void EnsureExactProperties(JsonElement element, string path, params string[] names)
    {
        EnsureRequiredProperties(element, names);
        RejectUnknownProperties(element, path, names);
    }

    private static void RejectUnknownProperties(JsonElement element, string path, params string[] allowed)
    {
        foreach (var property in element.EnumerateObject())
            if (Array.IndexOf(allowed, property.Name) < 0)
                throw new InvalidDataException($"Invalid parameter configuration: unknown property '{path}.{property.Name}'.");
    }

    private static void RejectDuplicateProperties(JsonElement element, string path)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                    throw new InvalidDataException($"Invalid parameter configuration: duplicate property '{property.Name}' at {path}.");
                RejectDuplicateProperties(property.Value, path + "." + property.Name);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var item in element.EnumerateArray()) RejectDuplicateProperties(item, path + "[" + index++ + "]");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException($"Invalid parameter configuration: {message}");
    }

    private sealed class Dto
    {
        public string? Version { get; set; }
        public FitnessDto? Fitness { get; set; }
        public MoraleDto? Morale { get; set; }
        public List<AgeRecoveryDto>? AgeRecoveryFactors { get; set; }
        public BoardConfidenceDto? BoardConfidence { get; set; }
        public AttributeGenerationDto? AttributeGeneration { get; set; }
        public JsonElement SquadGeneration { get; set; }
        public JsonElement WorldGeneration { get; set; }
        public ExpectedPointsDto? ExpectedPoints { get; set; }
        public PositionalFamiliarityDto? PositionalFamiliarity { get; set; }
        public LineupSelectionDto? LineupSelection { get; set; }
        public EffectivePerformanceDto? EffectivePerformance { get; set; }
        public JsonElement MatchSimulation { get; set; }
        public JsonElement Injuries { get; set; }
        public JsonElement TacticalAi { get; set; }
    }

    private sealed class FitnessDto { public double Minimum { get; set; } public double Maximum { get; set; } public double PreseasonTarget { get; set; } }
    private sealed class MoraleDto { public double Minimum { get; set; } public double Maximum { get; set; } public int Initial { get; set; } }
    private sealed class AgeRecoveryDto { public int? MaximumAge { get; set; } public double Factor { get; set; } }
    private sealed class BoardConfidenceDto
    {
        public double Minimum { get; set; }
        public double Maximum { get; set; }
        public double Initial { get; set; }
        public double LeagueWeight { get; set; }
        public double CupWeight { get; set; }
        public double FriendlyWeight { get; set; }
        public double MatchChangeMinimum { get; set; }
        public double MatchChangeMaximum { get; set; }
    }
    private sealed class ExpectedPointsDto
    {
        public double HomeAdvantage { get; set; }
        public double ReputationScale { get; set; }
        public double BasePoints { get; set; }
        public double WinPoints { get; set; }
    }
    private sealed class PositionalFamiliarityDto
    {
        public int Minimum { get; set; }
        public int Maximum { get; set; }
        public int Primary { get; set; }
        public int SecondaryHigh { get; set; }
        public int SecondaryLow { get; set; }
    }
    private sealed class LineupSelectionDto
    {
        public double OvrWeight { get; set; }
        public double FamiliarityWeight { get; set; }
        public double FitnessWeight { get; set; }
        public double MoraleWeight { get; set; }
        public double RecentLoadWeight { get; set; }
        public EmergencyGoalkeeperDto? EmergencyGoalkeeper { get; set; }
    }
    private sealed class EmergencyGoalkeeperDto
    {
        public double GoalkeepingWeight { get; set; }
        public double PositioningWeight { get; set; }
        public double RatingFactor { get; set; }
    }
    private sealed class EffectivePerformanceDto
    {
        public double FitnessNeutral { get; set; }
        public double FitnessDeclinePerPoint { get; set; }
        public double FitnessMinimumFactor { get; set; }
        public double MoraleBaseFactor { get; set; }
        public double MoraleRangeFactor { get; set; }
        public double SoftFactorMinimum { get; set; }
        public double SoftFactorMaximum { get; set; }
        public double TotalFactorMinimum { get; set; }
        public double TotalFactorMaximum { get; set; }
        public double CohesionFactor { get; set; }
        public double RelationsFactor { get; set; }
        public double TacticalFamiliarityFactor { get; set; }
    }
    private sealed class AttributeGenerationDto
    {
        public int Minimum { get; set; }
        public int Maximum { get; set; }
        public double StandardDeviation { get; set; }
        public double TalentCorrelation { get; set; }
        public int ReferenceDivisionLevel { get; set; }
        public double ReferenceMean { get; set; }
        public double DivisionMeanGap { get; set; }
        public ReputationDto? Reputation { get; set; }
        public AgeCurveDto? AgeCurve { get; set; }
        public double PositionScale { get; set; }
        public List<string>? Attributes { get; set; }
        public List<PositionAffinityDto>? PositionAffinities { get; set; }
    }
    private sealed class ReputationDto
    {
        public double Minimum { get; set; }
        public double Maximum { get; set; }
        public double Neutral { get; set; }
        public double Scale { get; set; }
        public double MaximumShift { get; set; }
        public Dictionary<string, double>? AttributeWeights { get; set; }
    }
    private sealed class AgeCurveDto
    {
        public int GrowthStartAge { get; set; }
        public int GrowthEndAge { get; set; }
        public int DeclineStartAge { get; set; }
        public int DeclineEndAge { get; set; }
        public AmplitudesDto? GrowthAmplitudes { get; set; }
        public AmplitudesDto? DeclineAmplitudes { get; set; }
    }
    private sealed class AmplitudesDto { public double Technical { get; set; } public double Mental { get; set; } public double Physical { get; set; } }
    private sealed class PositionAffinityDto { public string? Role { get; set; } public List<double>? Values { get; set; } }
}

public enum AttributeFamily { Technical, Mental, Physical }
public sealed class SquadGenerationParams
{
    internal SquadGenerationParams(double minimumBandCoverage, int maxAttempts, double reputationMeanShift,
        double divisionMeanShift, double referenceReputation, int referenceDivisionLevel, double referenceOvr,
        IReadOnlyDictionary<SquadProfile, SquadProfileBands> profiles, IReadOnlyDictionary<int, SquadComposition> compositions)
    { MinimumBandCoverage = minimumBandCoverage; MaxAttempts = maxAttempts; ReputationMeanShift = reputationMeanShift; DivisionMeanShift = divisionMeanShift; ReferenceReputation = referenceReputation; ReferenceDivisionLevel = referenceDivisionLevel; ReferenceOvr = referenceOvr; Profiles = new ReadOnlyDictionary<SquadProfile, SquadProfileBands>(new Dictionary<SquadProfile, SquadProfileBands>(profiles)); Compositions = new ReadOnlyDictionary<int, SquadComposition>(new Dictionary<int, SquadComposition>(compositions)); }
    public double MinimumBandCoverage { get; }
    public int MaxAttempts { get; }
    public double ReputationMeanShift { get; }
    public double DivisionMeanShift { get; }
    public double ReferenceReputation { get; }
    public int ReferenceDivisionLevel { get; }
    public double ReferenceOvr { get; }
    public IReadOnlyDictionary<SquadProfile, SquadProfileBands> Profiles { get; }
    public IReadOnlyDictionary<int, SquadComposition> Compositions { get; }
}
public sealed class SquadComposition
{
    internal SquadComposition(int goalkeepers, int defenders, int midfielders, int forwards)
    { Goalkeepers = goalkeepers; Defenders = defenders; Midfielders = midfielders; Forwards = forwards; }
    public int Goalkeepers { get; }
    public int Defenders { get; }
    public int Midfielders { get; }
    public int Forwards { get; }
}
public sealed class SquadProfileBands
{
    internal SquadProfileBands(double meanMinimum, double meanMaximum, int starterMinimum, int starterMaximum, int benchMinimum, int benchMaximum)
    { MeanMinimum = meanMinimum; MeanMaximum = meanMaximum; StarterMinimum = starterMinimum; StarterMaximum = starterMaximum; BenchMinimum = benchMinimum; BenchMaximum = benchMaximum; }
    public double MeanMinimum { get; }
    public double MeanMaximum { get; }
    public int StarterMinimum { get; }
    public int StarterMaximum { get; }
    public int BenchMinimum { get; }
    public int BenchMaximum { get; }
}

/// <summary>Injury parameters (GDD 22.1 and 3.2). Every value is provisional and uncalibrated.</summary>
public sealed class InjuryParams
{
    internal InjuryParams(double maxDailyProbability, double fatigueThreshold, double fatigueSlopePerPoint,
        double lesSlopePerPoint, int lesNeutral,
        double lesMultiplierMinimum, double lesMultiplierMaximum, double amateurDifficultyMultiplier,
        double professionalDifficultyMultiplier, double eliteRealisticDifficultyMultiplier,
        int maximumRecoveryDays, int touchingMaximumDays, double matchBaseProbability,
        double matchFitnessRiskPerPoint, double matchContactRiskPerPoint, double matchPressureRisk,
        double matchStaminaRiskReductionPerPoint, double matchMinimumProbability, double matchMaximumProbability,
        int matchHighContactThreshold, int matchMaximumDaysHighContact, int matchMaximumDaysLowContact)
    {
        MaxDailyProbability = maxDailyProbability; FatigueThreshold = fatigueThreshold;
        FatigueSlopePerPoint = fatigueSlopePerPoint; LesSlopePerPoint = lesSlopePerPoint; LesNeutral = lesNeutral;
        LesMultiplierMinimum = lesMultiplierMinimum; LesMultiplierMaximum = lesMultiplierMaximum;
        AmateurDifficultyMultiplier = amateurDifficultyMultiplier;
        ProfessionalDifficultyMultiplier = professionalDifficultyMultiplier;
        EliteRealisticDifficultyMultiplier = eliteRealisticDifficultyMultiplier;
        MaximumRecoveryDays = maximumRecoveryDays; TouchingMaximumDays = touchingMaximumDays;
        MatchBaseProbability = matchBaseProbability; MatchFitnessRiskPerPoint = matchFitnessRiskPerPoint;
        MatchContactRiskPerPoint = matchContactRiskPerPoint; MatchPressureRisk = matchPressureRisk;
        MatchStaminaRiskReductionPerPoint = matchStaminaRiskReductionPerPoint;
        MatchMinimumProbability = matchMinimumProbability; MatchMaximumProbability = matchMaximumProbability;
        MatchHighContactThreshold = matchHighContactThreshold;
        MatchMaximumDaysHighContact = matchMaximumDaysHighContact; MatchMaximumDaysLowContact = matchMaximumDaysLowContact;
    }
    /// <summary>Daily risk ceiling, in the open interval (0,1): injury is never certain.</summary>
    public double MaxDailyProbability { get; }
    /// <summary>FIT at or above which the fatigue multiplier is neutral (1.0).</summary>
    public double FatigueThreshold { get; }
    /// <summary>Fatigue multiplier added per FIT point below the threshold.</summary>
    public double FatigueSlopePerPoint { get; }
    public double LesSlopePerPoint { get; }
    public int LesNeutral { get; }
    public double LesMultiplierMinimum { get; }
    public double LesMultiplierMaximum { get; }
    public double AmateurDifficultyMultiplier { get; }
    public double ProfessionalDifficultyMultiplier { get; }
    public double EliteRealisticDifficultyMultiplier { get; }
    /// <summary>Longest recovery a stored injury state may carry, in calendar days.</summary>
    public int MaximumRecoveryDays { get; }
    /// <summary>Injuries lasting at most this many days are Tocando; longer ones are Lesionado.</summary>
    public int TouchingMaximumDays { get; }
    public double MatchBaseProbability { get; }
    public double MatchFitnessRiskPerPoint { get; }
    public double MatchContactRiskPerPoint { get; }
    public double MatchPressureRisk { get; }
    public double MatchStaminaRiskReductionPerPoint { get; }
    public double MatchMinimumProbability { get; }
    public double MatchMaximumProbability { get; }
    /// <summary>Contact roll at or above which the longer recovery range applies.</summary>
    public int MatchHighContactThreshold { get; }
    /// <summary>Inclusive longest recovery, in days, of a match injury with high contact.</summary>
    public int MatchMaximumDaysHighContact { get; }
    /// <summary>Inclusive longest recovery, in days, of a match injury below the contact threshold.</summary>
    public int MatchMaximumDaysLowContact { get; }
}
/// <summary>Score-reaction and formation-choice parameters of the tactical AI (GDD 21). Provisional, uncalibrated.</summary>
public sealed class TacticalAiParams
{
    internal TacticalAiParams(int firstReactionMinute, int secondReactionMinute, int raiseWhenLosingMinimumAggression,
        int lowerWhenWinningMaximumAggression, int doublePressingMinimumAggression, int losingMentalityStepFirst,
        int losingMentalityStepSecond, int losingPressingStep, int losingPressingStepAggressive, int winningMentalityStep,
        int winningPressingStep, double defaultFormationSuitability, InitialTacticsParams initialTactics,
        ClubTacticalProfileParams clubProfiles)
    {
        FirstReactionMinute = firstReactionMinute; SecondReactionMinute = secondReactionMinute;
        RaiseWhenLosingMinimumAggression = raiseWhenLosingMinimumAggression;
        LowerWhenWinningMaximumAggression = lowerWhenWinningMaximumAggression;
        DoublePressingMinimumAggression = doublePressingMinimumAggression;
        LosingMentalityStepFirst = losingMentalityStepFirst; LosingMentalityStepSecond = losingMentalityStepSecond;
        LosingPressingStep = losingPressingStep; LosingPressingStepAggressive = losingPressingStepAggressive;
        WinningMentalityStep = winningMentalityStep; WinningPressingStep = winningPressingStep;
        DefaultFormationSuitability = defaultFormationSuitability;
        InitialTactics = initialTactics;
        ClubProfiles = clubProfiles;
    }
    /// <summary>Minute of the first score check; the planner evaluates the score only here and at <see cref="SecondReactionMinute"/>.</summary>
    public int FirstReactionMinute { get; }
    public int SecondReactionMinute { get; }
    /// <summary>A losing manager with aggression at or above this value raises mentality and pressing.</summary>
    public int RaiseWhenLosingMinimumAggression { get; }
    /// <summary>A winning manager with aggression at or below this value lowers mentality and pressing.</summary>
    public int LowerWhenWinningMaximumAggression { get; }
    /// <summary>A losing manager with aggression at or above this value uses <see cref="LosingPressingStepAggressive"/>.</summary>
    public int DoublePressingMinimumAggression { get; }
    public int LosingMentalityStepFirst { get; }
    public int LosingMentalityStepSecond { get; }
    public int LosingPressingStep { get; }
    public int LosingPressingStepAggressive { get; }
    public int WinningMentalityStep { get; }
    public int WinningPressingStep { get; }
    /// <summary>Suitability assumed for an unlocked formation missing from the suitability table.</summary>
    public double DefaultFormationSuitability { get; }
    /// <summary>Initial-tactics rule by manager profile (GDD 21, "Initial tactics").</summary>
    public InitialTacticsParams InitialTactics { get; }
    /// <summary>Base tactical profile per club squad profile and the per-club hash variation range (GDD 21).</summary>
    public ClubTacticalProfileParams ClubProfiles { get; }
}

/// <summary>Provisional, uncalibrated base aggression/directness per club profile plus the maximum per-club deterministic offset.</summary>
public sealed class ClubTacticalProfileParams
{
    internal ClubTacticalProfileParams(int variationRange, IReadOnlyDictionary<SquadProfile, ClubTacticalBase> profiles)
    {
        VariationRange = variationRange;
        var copy = new SortedDictionary<SquadProfile, ClubTacticalBase>();
        foreach (var pair in profiles) copy.Add(pair.Key, pair.Value);
        Profiles = new System.Collections.ObjectModel.ReadOnlyDictionary<SquadProfile, ClubTacticalBase>(copy);
    }
    /// <summary>Inclusive maximum absolute offset applied to each base value.</summary>
    public int VariationRange { get; }
    public IReadOnlyDictionary<SquadProfile, ClubTacticalBase> Profiles { get; }
}

public sealed class ClubTacticalBase
{
    internal ClubTacticalBase(int aggression, int directness) { Aggression = aggression; Directness = directness; }
    public int Aggression { get; }
    public int Directness { get; }
}

/// <summary>
/// Thresholds of the initial-tactics rule. Provisional, uncalibrated. The attacking index is
/// aggression + venue bonus + clamp(<see cref="IndexPerOvrPoint"/> x OVR difference, +-<see cref="IndexOvrTermCap"/>).
/// </summary>
public sealed class InitialTacticsParams
{
    internal InitialTacticsParams(double homeIndexBonus, double awayIndexBonus, double indexPerOvrPoint, double indexOvrTermCap,
        double mentalityDefensiveBelow, double mentalityAttackingFrom, double pressingMediumFrom, double pressingHighFrom,
        double pressingGegenpressingFrom, double directnessPerOvrPoint, double directnessOvrTermCap, double passingShortFrom,
        double passingMixedFrom, double passingDirectFrom, double passingLongFrom, double widthWideFromOvrDifference,
        double widthNarrowAtOrBelowOvrDifference)
    {
        HomeIndexBonus = homeIndexBonus; AwayIndexBonus = awayIndexBonus;
        IndexPerOvrPoint = indexPerOvrPoint; IndexOvrTermCap = indexOvrTermCap;
        MentalityDefensiveBelow = mentalityDefensiveBelow; MentalityAttackingFrom = mentalityAttackingFrom;
        PressingMediumFrom = pressingMediumFrom; PressingHighFrom = pressingHighFrom;
        PressingGegenpressingFrom = pressingGegenpressingFrom;
        DirectnessPerOvrPoint = directnessPerOvrPoint; DirectnessOvrTermCap = directnessOvrTermCap;
        PassingShortFrom = passingShortFrom; PassingMixedFrom = passingMixedFrom;
        PassingDirectFrom = passingDirectFrom; PassingLongFrom = passingLongFrom;
        WidthWideFromOvrDifference = widthWideFromOvrDifference;
        WidthNarrowAtOrBelowOvrDifference = widthNarrowAtOrBelowOvrDifference;
    }
    public double HomeIndexBonus { get; }
    public double AwayIndexBonus { get; }
    public double IndexPerOvrPoint { get; }
    public double IndexOvrTermCap { get; }
    /// <summary>Attacking index strictly below this value gives Defensive mentality.</summary>
    public double MentalityDefensiveBelow { get; }
    /// <summary>Attacking index at or above this value gives Attacking mentality.</summary>
    public double MentalityAttackingFrom { get; }
    public double PressingMediumFrom { get; }
    public double PressingHighFrom { get; }
    public double PressingGegenpressingFrom { get; }
    public double DirectnessPerOvrPoint { get; }
    public double DirectnessOvrTermCap { get; }
    /// <summary>Directness index below <see cref="PassingShortFrom"/> gives VeryShort passing.</summary>
    public double PassingShortFrom { get; }
    public double PassingMixedFrom { get; }
    public double PassingDirectFrom { get; }
    public double PassingLongFrom { get; }
    /// <summary>OVR difference at or above this value gives Wide width.</summary>
    public double WidthWideFromOvrDifference { get; }
    /// <summary>OVR difference at or below this value gives Narrow width.</summary>
    public double WidthNarrowAtOrBelowOvrDifference { get; }
}

/// <summary>Versioned world-generation inputs: identity, squad size, club budgets and contract ranges (GDD 20.7-20.8).</summary>
public sealed class WorldGenerationParams
{
    internal WorldGenerationParams(string generatorVersion, int squadSize, string country, string nationality,
        ClubGenerationParameters clubGeneration, ContractGenerationParams contracts, double concentrationWarningThreshold)
    {
        GeneratorVersion = generatorVersion; SquadSize = squadSize; Country = country; Nationality = nationality;
        ClubGeneration = clubGeneration; Contracts = contracts; ConcentrationWarningThreshold = concentrationWarningThreshold;
    }
    public string GeneratorVersion { get; }
    public int SquadSize { get; }
    public string Country { get; }
    public string Nationality { get; }
    public ClubGenerationParameters ClubGeneration { get; }
    public ContractGenerationParams Contracts { get; }
    public double ConcentrationWarningThreshold { get; }
}

/// <summary>Inclusive ranges for the contract terms drawn for generated players.</summary>
public sealed class ContractGenerationParams
{
    internal ContractGenerationParams(int durationMinimum, int durationMaximum, int weeklyWageMinimum, int weeklyWageMaximum,
        int signingBonusMaximum, int goalBonusMaximum, int cleanSheetBonusMaximum)
    {
        if (durationMinimum < 1 || durationMaximum > 5 || durationMinimum > durationMaximum)
            throw new InvalidDataException("Invalid parameter configuration: contract duration must be an ordered range within [1,5] years.");
        if (weeklyWageMinimum < 0 || weeklyWageMaximum < weeklyWageMinimum || weeklyWageMaximum == int.MaxValue)
            throw new InvalidDataException("Invalid parameter configuration: contract weekly wage must be a non-negative ordered range.");
        if (signingBonusMaximum < 0 || signingBonusMaximum == int.MaxValue || goalBonusMaximum < 0 || goalBonusMaximum == int.MaxValue ||
            cleanSheetBonusMaximum < 0 || cleanSheetBonusMaximum == int.MaxValue)
            throw new InvalidDataException("Invalid parameter configuration: contract bonus maximums must be non-negative.");
        DurationMinimum = durationMinimum; DurationMaximum = durationMaximum;
        WeeklyWageMinimum = weeklyWageMinimum; WeeklyWageMaximum = weeklyWageMaximum;
        SigningBonusMaximum = signingBonusMaximum; GoalBonusMaximum = goalBonusMaximum; CleanSheetBonusMaximum = cleanSheetBonusMaximum;
    }
    public int DurationMinimum { get; }
    public int DurationMaximum { get; }
    public int WeeklyWageMinimum { get; }
    public int WeeklyWageMaximum { get; }
    public int SigningBonusMaximum { get; }
    public int GoalBonusMaximum { get; }
    public int CleanSheetBonusMaximum { get; }
}

public sealed class FitnessParams
{
    internal FitnessParams(double minimum, double maximum, double preseasonTarget) { Minimum = minimum; Maximum = maximum; PreseasonTarget = preseasonTarget; }
    public double Minimum { get; }
    public double Maximum { get; }
    public double PreseasonTarget { get; }
}
public sealed class MoraleParams
{
    internal MoraleParams(double minimum, double maximum, int initial) { Minimum = minimum; Maximum = maximum; Initial = initial; }
    public double Minimum { get; }
    public double Maximum { get; }
    /// <summary>Morale of every player of a newly generated world.</summary>
    public int Initial { get; }
}
public sealed class AgeRecoveryFactor
{
    internal AgeRecoveryFactor(int? maximumAge, double factor) { MaximumAge = maximumAge; Factor = factor; }
    public int? MaximumAge { get; }
    public double Factor { get; }
}
public sealed class BoardConfidenceParams
{
    internal BoardConfidenceParams(double minimum, double maximum, double initial, double leagueWeight, double cupWeight,
        double friendlyWeight, double matchChangeMinimum, double matchChangeMaximum)
    {
        Minimum = minimum; Maximum = maximum; Initial = initial; LeagueWeight = leagueWeight; CupWeight = cupWeight;
        FriendlyWeight = friendlyWeight; MatchChangeMinimum = matchChangeMinimum; MatchChangeMaximum = matchChangeMaximum;
    }
    public double Minimum { get; }
    public double Maximum { get; }
    public double Initial { get; }
    public double LeagueWeight { get; }
    public double CupWeight { get; }
    public double FriendlyWeight { get; }
    public double MatchChangeMinimum { get; }
    public double MatchChangeMaximum { get; }
}
public sealed class ExpectedPointsParams
{
    internal ExpectedPointsParams(double homeAdvantage, double reputationScale, double basePoints, double winPoints)
    { HomeAdvantage = homeAdvantage; ReputationScale = reputationScale; BasePoints = basePoints; WinPoints = winPoints; }
    public double HomeAdvantage { get; }
    public double ReputationScale { get; }
    public double BasePoints { get; }
    public double WinPoints { get; }
}
public sealed class PositionalFamiliarityParams
{
    internal PositionalFamiliarityParams(int minimum, int maximum, int primary, int secondaryHigh, int secondaryLow)
    { Minimum = minimum; Maximum = maximum; Primary = primary; SecondaryHigh = secondaryHigh; SecondaryLow = secondaryLow; }
    public int Minimum { get; }
    public int Maximum { get; }
    public int Primary { get; }
    public int SecondaryHigh { get; }
    public int SecondaryLow { get; }
}
public sealed class EffectivePerformanceParams
{
    internal EffectivePerformanceParams(double fitnessNeutral, double fitnessDeclinePerPoint,
        double fitnessMinimumFactor, double moraleBaseFactor, double moraleRangeFactor,
        double softFactorMinimum, double softFactorMaximum, double totalFactorMinimum,
        double totalFactorMaximum, double cohesionFactor, double relationsFactor,
        double tacticalFamiliarityFactor)
    {
        FitnessNeutral = fitnessNeutral; FitnessDeclinePerPoint = fitnessDeclinePerPoint;
        FitnessMinimumFactor = fitnessMinimumFactor; MoraleBaseFactor = moraleBaseFactor;
        MoraleRangeFactor = moraleRangeFactor; SoftFactorMinimum = softFactorMinimum;
        SoftFactorMaximum = softFactorMaximum; TotalFactorMinimum = totalFactorMinimum;
        TotalFactorMaximum = totalFactorMaximum; CohesionFactor = cohesionFactor;
        RelationsFactor = relationsFactor; TacticalFamiliarityFactor = tacticalFamiliarityFactor;
    }
    public double FitnessNeutral { get; }
    public double FitnessDeclinePerPoint { get; }
    public double FitnessMinimumFactor { get; }
    public double MoraleBaseFactor { get; }
    public double MoraleRangeFactor { get; }
    public double SoftFactorMinimum { get; }
    public double SoftFactorMaximum { get; }
    public double TotalFactorMinimum { get; }
    public double TotalFactorMaximum { get; }
    public double CohesionFactor { get; }
    public double RelationsFactor { get; }
    public double TacticalFamiliarityFactor { get; }
}
public sealed class MatchSimulationParams
{
    internal MatchSimulationParams(double addedTimeMinutesPerGoal, double addedTimeMinutesPerInjury,
        double addedTimeMinutesPerSubstitution, double addedTimeMinutesPerOtherEvent,
        int maximumAddedTimeMinutesPerHalf, double fitnessIntensity, double emergencyGoalkeeperSaveFactor,
        IReadOnlyDictionary<PassingStyle, double> passingStyleMultipliers,
        double goalAttributeEffectPerPoint, double goalModifierMinimum, double goalModifierMaximum, PlayerRatingParams playerRating,
        ShotCreationParams shotCreation, ExpectedGoalsParams expectedGoals, ShotResolutionParams shotResolution,
        IReadOnlyDictionary<TeamWidth, double> widthFactors, TacticalTensionParams tacticalTension)
    {
        ShotCreation = shotCreation;
        ExpectedGoals = expectedGoals;
        ShotResolution = shotResolution;
        WidthFactors = widthFactors;
        TacticalTension = tacticalTension;
        AddedTimeMinutesPerGoal = addedTimeMinutesPerGoal;
        AddedTimeMinutesPerInjury = addedTimeMinutesPerInjury;
        AddedTimeMinutesPerSubstitution = addedTimeMinutesPerSubstitution;
        AddedTimeMinutesPerOtherEvent = addedTimeMinutesPerOtherEvent;
        MaximumAddedTimeMinutesPerHalf = maximumAddedTimeMinutesPerHalf;
        FitnessIntensity = fitnessIntensity;
        EmergencyGoalkeeperSaveFactor = emergencyGoalkeeperSaveFactor;
        PassingStyleMultipliers = passingStyleMultipliers;
        GoalAttributeEffectPerPoint = goalAttributeEffectPerPoint;
        GoalModifierMinimum = goalModifierMinimum;
        GoalModifierMaximum = goalModifierMaximum;
        PlayerRating = playerRating;
    }

    public double AddedTimeMinutesPerGoal { get; }
    public double AddedTimeMinutesPerInjury { get; }
    public double AddedTimeMinutesPerSubstitution { get; }
    public double AddedTimeMinutesPerOtherEvent { get; }
    public int MaximumAddedTimeMinutesPerHalf { get; }
    public double FitnessIntensity { get; }
    /// <summary>Multiplier on Goalkeeping and Agility of an outfield player playing in goal during a match (GDD 10.9, 25).</summary>
    public double EmergencyGoalkeeperSaveFactor { get; }
    public IReadOnlyDictionary<PassingStyle, double> PassingStyleMultipliers { get; }
    /// <summary>Modifier change per attribute point from the neutral value 50.</summary>
    public double GoalAttributeEffectPerPoint { get; }
    public double GoalModifierMinimum { get; }
    public double GoalModifierMaximum { get; }
    public PlayerRatingParams PlayerRating { get; }
    public ShotCreationParams ShotCreation { get; }
    public ExpectedGoalsParams ExpectedGoals { get; }
    public ShotResolutionParams ShotResolution { get; }
    /// <summary>Multiplier applied to a formation point's lateral offset from the pitch centre (GDD 6.3).</summary>
    public IReadOnlyDictionary<TeamWidth, double> WidthFactors { get; }
    public TacticalTensionParams TacticalTension { get; }
}

/// <summary>Pre-finisher expected-goals model parameters (GDD 10.5).</summary>
public sealed class ExpectedGoalsParams
{
    internal ExpectedGoalsParams(double scale, double distanceDecayMetres, double angleBaseFactor,
        double angleCosineWeight, double pressureWeight, double minimum, double maximum,
        IReadOnlyDictionary<ShotAssistType, double> assistFactors,
        IReadOnlyDictionary<ShotSituation, double> situationFactors)
    {
        Scale = scale; DistanceDecayMetres = distanceDecayMetres; AngleBaseFactor = angleBaseFactor;
        AngleCosineWeight = angleCosineWeight; PressureWeight = pressureWeight; Minimum = minimum; Maximum = maximum;
        AssistFactors = assistFactors; SituationFactors = situationFactors;
    }

    public double Scale { get; }
    public double DistanceDecayMetres { get; }
    public double AngleBaseFactor { get; }
    public double AngleCosineWeight { get; }
    public double PressureWeight { get; }
    public double Minimum { get; }
    public double Maximum { get; }
    public IReadOnlyDictionary<ShotAssistType, double> AssistFactors { get; }
    public IReadOnlyDictionary<ShotSituation, double> SituationFactors { get; }
}

/// <summary>Shot geometry, clear-chance, on-target and own-goal parameters used by the matchday simulator (GDD 10.5).</summary>
public sealed class ShotResolutionParams
{
    internal ShotResolutionParams(double distanceBaseMetres, double distancePerPitchUnit,
        double distanceRandomRangeMetres, double distanceMinimumMetres, double angleRandomRangeDegrees,
        double clearChanceThreshold, double onTargetBase, double onTargetXgWeight, double onTargetFinishingWeight,
        double onTargetMinimum, double onTargetMaximum, double ownGoalProbability)
    {
        DistanceBaseMetres = distanceBaseMetres; DistancePerPitchUnit = distancePerPitchUnit;
        DistanceRandomRangeMetres = distanceRandomRangeMetres; DistanceMinimumMetres = distanceMinimumMetres;
        AngleRandomRangeDegrees = angleRandomRangeDegrees; ClearChanceThreshold = clearChanceThreshold;
        OnTargetBase = onTargetBase; OnTargetXgWeight = onTargetXgWeight;
        OnTargetFinishingWeight = onTargetFinishingWeight; OnTargetMinimum = onTargetMinimum;
        OnTargetMaximum = onTargetMaximum; OwnGoalProbability = ownGoalProbability;
    }

    public double DistanceBaseMetres { get; }
    public double DistancePerPitchUnit { get; }
    public double DistanceRandomRangeMetres { get; }
    public double DistanceMinimumMetres { get; }
    public double AngleRandomRangeDegrees { get; }
    public double ClearChanceThreshold { get; }
    public double OnTargetBase { get; }
    public double OnTargetXgWeight { get; }
    public double OnTargetFinishingWeight { get; }
    public double OnTargetMinimum { get; }
    public double OnTargetMaximum { get; }
    public double OwnGoalProbability { get; }
}

/// <summary>Slice tactical-incompatibility parameters (GDD 6.4); penalties and bonuses are positive magnitudes.</summary>
public sealed class TacticalTensionParams
{
    internal TacticalTensionParams(double effectCap, double i1Severity, double i1PressureEffectivenessPenalty,
        double i1RivalCentralProgressionBonus, double i2Severity, double i2BacklineCoveragePenalty,
        double i2RivalThroughPassBonus)
    {
        EffectCap = effectCap; I1Severity = i1Severity;
        I1PressureEffectivenessPenalty = i1PressureEffectivenessPenalty;
        I1RivalCentralProgressionBonus = i1RivalCentralProgressionBonus; I2Severity = i2Severity;
        I2BacklineCoveragePenalty = i2BacklineCoveragePenalty; I2RivalThroughPassBonus = i2RivalThroughPassBonus;
    }

    public double EffectCap { get; }
    public double I1Severity { get; }
    public double I1PressureEffectivenessPenalty { get; }
    public double I1RivalCentralProgressionBonus { get; }
    public double I2Severity { get; }
    public double I2BacklineCoveragePenalty { get; }
    public double I2RivalThroughPassBonus { get; }
}

/// <summary>Shot-creation parameters for GDD 10.5 (legacy V14-R threshold and V10_11 odds model) and 10.2 venue.</summary>
public sealed class ShotCreationParams
{
    internal ShotCreationParams(double legacyThreshold, double legacyThresholdVariability, double baseShotProbability,
        double progressionExponent, double progressionLogCap, double venueProgressionFactor,
        IReadOnlyDictionary<PressingStyle, double> pressingFactors,
        IReadOnlyDictionary<TacticalMentality, double> mentalityFactors,
        IReadOnlyDictionary<DefensiveLine, double> defensiveLineFactors)
    {
        LegacyThreshold = legacyThreshold;
        LegacyThresholdVariability = legacyThresholdVariability;
        BaseShotProbability = baseShotProbability;
        ProgressionExponent = progressionExponent;
        ProgressionLogCap = progressionLogCap;
        VenueProgressionFactor = venueProgressionFactor;
        PressingFactors = pressingFactors;
        MentalityFactors = mentalityFactors;
        DefensiveLineFactors = defensiveLineFactors;
    }

    /// <summary>Engines up to V10_10: shot if progression exceeds this threshold plus uniform variation.</summary>
    public double LegacyThreshold { get; }
    public double LegacyThresholdVariability { get; }
    /// <summary>V10_11: shot probability of an action with progression 1.0.</summary>
    public double BaseShotProbability { get; }
    /// <summary>V10_11: shot odds scale with progression raised to this exponent.</summary>
    public double ProgressionExponent { get; }
    /// <summary>V10_11: soft cap c on |ln(progression)| (z = c·tanh(ln(progression)/c)).</summary>
    public double ProgressionLogCap { get; }
    /// <summary>V10_11, non-neutral venue: home progression is multiplied and away progression divided by this factor.</summary>
    public double VenueProgressionFactor { get; }
    public IReadOnlyDictionary<PressingStyle, double> PressingFactors { get; }
    public IReadOnlyDictionary<TacticalMentality, double> MentalityFactors { get; }
    public IReadOnlyDictionary<DefensiveLine, double> DefensiveLineFactors { get; }
}

public sealed class PlayerRatingParams
{
    internal PlayerRatingParams(params double[] values)
    {
        Base = values[0]; Minimum = values[1]; Maximum = values[2]; MinutesMinimumScale = values[3];
        Goal = values[4]; GoalCap = values[5]; Assist = values[6]; AssistCap = values[7]; ShotOnTarget = values[8]; ShotOnTargetCap = values[9];
        PassAccuracyTarget = values[10]; PassAccuracyScale = values[11]; PassAccuracyCap = values[12]; DefensiveAction = values[13]; DefensiveActionCap = values[14];
        Save = values[15]; SaveCap = values[16]; CleanSheetGoalkeeper = values[17]; CleanSheetDefender = values[18]; CleanSheetMidfielder = values[19];
        ConcededGoalGoalkeeper = values[20]; ConcededGoalDefender = values[21]; ConcededGoalMidfielder = values[22]; ErrorShot = values[23]; ErrorGoal = values[24];
        YellowCard = values[25]; RedCard = values[26]; PenaltyConceded = values[27]; PenaltyMissed = values[28]; Win = values[29]; Loss = values[30];
        All = values;
    }
    internal double[] All { get; }
    public double Base { get; }
    public double Minimum { get; }
    public double Maximum { get; }
    public double MinutesMinimumScale { get; }
    public double Goal { get; }
    public double GoalCap { get; }
    public double Assist { get; }
    public double AssistCap { get; }
    public double ShotOnTarget { get; }
    public double ShotOnTargetCap { get; }
    public double PassAccuracyTarget { get; }
    public double PassAccuracyScale { get; }
    public double PassAccuracyCap { get; }
    public double DefensiveAction { get; }
    public double DefensiveActionCap { get; }
    public double Save { get; }
    public double SaveCap { get; }
    public double CleanSheetGoalkeeper { get; }
    public double CleanSheetDefender { get; }
    public double CleanSheetMidfielder { get; }
    public double ConcededGoalGoalkeeper { get; }
    public double ConcededGoalDefender { get; }
    public double ConcededGoalMidfielder { get; }
    public double ErrorShot { get; }
    public double ErrorGoal { get; }
    public double YellowCard { get; }
    public double RedCard { get; }
    public double PenaltyConceded { get; }
    public double PenaltyMissed { get; }
    public double Win { get; }
    public double Loss { get; }
}
public sealed class AttributeGenerationParams
{
    internal AttributeGenerationParams(int minimum, int maximum, double standardDeviation, double talentCorrelation, int referenceDivisionLevel,
        double referenceMean, double divisionMeanGap, ReputationGenerationParams reputation, AttributeAgeCurveParams ageCurve,
        double positionScale, IReadOnlyList<PlayerAttribute> attributes, IReadOnlyList<PositionAffinityProfile> positionAffinities)
    {
        Minimum = minimum; Maximum = maximum; StandardDeviation = standardDeviation; TalentCorrelation = talentCorrelation; ReferenceDivisionLevel = referenceDivisionLevel;
        ReferenceMean = referenceMean; DivisionMeanGap = divisionMeanGap; Reputation = reputation; AgeCurve = ageCurve;
        PositionScale = positionScale; Attributes = attributes; PositionAffinities = positionAffinities;
    }
    public int Minimum { get; }
    public int Maximum { get; }
    public double StandardDeviation { get; }
    /// <summary>Shared player-level attribute variation, preserving a rare, naturally generated high-talent tail.</summary>
    public double TalentCorrelation { get; }
    public int ReferenceDivisionLevel { get; }
    /// <summary>Provisional calibration anchor; the configured value 60 is not final production balance.</summary>
    public double ReferenceMean { get; }
    public double DivisionMeanGap { get; }
    public ReputationGenerationParams Reputation { get; }
    public AttributeAgeCurveParams AgeCurve { get; }
    public double PositionScale { get; }
    public IReadOnlyList<PlayerAttribute> Attributes { get; }
    public IReadOnlyList<PositionAffinityProfile> PositionAffinities { get; }
}
public sealed class ReputationGenerationParams
{
    internal ReputationGenerationParams(double minimum, double maximum, double neutral, double scale, double maximumShift,
        IReadOnlyDictionary<PlayerAttribute, double> attributeWeights)
    { Minimum = minimum; Maximum = maximum; Neutral = neutral; Scale = scale; MaximumShift = maximumShift; AttributeWeights = attributeWeights; }
    public double Minimum { get; }
    public double Maximum { get; }
    public double Neutral { get; }
    public double Scale { get; }
    public double MaximumShift { get; }
    public IReadOnlyDictionary<PlayerAttribute, double> AttributeWeights { get; }
}
public sealed class AttributeAgeCurveParams
{
    internal AttributeAgeCurveParams(int growthStartAge, int growthEndAge, int declineStartAge, int declineEndAge,
        AttributeFamilyAmplitudes growthAmplitudes, AttributeFamilyAmplitudes declineAmplitudes)
    { GrowthStartAge = growthStartAge; GrowthEndAge = growthEndAge; DeclineStartAge = declineStartAge; DeclineEndAge = declineEndAge; GrowthAmplitudes = growthAmplitudes; DeclineAmplitudes = declineAmplitudes; }
    public int GrowthStartAge { get; }
    public int GrowthEndAge { get; }
    public int DeclineStartAge { get; }
    public int DeclineEndAge { get; }
    public AttributeFamilyAmplitudes GrowthAmplitudes { get; }
    public AttributeFamilyAmplitudes DeclineAmplitudes { get; }
}
public sealed class AttributeFamilyAmplitudes
{
    internal AttributeFamilyAmplitudes(double technical, double mental, double physical) { Technical = technical; Mental = mental; Physical = physical; }
    public double Technical { get; }
    public double Mental { get; }
    public double Physical { get; }
}
public sealed class PositionAffinityProfile
{
    internal PositionAffinityProfile(Role role, IReadOnlyList<double> values) { Role = role; Values = values; }
    public Role Role { get; }
    public IReadOnlyList<double> Values { get; }
}
