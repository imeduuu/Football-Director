using System;
using System.Collections.Generic;
using System.Linq;
using BT.Core.Rng;

namespace BT.Core.Domain;

/// <summary>World-generation identity and deterministic sub-seed derivation.</summary>
public sealed class WorldGenerator
{
    private readonly ulong _seedWorld;
    public WorldGenerator(ulong seedMaestra, string version)
    {
        if (string.IsNullOrWhiteSpace(version)) throw new ArgumentException("A generator version is required.", nameof(version));
        _seedWorld = seedMaestra;
        SeedMundo = seedMaestra.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Version = version;
    }

    /// <summary>Canonical unsigned decimal representation for save metadata.</summary>
    public string SeedMundo { get; }
    public string Version { get; }

    public ulong Subseed(string entityId, string subsystem) =>
        SeedDeriver.WorldSubSeed(_seedWorld, Version, entityId, subsystem);

    public ulong ClubSubseed(string clubId, string subsystem) => Subseed(clubId, $"club:{subsystem}");

    public ulong PlayerSubseed(string playerId, string subsystem) => Subseed(playerId, $"player:{subsystem}");

    /// <summary>Sub-seed for a world-wide stream that belongs to no club, player or staff member (for example the pool shuffles).</summary>
    public ulong WorldSubseed(string subsystem) => Subseed("WORLD", $"world:{subsystem}");

    public ulong StaffSubseed(string staffId, string subsystem) => Subseed(staffId, $"staff:{subsystem}");

