using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BT.Core;
using BT.Core.Domain;
using BT.Core.Rng;
using BT.Core.Sim;
using PlayerAttribute = BT.Core.Domain.Attribute;

internal static class BalanceSimulation
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static int Run(string[] args)
    {
        try
        {
            var options = ParseOptions(args);
            if (!options.TryGetValue("scenario", out var scenarioValue) ||
                !options.TryGetValue("matches", out var matchesText) ||
                !int.TryParse(matchesText, NumberStyles.None, CultureInfo.InvariantCulture, out var matches) || matches < 1 ||
                !options.TryGetValue("seed", out var seedText) ||
                !ulong.TryParse(seedText, NumberStyles.None, CultureInfo.InvariantCulture, out var seed) ||
                !options.TryGetValue("output", out var output))
                return Usage();

            var root = FindRoot();
            var scenarioPath = ResolveScenarioPath(root, scenarioValue);
            var scenarioJson = File.ReadAllText(scenarioPath);
            using var scenarioDocument = JsonDocument.Parse(scenarioJson);
            var scenario = ReadScenario(scenarioDocument.RootElement);

            var paramsPath = Path.Combine(root, "config", "params.json");
            var paramsJson = File.ReadAllText(paramsPath);
            using var configDocument = JsonDocument.Parse(paramsJson);
            var parameters = ParamsConfig.LoadJson(paramsJson);
            var engineVersion = ReadEngineVersion(options);
            var formations = FormationCatalog.Load(Path.Combine(root, "config", "formations.json"));
            var roles = RoleProfiles.Load(Path.Combine(root, "config", "roles.json"));
            var calculator = new OvrCalculator(roles, parameters.PositionalFamiliarity);
            var simulator = new MatchdaySimulator(parameters, formations);
            var home = CreateTeam(scenario.Home, formations);
            var away = CreateTeam(scenario.Away, formations);
            var homeOvr = CalculateOvrs(home, calculator, parameters.PositionalFamiliarity.Maximum);
            var awayOvr = CalculateOvrs(away, calculator, parameters.PositionalFamiliarity.Maximum);
            var homePositions = home.Starters.ToDictionary(player => player.PlayerId, player => player.Position, StringComparer.Ordinal);
            var awayPositions = away.Starters.ToDictionary(player => player.PlayerId, player => player.Position, StringComparer.Ordinal);
            var configHash = HashFile(paramsPath);
            var scenarioHash = HashFile(scenarioPath);
            var outputDirectory = Path.GetFullPath(output);
            Directory.CreateDirectory(outputDirectory);

            var matchesPath = Path.Combine(outputDirectory, "matches.csv");
            var eventsPath = Path.Combine(outputDirectory, "events.csv");
            var ratingsPath = Path.Combine(outputDirectory, "player-ratings.csv");
            using var matchesCsv = OpenCsv(matchesPath);
            using var eventsCsv = OpenCsv(eventsPath);
            using var ratingsCsv = OpenCsv(ratingsPath);
            WriteHeader(matchesCsv,
                "matchIndex,logicalTimestamp,scenarioId,seed,engineVersion,configSha256,scenarioSha256,homeTeamId,awayTeamId,homeFormation,homeMentality,homePassing,homePressing,homeDefensiveLine,homeWidth,awayFormation,awayMentality,awayPassing,awayPressing,awayDefensiveLine,awayWidth,homeGoals,awayGoals,homePossession,awayPossession,homeShots,awayShots,homeShotsOnTarget,awayShotsOnTarget,homeXg,awayXg,durationMinutes,injuries");
            WriteHeader(eventsCsv,
                "matchIndex,scenarioId,seed,engineVersion,configSha256,scenarioSha256,minute,eventType,teamId,playerId,relatedPlayerId,injuryDays,ruleIndex,failureReason");
            WriteHeader(ratingsCsv,
                "matchIndex,scenarioId,seed,engineVersion,configSha256,scenarioSha256,teamId,playerId,position,ovr,rating,minutesPlayed,started,goals,assists,shots,shotsOnTarget,passesCompleted,passesAttempted");

            var usedSeeds = new HashSet<ulong>();
            using var jsonStream = File.Create(Path.Combine(outputDirectory, "simulation.json"));
            using var json = new Utf8JsonWriter(jsonStream);
            json.WriteStartObject();
            json.WritePropertyName("metadata");
            json.WriteStartObject();
            json.WriteString("scenarioId", scenario.Id);
            json.WriteString("baseSeed", FormatSeed(seed));
            json.WriteNumber("matches", matches);
            json.WriteString("engineVersion", engineVersion.ToString());
            json.WriteString("configSha256", configHash);
            json.WriteString("scenarioSha256", scenarioHash);
            json.WriteString("logicalTimestamp", "1-based match index");
            json.WriteString("seedDerivation", "SeedDeriver.MatchSeed(baseSeed, BT.Balance.<scenarioId>, 1, 1, match-<index>)");
            json.WritePropertyName("config");
            configDocument.RootElement.WriteTo(json);
            json.WritePropertyName("scenario");
            scenarioDocument.RootElement.WriteTo(json);
            json.WriteEndObject();
            json.WritePropertyName("matches");
            json.WriteStartArray();

            for (var index = 0; index < matches; index++)
            {
                var matchIndex = index + 1;
                var matchId = "match-" + matchIndex.ToString("D6", CultureInfo.InvariantCulture);
                var matchSeed = SeedDeriver.MatchSeed(seed, "BT.Balance." + scenario.Id, 1, 1, matchId);
                if (!usedSeeds.Add(matchSeed))
                    throw new InvalidDataException($"Derived seed collision at match index {matchIndex}.");
                var seedValue = FormatSeed(matchSeed);
                var input = new MatchInput(home, away, matchSeed, engineVersion, scenario.IsNeutralVenue);
                var report = simulator.SimulateFull(input);
                var injuries = report.Injuries.Count;
                var matchRecord = MatchRecord(matchIndex, scenario, report, seedValue,
                    homeOvr, awayOvr, homePositions, awayPositions);
                JsonSerializer.Serialize(json, matchRecord, JsonOptions);

                WriteRow(matchesCsv, Csv(
                    I(matchIndex), I(matchIndex), scenario.Id, seedValue, engineVersion.ToString(), configHash, scenarioHash,
                    scenario.Home.TeamId, scenario.Away.TeamId,
                    scenario.Home.FormationId, scenario.Home.Tactics.Mentality.ToString(), scenario.Home.Tactics.Passing.ToString(),
                    scenario.Home.Tactics.Pressing.ToString(), scenario.Home.Tactics.DefensiveLine.ToString(), scenario.Home.Tactics.Width.ToString(),
                    scenario.Away.FormationId, scenario.Away.Tactics.Mentality.ToString(), scenario.Away.Tactics.Passing.ToString(),
                    scenario.Away.Tactics.Pressing.ToString(), scenario.Away.Tactics.DefensiveLine.ToString(), scenario.Away.Tactics.Width.ToString(),
                    I(report.Score.HomeGoals), I(report.Score.AwayGoals), D(report.Home.Possession), D(report.Away.Possession),
                    I(report.Home.Shots), I(report.Away.Shots), I(report.Home.ShotsOnTarget), I(report.Away.ShotsOnTarget),
                    D(report.Home.ExpectedGoals), D(report.Away.ExpectedGoals), I(report.DurationMinutes), I(injuries)));

                WriteTeamRatings(ratingsCsv, matchIndex, scenario.Id, seedValue,
                    engineVersion, configHash, scenarioHash, scenario.Home, report.Home.Ratings, homeOvr, homePositions);
                WriteTeamRatings(ratingsCsv, matchIndex, scenario.Id, seedValue,
                    engineVersion, configHash, scenarioHash, scenario.Away, report.Away.Ratings, awayOvr, awayPositions);
                foreach (var matchEvent in report.Events
                    .OrderBy(item => item.Minute)
                    .ThenBy(item => item.TeamId, StringComparer.Ordinal)
                    .ThenBy(item => item.Type)
                    .ThenBy(item => item.PlayerId, StringComparer.Ordinal)
                    .ThenBy(item => item.RelatedPlayerId, StringComparer.Ordinal))
                {
                    WriteRow(eventsCsv, Csv(
                        I(matchIndex), scenario.Id, seedValue, engineVersion.ToString(), configHash, scenarioHash,
                        I(matchEvent.Minute), matchEvent.Type.ToString(), matchEvent.TeamId,
                        matchEvent.PlayerId ?? "", matchEvent.RelatedPlayerId ?? "", I(matchEvent.InjuryDays),
                        matchEvent.RuleIndex is null ? "" : I(matchEvent.RuleIndex.Value),
                        matchEvent.FailureReason?.ToString() ?? ""));
                }
            }

            json.WriteEndArray();
            matchesCsv.Flush();
            eventsCsv.Flush();
            ratingsCsv.Flush();
            matchesCsv.Dispose();
            eventsCsv.Dispose();
            ratingsCsv.Dispose();
            json.WriteString("datasetSha256", HashCsvFiles(matchesPath, eventsPath, ratingsPath));
            json.WriteEndObject();
            json.Flush();
            Console.WriteLine($"PASS: exported {matches} matches for '{scenario.Id}' to {outputDirectory}");
            return 0;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or IOException or
                                           InvalidOperationException or JsonException or OverflowException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }
    }

    private static Dictionary<string, string> ParseOptions(string[] args)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < args.Length; index += 2)
        {
            if (!args[index].StartsWith("--", StringComparison.Ordinal) || index + 1 >= args.Length ||
                !result.TryAdd(args[index][2..], args[index + 1]))
                throw new ArgumentException("Expected unique --option value arguments.");
        }
        if (result.Keys.Any(key => key is not ("scenario" or "matches" or "seed" or "output" or "engine-version")))
            throw new ArgumentException("Unknown simulate option.");
        return result;
    }

    private static EngineVersion ReadEngineVersion(IReadOnlyDictionary<string, string> options)
    {
        if (!options.TryGetValue("engine-version", out var value)) return EngineVersion.V10_12;
        if (Enum.TryParse(value, ignoreCase: false, out EngineVersion version) &&
            Enum.IsDefined(typeof(EngineVersion), version) &&
            string.Equals(Enum.GetName(typeof(EngineVersion), version), value, StringComparison.Ordinal))
            return version;
        throw new ArgumentException($"Unknown engine version '{value}'.");
    }

    private static string ResolveScenarioPath(string root, string value)
    {
        if (File.Exists(value)) return Path.GetFullPath(value);
        if (value.Length == 0 || value.Any(character => !(character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')))
            throw new FileNotFoundException($"Scenario file '{value}' was not found.");
        var path = Path.Combine(root, "config", "balance-scenarios", value + ".json");
        if (!File.Exists(path)) throw new FileNotFoundException($"Scenario '{value}' was not found at {path}.");
        return path;
    }

    private static Scenario ReadScenario(JsonElement root)
    {
        RequireObject(root, "scenario");
        var id = RequiredString(root, "id");
        if (id.Length == 0 || id.Any(char.IsControl) ||
            id.Any(character => !(character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')))
            throw new InvalidDataException("Scenario id must contain only lowercase ASCII letters, digits, hyphens, or underscores.");
        var division = OptionalInt(root, "division", 1, 2);
        var ovrDifference = OptionalInt(root, "ovrDifference", 0, 99);
        var venue = OptionalString(root, "venue");
        var isNeutralVenue = OptionalBool(root, "isNeutralVenue");
        if (venue is not null)
        {
            if (venue is not ("neutral" or "home"))
                throw new InvalidDataException("Property 'venue' must be 'neutral' or 'home'.");
            if (isNeutralVenue is not null && isNeutralVenue.Value != string.Equals(venue, "neutral", StringComparison.Ordinal))
                throw new InvalidDataException("Properties 'venue' and 'isNeutralVenue' are inconsistent.");
            isNeutralVenue = string.Equals(venue, "neutral", StringComparison.Ordinal);
        }
        isNeutralVenue ??= false;
        var tacticalPair = OptionalString(root, "tacticalPair");
        return new Scenario(id, division, ovrDifference, tacticalPair, isNeutralVenue.Value,
            ReadTeam(Required(root, "home"), "home"), ReadTeam(Required(root, "away"), "away"));
    }

    private static TeamDefinition ReadTeam(JsonElement element, string label)
    {
        RequireObject(element, label);
        var tacticsElement = Required(element, "tactics");
        RequireObject(tacticsElement, $"{label}.tactics");
        var tactics = new MatchTactics(
            RequiredString(element, "formationId"),
            ReadEnum<TacticalMentality>(tacticsElement, "mentality"),
            ReadEnum<PassingStyle>(tacticsElement, "passing"),
            ReadEnum<PressingStyle>(tacticsElement, "pressing"),
            ReadEnum<DefensiveLine>(tacticsElement, "defensiveLine"),
            ReadEnum<TeamWidth>(tacticsElement, "width"));
        return new TeamDefinition(
            RequiredString(element, "teamId"),
            tactics.FormationId,
            RequiredInt(element, "attributeLevel", 1, 99),
            RequiredInt(element, "fitness", 0, 100),
            RequiredInt(element, "morale", 0, 100),
            tactics);
    }

    private static MatchTeamInput CreateTeam(TeamDefinition definition, FormationCatalog formations)
    {
        var points = formations[definition.FormationId].Points;
        if (points.Count != 11) throw new InvalidDataException($"Formation '{definition.FormationId}' must contain eleven players.");
        var attributes = Enum.GetValues<PlayerAttribute>()
            .ToDictionary(attribute => attribute, _ => definition.AttributeLevel);
        var starters = points.Select((point, index) => new MatchPlayerInput(
            definition.TeamId + "-" + (index + 1).ToString("D2", CultureInfo.InvariantCulture),
            point.Position, attributes, definition.Fitness, definition.Morale, index + 1)).ToArray();
        return new MatchTeamInput(definition.TeamId, starters, Array.Empty<MatchPlayerInput>(), definition.Tactics);
    }

    private static IReadOnlyDictionary<string, int> CalculateOvrs(MatchTeamInput team, OvrCalculator calculator,
        int positionalFamiliarity) =>
        team.Starters.ToDictionary(player => player.PlayerId,
            player => calculator.CalculateAttributes(player.EffectiveAttributes, RoleFor(player.Position), positionalFamiliarity),
            StringComparer.Ordinal);

    private static object MatchRecord(int index, Scenario scenario, MatchReport report, string seed,
        IReadOnlyDictionary<string, int> homeOvr, IReadOnlyDictionary<string, int> awayOvr,
        IReadOnlyDictionary<string, Position> homePositions, IReadOnlyDictionary<string, Position> awayPositions)
    {
        object Tactics(MatchTactics tactics) => new
        {
            mentality = tactics.Mentality.ToString(),
            passing = tactics.Passing.ToString(),
            pressing = tactics.Pressing.ToString(),
            defensiveLine = tactics.DefensiveLine.ToString(),
            width = tactics.Width.ToString()
        };
        object Team(TeamDefinition definition, MatchTeamReport result) => new
        {
            teamId = definition.TeamId,
            formationId = definition.FormationId,
            tactics = Tactics(definition.Tactics),
            score = definition.TeamId == scenario.Home.TeamId ? report.Score.HomeGoals : report.Score.AwayGoals,
            possession = result.Possession,
            shots = result.Shots,
            shotsOnTarget = result.ShotsOnTarget,
            expectedGoals = result.ExpectedGoals
        };
        return new
        {
            matchIndex = index,
            logicalTimestamp = index,
            seed,
            engineVersion = report.EngineVersion.ToString(),
            durationMinutes = report.DurationMinutes,
            home = Team(scenario.Home, report.Home),
            away = Team(scenario.Away, report.Away),
            goalscorers = report.Goalscorers.Select(goal => new
            {
                goal.TeamId,
                goal.PlayerId,
                goal.Minute,
                goal.IsOwnGoal,
                goal.AssisterId
            }),
            events = report.Events.Select(matchEvent => new
            {
                matchEvent.Minute,
                eventType = matchEvent.Type.ToString(),
                matchEvent.TeamId,
                matchEvent.PlayerId,
                matchEvent.RelatedPlayerId,
                matchEvent.InjuryDays,
                matchEvent.RuleIndex,
                failureReason = matchEvent.FailureReason?.ToString()
            }),
            playerRatings = report.Home.Ratings.Select(rating => (TeamId: scenario.Home.TeamId, Rating: rating))
                .Concat(report.Away.Ratings.Select(rating => (TeamId: scenario.Away.TeamId, Rating: rating)))
                .OrderBy(item => item.Rating.PlayerId, StringComparer.Ordinal)
                .Select(item => new
                {
                    item.TeamId,
                    item.Rating.PlayerId,
                    position = item.TeamId == scenario.Home.TeamId
                        ? homePositions[item.Rating.PlayerId].ToString()
                        : awayPositions[item.Rating.PlayerId].ToString(),
                    ovr = item.TeamId == scenario.Home.TeamId
                        ? homeOvr[item.Rating.PlayerId]
                        : awayOvr[item.Rating.PlayerId],
                    item.Rating.Rating,
                    item.Rating.MinutesPlayed,
                    item.Rating.Started,
                    item.Rating.Goals,
                    item.Rating.Assists,
                    item.Rating.Shots,
                    item.Rating.ShotsOnTarget,
                    item.Rating.PassesCompleted,
                    item.Rating.PassesAttempted
                })
        };
    }

    private static void WriteTeamRatings(StreamWriter writer, int matchIndex,
        string scenarioId, string seed, EngineVersion engineVersion, string configHash, string scenarioHash,
        TeamDefinition team, IReadOnlyList<MatchPlayerRating> ratings, IReadOnlyDictionary<string, int> ovrs,
        IReadOnlyDictionary<string, Position> positions)
    {
        foreach (var rating in ratings.OrderBy(player => player.PlayerId, StringComparer.Ordinal))
        {
            WriteRow(writer, Csv(
                I(matchIndex), scenarioId, seed, engineVersion.ToString(), configHash, scenarioHash,
                team.TeamId, rating.PlayerId, positions[rating.PlayerId].ToString(), I(ovrs[rating.PlayerId]),
                D(rating.Rating), I(rating.MinutesPlayed), rating.Started ? "true" : "false",
                I(rating.Goals), I(rating.Assists), I(rating.Shots), I(rating.ShotsOnTarget),
                I(rating.PassesCompleted), I(rating.PassesAttempted)));
        }
    }

    private static Role RoleFor(Position position) => position switch
    {
        Position.Goalkeeper => Role.Goalkeeper,
        Position.CentreBack => Role.CentreBackMarker,
        Position.LeftBack or Position.RightBack => Role.DefensiveFullBack,
        Position.DefensiveMidfielder => Role.DefensiveMidfielderDestroyer,
        Position.CentralMidfielder => Role.BoxToBoxMidfielder,
        Position.AttackingMidfielder => Role.AttackingMidfielderPlaymaker,
        Position.LeftWinger or Position.RightWinger => Role.Winger,
        Position.Striker => Role.AdvancedForward,
        _ => throw new ArgumentOutOfRangeException(nameof(position))
    };

    private static JsonElement Required(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value)
            ? value
            : throw new InvalidDataException($"Required property '{name}' is missing.");

    private static string RequiredString(JsonElement element, string name)
    {
        var value = Required(element, name);
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
            throw new InvalidDataException($"Property '{name}' must be a non-empty string.");
        return value.GetString()!;
    }

    private static int RequiredInt(JsonElement element, string name, int minimum, int maximum)
    {
        var value = Required(element, name);
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var result) ||
            result < minimum || result > maximum)
            throw new InvalidDataException($"Property '{name}' must be an integer in [{minimum},{maximum}].");
        return result;
    }

    private static int OptionalInt(JsonElement element, string name, int minimum, int maximum)
    {
        if (!element.TryGetProperty(name, out var value)) return 0;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var result) ||
            result < minimum || result > maximum)
            throw new InvalidDataException($"Property '{name}' must be an integer in [{minimum},{maximum}].");
        return result;
    }

    private static bool? OptionalBool(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value)) return null;
        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new InvalidDataException($"Property '{name}' must be a boolean.");
        return value.GetBoolean();
    }

    private static string? OptionalString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value)
            ? value.ValueKind == JsonValueKind.String ? value.GetString() : throw new InvalidDataException($"Property '{name}' must be a string.")
            : null;

    private static T ReadEnum<T>(JsonElement element, string name) where T : struct, Enum
    {
        var value = RequiredString(element, name);
        if (Enum.TryParse(value, ignoreCase: false, out T parsed) && Enum.IsDefined(typeof(T), parsed) &&
            string.Equals(Enum.GetName(typeof(T), parsed), value, StringComparison.Ordinal))
            return parsed;
        throw new InvalidDataException($"Unknown {typeof(T).Name} value '{value}' in '{name}'.");
    }

    private static void RequireObject(JsonElement element, string label)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"'{label}' must be a JSON object.");
    }

    private static StreamWriter OpenCsv(string path)
    {
        var writer = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read),
            new UTF8Encoding(false));
        writer.NewLine = "\n";
        return writer;
    }

    private static void WriteHeader(StreamWriter writer, string header) => writer.WriteLine(header);

    private static void WriteRow(StreamWriter writer, string line) => writer.WriteLine(line);

    private static string HashCsvFiles(params string[] paths)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var path in paths)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(Path.GetFileName(path) + "\n"));
            using var stream = File.OpenRead(path);
            var buffer = new byte[81920];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                hash.AppendData(buffer, 0, read);
        }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static string Csv(params string[] fields) =>
        string.Join(',', fields.Select(value => "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""));

    private static string I(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string D(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string FormatSeed(ulong value) => "0x" + value.ToString("X16", CultureInfo.InvariantCulture);
    private static string HashFile(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    private static string FindRoot()
    {
        for (var path = new DirectoryInfo(Directory.GetCurrentDirectory()); path is not null; path = path.Parent)
            if (File.Exists(Path.Combine(path.FullName, "BoardroomTouchline.sln"))) return path.FullName;
        throw new DirectoryNotFoundException("Run BT.Balance from the repository directory or one of its descendants.");
    }

    private static int Usage()
    {
        Console.Error.WriteLine("Usage: BT.Balance simulate --scenario <id|path.json> --matches <count> --seed <uint64> --output <directory> [--engine-version <V10_2|V10_8|V10_10|V10_11|V10_12>]");
        return 2;
    }

    private sealed record Scenario(string Id, int Division, int OvrDifference, string? TacticalPair,
        bool IsNeutralVenue, TeamDefinition Home, TeamDefinition Away);
    private sealed record TeamDefinition(string TeamId, string FormationId, int AttributeLevel,
        int Fitness, int Morale, MatchTactics Tactics);
}
