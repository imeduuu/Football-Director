using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BT.Core;
using BT.Core.Competition;
using BT.Core.Domain;
using BT.Core.Rng;
using BT.Core.Sim;
using PlayerAttribute = BT.Core.Domain.Attribute;

namespace BT.Tests.Shared;

/// <summary>
/// Test-only orchestration of a full National Cup (no production orchestration exists yet):
/// each tie is simulated headless as a knockout; winner = higher score, else the shootout winner.
/// Linked into BT.Core.Tests and Invariants so both use the same logic.
/// </summary>
internal static class NationalCupSimulation
{
    public static CupClub[] FortyClubs() => Enumerable.Range(1, 40)
        .Select(i => i <= 20
            ? new CupClub($"F{i:D2}", 1, i, 100 - i)
            : new CupClub($"S{i - 20:D2}", 2, i - 20, i - 20))
        .ToArray();

    public static CupRunResult Run(EngineVersion version, ulong worldSeed = 20261210, int season = 1)
    {
        var config = Path.Combine(AppContext.BaseDirectory, "config");
        var formations = FormationCatalog.Load(Path.Combine(config, "formations.json"));
        var simulator = new MatchdaySimulator(ParamsConfig.Load(Path.Combine(config, "params.json")), formations);
        var clubs = FortyClubs();
        var byId = clubs.ToDictionary(c => c.ClubId, StringComparer.Ordinal);
        var played = new List<string>();
        var rounds = new List<CupRoundKind>();
        var extraTimeMatches = 0;
        var shootouts = 0;

        IReadOnlyList<CupClub> Play(CupRound round)
        {
            rounds.Add(round.Kind);
            var winners = new List<CupClub>();
            foreach (var match in round.Matches)
            {
                var input = new MatchInput(CupTeam(match.Home.ClubId, formations), CupTeam(match.Away.ClubId, formations),
                    SeedDeriver.MatchSeed(worldSeed, "national-cup", season, match.Week, match.MatchId), version,
                    isNeutralVenue: match.NeutralVenue, isKnockout: true);
                var result = simulator.SimulateHeadless(input);
                played.Add(match.MatchId);
                if (result.Report.DurationMinutes >= 120) extraTimeMatches++;
                if (result.Report.Shootout is not null) shootouts++;
                string winnerId;
                if (result.Score.HomeGoals != result.Score.AwayGoals)
                    winnerId = result.Score.HomeGoals > result.Score.AwayGoals ? match.Home.ClubId : match.Away.ClubId;
                else
                    winnerId = result.Report.Shootout?.WinnerTeamId
                        ?? throw new InvalidOperationException($"Cup match {match.MatchId} ended tied without a shootout winner.");
                if (winnerId != match.Home.ClubId && winnerId != match.Away.ClubId)
                    throw new InvalidOperationException($"Cup match {match.MatchId} produced a winner outside the tie: {winnerId}.");
                winners.Add(byId[winnerId]);
            }
            return winners;
        }

        var preliminaryWinners = Play(NationalCup.CreatePreliminary(clubs, false, worldSeed, season));
        var survivors = Play(NationalCup.CreateRoundOf32(clubs, preliminaryWinners.Select(c => c.ClubId), worldSeed, season));
        foreach (var kind in new[] { CupRoundKind.RoundOf16, CupRoundKind.QuarterFinal, CupRoundKind.SemiFinal, CupRoundKind.Final })
            survivors = Play(NationalCup.Draw(kind, survivors, worldSeed, season));

        return new CupRunResult(played, rounds, survivors.Select(c => c.ClubId).ToArray(), extraTimeMatches, shootouts);
    }

    private static MatchTeamInput CupTeam(string clubId, FormationCatalog formations)
    {
        var attributes = Enum.GetValues(typeof(PlayerAttribute)).Cast<PlayerAttribute>().ToDictionary(a => a, _ => 60);
        var points = formations["4-4-2"].Points;
        var starters = points.Select((point, index) => new MatchPlayerInput(
            clubId + "-" + index, point.Position, attributes, 90, 60)).ToArray();
        return new MatchTeamInput(clubId, starters, Array.Empty<MatchPlayerInput>(),
            new MatchTactics("4-4-2", TacticalMentality.Balanced, PassingStyle.Mixed,
                PressingStyle.Medium, DefensiveLine.Normal, TeamWidth.Normal));
    }
}

internal sealed class CupRunResult
{
    public CupRunResult(IReadOnlyList<string> playedMatchIds, IReadOnlyList<CupRoundKind> rounds,
        IReadOnlyList<string> survivors, int extraTimeMatches, int shootouts)
    {
        PlayedMatchIds = playedMatchIds;
        Rounds = rounds;
        Survivors = survivors;
        ExtraTimeMatches = extraTimeMatches;
        Shootouts = shootouts;
    }

    public IReadOnlyList<string> PlayedMatchIds { get; }
    public IReadOnlyList<CupRoundKind> Rounds { get; }
    public IReadOnlyList<string> Survivors { get; }
    public int ExtraTimeMatches { get; }
    public int Shootouts { get; }
}
