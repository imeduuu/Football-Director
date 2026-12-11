using System;
using System.Collections.Generic;

namespace BT.Core.Domain;

/// <summary>The complete initial world produced by <see cref="WorldGenerator.Generate"/> (GDD 20.7).</summary>
public sealed class GeneratedWorld
{
    internal GeneratedWorld(string seedWorld, string generatorVersion, string clubPoolVersion, string namePoolVersion,
        int squadSize, WorldClub[] clubs, WorldPlayer[] players)
    {
        SeedWorld = seedWorld; GeneratorVersion = generatorVersion; ClubPoolVersion = clubPoolVersion;
        NamePoolVersion = namePoolVersion; SquadSize = squadSize;
        Clubs = Array.AsReadOnly(clubs); Players = Array.AsReadOnly(players);
    }

    /// <summary>Canonical unsigned decimal representation of the master seed.</summary>
    public string SeedWorld { get; }
    public string GeneratorVersion { get; }
    public string ClubPoolVersion { get; }
    public string NamePoolVersion { get; }
    public int SquadSize { get; }
    /// <summary>Clubs ordered by ordinal ID.</summary>
    public IReadOnlyList<WorldClub> Clubs { get; }
    /// <summary>Players of every club ordered by ordinal ID.</summary>
    public IReadOnlyList<WorldPlayer> Players { get; }

    /// <summary>A ten-club world is a single division; larger worlds split into two equal divisions.</summary>
    public static int DivisionFor(int ordinal, int clubs) => clubs == 10 ? 1 : ordinal < clubs / 2 ? 1 : 2;
}

/// <summary>A generated club with its division, squad generation result and weekly payroll.</summary>
public sealed class WorldClub
{
    internal WorldClub(Club club, int division, GeneratedSquad squad, long weeklyWageBill)
    {
        Club = club; Division = division; Squad = squad; WeeklyWageBill = weeklyWageBill;
    }
    public Club Club { get; }
    public int Division { get; }
    public GeneratedSquad Squad { get; }
    public long WeeklyWageBill { get; }
}

/// <summary>A generated player with the club, name, contract and derived ratings assigned by worldgen.</summary>
public sealed class WorldPlayer
{
    internal WorldPlayer(Player player, string clubId, string name, Contract contract, Role role, int ovr, int potential)
    {
        Player = player; ClubId = clubId; Name = name; Contract = contract; Role = role; Ovr = ovr; Potential = potential;
    }
    public Player Player { get; }
    public string ClubId { get; }
    public string Name { get; }
    public Contract Contract { get; }
    public Role Role { get; }
    public int Ovr { get; }
    public int Potential { get; }
}