    /// <summary>Generates the complete initial world for 10, 20 or 40 clubs (GDD 20.7).</summary>
    public GeneratedWorld Generate(int clubCount, ParamsConfig parameters, RoleProfiles roles, ClubPool clubPool, NamePool namePool)
    {
        if (clubCount != 10 && clubCount != 20 && clubCount != 40)
            throw new ArgumentOutOfRangeException(nameof(clubCount), "A world has 10, 20 or 40 clubs.");
        if (parameters is null) throw new ArgumentNullException(nameof(parameters));
        if (roles is null) throw new ArgumentNullException(nameof(roles));
        if (clubPool is null) throw new ArgumentNullException(nameof(clubPool));
        if (namePool is null) throw new ArgumentNullException(nameof(namePool));
        var settings = parameters.WorldGeneration;
        if (!string.Equals(Version, settings.GeneratorVersion, StringComparison.Ordinal))
            throw new ArgumentException($"Generator version '{Version}' does not match the parameters' generator version '{settings.GeneratorVersion}'.", nameof(parameters));

        var calculator = new OvrCalculator(roles, parameters.PositionalFamiliarity);
        var squadGenerator = new SquadGenerator(new AttributeGenerator(parameters.AttributeGeneration, calculator), calculator, parameters.SquadGeneration);
        var clubsGenerator = new ClubGenerator(clubPool, settings.ClubGeneration);
        var nameGenerator = new NameGenerator(namePool);
        var contractConfig = settings.Contracts;

        var clubIds = new string[clubCount];
        var clubSeeds = new ulong[clubCount];
        var managerIds = new string[clubCount];
        for (var i = 0; i < clubCount; i++)
        {
            clubIds[i] = $"CLUB-{i + 1:000}";
            clubSeeds[i] = ClubSubseed(clubIds[i], "club");
            managerIds[i] = $"{clubIds[i]}-MGR-01";
        }
        var poolSeed = WorldSubseed("club-pool");

        // Draft clubs only supply profile and reputation for the squads; their manager names are replaced below
        // because names are assigned in one world-wide pass once every person ID exists.
        var draftClubs = clubsGenerator.Generate(clubCount, settings.Country, poolSeed, clubSeeds, managerIds);
        var squads = new GeneratedSquad[clubCount];
        var contracts = new Dictionary<string, Contract>(StringComparer.Ordinal);
        var wageBills = new Dictionary<string, long>(StringComparer.Ordinal);
        var squadPlayers = new List<(Player Player, string ClubId)>(clubCount * settings.SquadSize);

        for (var i = 0; i < clubCount; i++)
        {
            var club = draftClubs[i];
            var division = GeneratedWorld.DivisionFor(i, clubCount);
            var squad = squadGenerator.GenerateDetailed(settings.SquadSize, club.Id, division, club.Reputation, settings.Nationality,
                club.Profile, ClubSubseed(club.Id, "squad"));
            squads[i] = squad;
            var contractRng = new Pcg32(ClubSubseed(club.Id, "contracts"), 0);
            var ordered = squad.Players.ToArray();
            Array.Sort(ordered, (a, b) => string.CompareOrdinal(a.Id, b.Id));
            long bill = 0;
            foreach (var player in ordered)
            {
                var duration = contractRng.NextInt(contractConfig.DurationMinimum, contractConfig.DurationMaximum + 1);
                var wage = contractRng.NextInt(contractConfig.WeeklyWageMinimum, contractConfig.WeeklyWageMaximum + 1);
                var contract = new Contract(wage, duration, ContractRole.RegularStarter,
                    contractRng.NextInt(0, contractConfig.SigningBonusMaximum + 1),
                    contractRng.NextInt(0, contractConfig.GoalBonusMaximum + 1),
                    contractRng.NextInt(0, contractConfig.CleanSheetBonusMaximum + 1));
                bill += contract.WeeklyWage;
                contracts.Add(player.Id, contract);
                squadPlayers.Add((player, club.Id));
            }
            wageBills[club.Id] = bill;
        }

        // One name registry for the whole world, filled by walking every person ID (managers and players) in ordinal order.
        // IDs do not depend on any RNG, so the pass is independent of the order in which entities were generated above.
        var people = new List<(string Id, bool IsStaff)>(clubCount + squadPlayers.Count);
        for (var i = 0; i < clubCount; i++) people.Add((managerIds[i], true));
        foreach (var entry in squadPlayers) people.Add((entry.Player.Id, false));
        people.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        var nameRegistry = new CompetitionNameRegistry();
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var person in people)
        {
            var nameRng = new Pcg32(person.IsStaff ? StaffSubseed(person.Id, "name") : PlayerSubseed(person.Id, "name"), 0);
            names.Add(person.Id, nameGenerator.Generate("LUM", "classic", nameRegistry, ref nameRng));
        }
        var managerNames = new string[clubCount];
        for (var i = 0; i < clubCount; i++) managerNames[i] = names[managerIds[i]];

        // The weekly wage budget depends on the payroll, which is only known after the contracts are drawn.
        var finalClubs = clubsGenerator.Generate(clubCount, settings.Country, poolSeed, clubSeeds, managerNames, wageBills);
        var worldClubs = new WorldClub[clubCount];
        for (var i = 0; i < clubCount; i++)
            worldClubs[i] = new WorldClub(finalClubs[i], GeneratedWorld.DivisionFor(i, clubCount), squads[i], wageBills[finalClubs[i].Id]);
        var worldPlayers = new WorldPlayer[squadPlayers.Count];
        for (var i = 0; i < worldPlayers.Length; i++)
        {
            var (player, clubId) = squadPlayers[i];
            var role = RoleFor(player.Positions[0]);
            worldPlayers[i] = new WorldPlayer(player, clubId, names[player.Id], contracts[player.Id], role,
                calculator.Calculate(player, role, 100), player.HiddenAttributes[HiddenAttribute.Potential]);
        }
        Array.Sort(worldPlayers, (a, b) => string.CompareOrdinal(a.Player.Id, b.Player.Id));
        return new GeneratedWorld(SeedMundo, Version, clubPool.Version, namePool.Version, settings.SquadSize, worldClubs, worldPlayers);
    }

    internal static Role RoleFor(Position position) => position switch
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
}
