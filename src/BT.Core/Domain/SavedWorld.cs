using System;
using System.Collections.Generic;
using BT.Core.Sim;

namespace BT.Core.Domain;

/// <summary>A generated world together with the mutable state a save slot holds for it (D6).</summary>
public sealed class SavedWorld
{
    public SavedWorld(GeneratedWorld world, IReadOnlyDictionary<string, ClubTacticalProfile> clubTactics,
        IReadOnlyDictionary<string, PlayerCondition> playerConditions, SeasonState season)
    {
        World = world ?? throw new ArgumentNullException(nameof(world));
        Season = season ?? throw new ArgumentNullException(nameof(season));
        var clubIds = new List<string>(world.Clubs.Count);
        foreach (var club in world.Clubs) clubIds.Add(club.Club.Id);
        var playerIds = new List<string>(world.Players.Count);
        foreach (var player in world.Players) playerIds.Add(player.Player.Id);
        ClubTactics = Copy(clubTactics, clubIds, nameof(clubTactics), "club");
        PlayerConditions = Copy(playerConditions, playerIds, nameof(playerConditions), "player");
    }

    public GeneratedWorld World { get; }
    /// <summary>Tactical profile of every club, ordered by ordinal club id.</summary>
    public IReadOnlyDictionary<string, ClubTacticalProfile> ClubTactics { get; }
    /// <summary>Fitness and morale of every player, ordered by ordinal player id.</summary>
    public IReadOnlyDictionary<string, PlayerCondition> PlayerConditions { get; }
    public SeasonState Season { get; }

    private static IReadOnlyDictionary<string, T> Copy<T>(IReadOnlyDictionary<string, T> source, List<string> expectedIds, string parameterName, string kind)
    {
        if (source is null) throw new ArgumentNullException(parameterName);
        if (source.Count != expectedIds.Count)
            throw new ArgumentException($"Expected exactly one {kind} entry per world {kind}.", parameterName);
        var copy = new SortedDictionary<string, T>(StringComparer.Ordinal);
        foreach (var id in expectedIds)
        {
            if (!source.TryGetValue(id, out var value) || value is null)
                throw new ArgumentException($"Missing entry for {kind} '{id}'.", parameterName);
            copy.Add(id, value);
        }
        return new System.Collections.ObjectModel.ReadOnlyDictionary<string, T>(copy);
    }
}

/// <summary>Current fitness and morale of a player, both within 0-100. OVR is never affected by them.</summary>
public sealed class PlayerCondition
{
    public PlayerCondition(int fitness, int morale)
    {
        Fitness = fitness is >= 0 and <= 100 ? fitness : throw new ArgumentOutOfRangeException(nameof(fitness));
        Morale = morale is >= 0 and <= 100 ? morale : throw new ArgumentOutOfRangeException(nameof(morale));
    }
    public int Fitness { get; }
    public int Morale { get; }
}

/// <summary>Position of the save in the season calendar.</summary>
public sealed class SeasonState
{
    public SeasonState(string seasonId, int day, int currentRound)
    {
        SeasonId = string.IsNullOrWhiteSpace(seasonId) ? throw new ArgumentException("A season id is required.", nameof(seasonId)) : seasonId;
        Day = day >= 0 ? day : throw new ArgumentOutOfRangeException(nameof(day));
        CurrentRound = currentRound >= 0 ? currentRound : throw new ArgumentOutOfRangeException(nameof(currentRound));
    }
    public string SeasonId { get; }
    public int Day { get; }
    public int CurrentRound { get; }
}
