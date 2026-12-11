using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BT.Core;
using BT.Core.Domain;
using BT.Core.Rng;
using PlayerAttribute = BT.Core.Domain.Attribute;

return Run(args);

static int Run(string[] args)
{
    try
    {
        if (args.Length == 0) return Usage();
        if (args[0] == "simulate") return BalanceSimulation.Run(args.Skip(1).ToArray());
        if (args[0] != "worldgen") return Usage();
        var options = ParseOptions(args.Skip(1).ToArray());
        if (!options.TryGetValue("seed", out var seedText) || !ulong.TryParse(seedText, NumberStyles.None, CultureInfo.InvariantCulture, out var seed) ||
            !options.TryGetValue("clubs", out var clubsText) || !int.TryParse(clubsText, NumberStyles.None, CultureInfo.InvariantCulture, out var clubs) || !new[] { 10, 20, 40 }.Contains(clubs) ||
            !options.TryGetValue("export-csv", out var output)) return Usage();

        var root = FindRoot();
        var paramsJson = File.ReadAllText(Path.Combine(root, "config", "params.json"));
        var parameters = ParamsConfig.LoadJson(paramsJson);
        var settings = parameters.WorldGeneration;
        var roles = RoleProfiles.Load(Path.Combine(root, "config", "roles.json"));
        var clubPool = ClubPool.Load(Path.Combine(root, "data", "clubs", "lumenia.v1.json"));
        var namePool = NamePool.Load(Path.Combine(root, "data", "names", "lumenia.v2.json"));
        var world = new WorldGenerator(seed, settings.GeneratorVersion).Generate(clubs, parameters, roles, clubPool, namePool);

        var size = world.SquadSize;
        var squadReports = new List<object>();
        var warnings = new List<string>();
        foreach (var worldClub in world.Clubs)
        {
            var club = worldClub.Club;
            var squad = worldClub.Squad;
            if (squad.UsedBestAttemptFallback)
            {
                var bands = parameters.SquadGeneration.Profiles[club.Profile];
                warnings.Add(string.Create(CultureInfo.InvariantCulture,
                    $"{club.Id} ({club.Profile}) used the best-attempt fallback: attempts {squad.Attempts}, selected attempt {squad.SelectedAttempt}, mean OVR {squad.MeanOvr:F2} vs target {squad.TargetMeanOvr:F2} (interval {bands.MeanMinimum:F2}-{bands.MeanMaximum:F2}), starter coverage {squad.StarterBandCoverage:P1} and bench coverage {squad.BenchBandCoverage:P1} vs minimum {parameters.SquadGeneration.MinimumBandCoverage:P1}."));
            }
            squadReports.Add(new
            {
                clubId = club.Id,
                profile = club.Profile.ToString(),
                players = squad.Players.Count,
                meanAge = squad.Players.Average(p => p.Age),
                meanOvr = squad.MeanOvr,
                formation = squad.Formation,
                starterBandCoverage = squad.StarterBandCoverage,
                benchBandCoverage = squad.BenchBandCoverage,
                bandTargetsMet = !squad.UsedBestAttemptFallback,
                attempts = squad.Attempts,
                selectedAttempt = squad.SelectedAttempt,
                positions = PositionSummary(squad.Players),
                payroll = worldClub.WeeklyWageBill,
                highTalent = world.Players.Count(p => p.ClubId == club.Id && p.Ovr >= 85)
            });
        }

        var errors = Validate(world, parameters);
        var highTalentRows = world.Players.Where(p => p.Ovr >= 85).ToArray();
        var concentration = highTalentRows.Length == 0 ? 0 : highTalentRows.GroupBy(p => p.ClubId, StringComparer.Ordinal)
            .Sum(g => Math.Pow(g.Count() / (double)highTalentRows.Length, 2));
        var concentrationLimit = settings.ConcentrationWarningThreshold;
        if (concentration > concentrationLimit)
            warnings.Add($"High-talent concentration {concentration.ToString("F4", CultureInfo.InvariantCulture)} exceeds configured threshold {concentrationLimit.ToString("F4", CultureInfo.InvariantCulture)}.");
        var status = errors.Count == 0 ? "PASS" : "FAIL";

        Directory.CreateDirectory(output);
        WriteCsv(Path.Combine(output, "clubs.csv"), WorldSerializer.ClubsCsv(world));
        WriteCsv(Path.Combine(output, "players.csv"), WorldSerializer.PlayersCsv(world));
        WriteCsv(Path.Combine(output, "staff.csv"), WorldSerializer.StaffCsv(world));
        var report = new
        {
            status,
            errors,
            warnings,
            metadata = new
            {
                seed = world.SeedWorld,
                generatorVersion = world.GeneratorVersion,
                paramsVersion = parameters.Version,
                paramsSha256 = Hash(paramsJson),
                clubPoolVersion = world.ClubPoolVersion,
                namePoolVersion = world.NamePoolVersion,
                clubs,
                squadSize = size,
                worldHash = WorldSerializer.ComputeHash(world)
            },
            clubs = squadReports,
            summary = new
            {
                players = world.Players.Count,
                highTalent = highTalentRows.Length,
                concentration,
                positions = PositionSummary(world.Players.Select(p => p.Player)),
                byDivision = world.Players.GroupBy(p => world.Clubs.First(c => c.Club.Id == p.ClubId).Division)
                    .OrderBy(g => g.Key).Select(g => new { division = g.Key, players = g.Count(), meanOvr = g.Average(p => p.Ovr), highTalent = g.Count(p => p.Ovr >= 85) })
            }
        };
        File.WriteAllText(Path.Combine(output, "world-report.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }).Replace("\r\n", "\n") + "\n", new UTF8Encoding(false));
        Console.WriteLine($"{status}: exported {clubs} clubs and {world.Players.Count} players to {Path.GetFullPath(output)}");
        foreach (var issue in errors) Console.Error.WriteLine("ERROR: " + issue);
        foreach (var warning in warnings) Console.Error.WriteLine("WARNING: " + warning);
        return errors.Count == 0 ? 0 : 1;
    }
    catch (Exception exception) when (exception is ArgumentException or InvalidDataException or IOException or InvalidOperationException or JsonException or OverflowException)
    {
        Console.Error.WriteLine(exception.Message);
        return 2;
    }
}

static int Usage()
{
    Console.Error.WriteLine("Usage: BT.Balance worldgen --seed <uint64> --clubs <10|20|40> --export-csv <directory>");
    Console.Error.WriteLine("       BT.Balance simulate --scenario <id|path.json> --matches <count> --seed <uint64> --output <directory> [--engine-version <V10_2|V10_8|V10_10|V10_11|V10_12>]");
    return 2;
}

static Dictionary<string, string> ParseOptions(string[] args)
{
    var result = new Dictionary<string, string>(StringComparer.Ordinal);
    for (var i = 0; i < args.Length; i += 2)
    {
        if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length || !result.TryAdd(args[i][2..], args[i + 1]))
            throw new ArgumentException("Expected unique --option value arguments.");
    }
    if (result.Keys.Any(k => k is not ("seed" or "clubs" or "export-csv"))) throw new ArgumentException("Unknown worldgen option.");
    return result;
}

static string FindRoot()
{
    for (var path = new DirectoryInfo(Directory.GetCurrentDirectory()); path is not null; path = path.Parent)
        if (File.Exists(Path.Combine(path.FullName, "BoardroomTouchline.sln"))) return path.FullName;
    throw new DirectoryNotFoundException("Run BT.Balance from the repository directory or one of its descendants.");
}

static List<string> Validate(GeneratedWorld world, ParamsConfig parameters)
{
    var errors = new List<string>();
    var clubs = world.Clubs.Select(c => c.Club).ToArray();
    var size = world.SquadSize;
    if (clubs.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() != clubs.Length) errors.Add("Duplicate club IDs.");
    foreach (var club in clubs)
    {
        var squad = world.Players.Where(p => p.ClubId == club.Id).ToArray();
        if (squad.Length != size) errors.Add($"{club.Id} has {squad.Length} players; expected {size}.");
        foreach (var position in new[] { Position.Goalkeeper, Position.LeftBack, Position.RightBack, Position.CentreBack, Position.CentralMidfielder, Position.DefensiveMidfielder, Position.LeftWinger, Position.RightWinger, Position.Striker })
            if (!squad.Any(p => p.Player.Positions.Contains(position))) errors.Add($"{club.Id} has no player covering {position}.");
        foreach (var row in squad)
        {
            if (row.Player.VisibleAttributes.Values.Any(v => v is < 1 or > 99) || row.Player.HiddenAttributes.Values.Any(v => v is < 1 or > 99)) errors.Add($"{row.Player.Id} has an attribute outside [1,99].");
            if (row.Contract.DurationYears is < 1 or > 5 || row.Contract.WeeklyWage < 0 || row.Contract.SigningBonus < 0 || row.Contract.GoalBonus < 0 || row.Contract.CleanSheetBonus < 0) errors.Add($"{row.Player.Id} has impossible contract terms.");
        }
        var payroll = squad.Sum(p => p.Contract.WeeklyWage);
        if (payroll > club.WeeklyWageBudget) errors.Add($"{club.Id} payroll exceeds its weekly wage budget.");
    }
    return errors;
}

static Dictionary<string, int> PositionSummary(IEnumerable<Player> players) => Enum.GetValues<Position>().OrderBy(p => p)
    .ToDictionary(p => p.ToString(), p => players.Count(x => x.Positions.Contains(p)), StringComparer.Ordinal);

static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
static void WriteCsv(string path, string content) => File.WriteAllText(path, content, new UTF8Encoding(false));
