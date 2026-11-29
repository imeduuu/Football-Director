using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BT.Core.Competition;
using BT.Core.Rng;
using BT.Core.Sim;
using BT.Core.Domain;
using Xunit;
using PlayerAttribute = BT.Core.Domain.Attribute;

namespace BT.Core.Tests;

public sealed class MatchdayProcessorTests
{
    [Fact]
    public void AlreadyProcessedFixturesAreNotSimulatedAndStandingsAreRebuilt()
    {
        var tx = new FakeTransaction();
        var processor = new MatchdayProcessor(new FakeStore(tx), new ThrowingSimulator());

        var result = processor.Process(12, "league", 1, 1, "season-1", "club-a",
            new PointsRules(3, 1, 0));

        Assert.Empty(result.Matches);
        Assert.Equal(2, result.Standings.Count);
        Assert.Single(result.ConfirmedResults);
        Assert.Equal("match-1", result.ConfirmedResults[0].FixtureId);
        Assert.Equal(2, result.ConfirmedResults[0].Result.HomeGoals);
        Assert.True(tx.StandingsReplaced);
        Assert.Equal(0, tx.AppliedMatches);
    }

    [Fact]
    public void RejectsInconsistentMatchdayBeforeSimulatingAnyFixture()
    {
        var tx = new FakeTransaction
        {
            Fixtures = new[]
            {
                new MatchdayFixture("match-1", "club-a", "club-b", MatchCompetition.League),
                new MatchdayFixture("match-2", "club-c", "club-a", MatchCompetition.League)
            }
        };
        var processor = new MatchdayProcessor(new FakeStore(tx), new ThrowingSimulator());

        Assert.Throws<InvalidOperationException>(() => processor.Process(12, "league", 1, 1,
            "season-1", "club-a", new PointsRules(3, 1, 0)));
        Assert.Equal(0, tx.AppliedMatches);
    }

    [Fact]
    public void ProcessesMixedRoundWithFullUserMatchAndHeadlessOtherMatches()
    {
        var tx = new MixedFakeTransaction();
        var simulator = new RecordingSimulator(CreateSimulator());
        var processor = new MatchdayProcessor(new FakeStore(tx), simulator);

        var result = processor.Process(123, "league", 1, 1, "season-1", "club-a",
            new PointsRules(3, 1, 0));

        Assert.Equal(2, result.Matches.Count);
        Assert.Equal(1, simulator.FullCalls);
        Assert.Equal(1, simulator.HeadlessCalls);
        Assert.True(result.Matches.All(match => match.Score is not null));
        Assert.Single(result.Matches, match => match.IsUserMatch);
        Assert.True(tx.StandingsReplaced);
        Assert.Equal(2, tx.AppliedMatches);
    }

    [Fact]
    public void RejectsSimulatorReportWithASeedThatDiffersFromTheFixtureSeed()
    {
        var tx = new MixedFakeTransaction();
        var processor = new MatchdayProcessor(new FakeStore(tx), new WrongSeedSimulator(CreateSimulator()));

        Assert.Throws<InvalidOperationException>(() => processor.Process(123, "league", 1, 1,
            "season-1", "club-a", new PointsRules(3, 1, 0)));
    }

    private static MatchdaySimulator CreateSimulator() => new(
        ParamsConfig.Load(Path.Combine(AppContext.BaseDirectory, "config", "params.json")),
        FormationCatalog.Load(Path.Combine(AppContext.BaseDirectory, "config", "formations.json")));

    private sealed class MixedFakeTransaction : IMatchdayTransaction
    {
        public IReadOnlyList<MatchdayFixture> Fixtures { get; } = new[]
        {
            new MatchdayFixture("match-a", "club-a", "club-b", MatchCompetition.League),
            new MatchdayFixture("match-b", "club-c", "club-d", MatchCompetition.League)
        };
        public bool StandingsReplaced { get; private set; }
        public int AppliedMatches { get; private set; }
        public IReadOnlyList<MatchdayFixture> GetFixtures(string competitionId, string seasonId, int round) => Fixtures;
        public bool IsMatchProcessed(string matchId) => false;
        public MatchInput CreateMatchInput(MatchdayFixture fixture, ulong seed, bool isUserMatch)
        {
            var attributes = Enum.GetValues(typeof(PlayerAttribute)).Cast<PlayerAttribute>()
                .ToDictionary(attribute => attribute, _ => 60);
            var points = FormationCatalog.Load(Path.Combine(AppContext.BaseDirectory, "config", "formations.json"))["4-3-3"].Points;
            MatchTeamInput Team(string clubId, string prefix) => new(
                clubId,
                points.Select((point, index) => new MatchPlayerInput(prefix + index, point.Position, attributes, 80, 60)).ToArray(),
                Array.Empty<MatchPlayerInput>(),
                new MatchTactics("4-3-3", TacticalMentality.Balanced, PassingStyle.Mixed,
                    PressingStyle.Medium, DefensiveLine.Normal, TeamWidth.Normal));
            return fixture.MatchId == "match-a"
                ? new MatchInput(Team(fixture.HomeClubId, "ah"), Team(fixture.AwayClubId, "av"), seed, EngineVersion.V10_10)
                : new MatchInput(Team(fixture.HomeClubId, "bh"), Team(fixture.AwayClubId, "bv"), seed, EngineVersion.V10_10);
        }
        public void ApplyMatch(ProcessedMatch match) => AppliedMatches++;
        public IReadOnlyList<ConfirmedMatchResult> GetConfirmedMatchResults(string competitionId, string seasonId, int round) =>
            Array.Empty<ConfirmedMatchResult>();
        public IReadOnlyList<LeagueResult> GetCompletedLeagueResults(string competitionId, string seasonId) =>
            Array.Empty<LeagueResult>();
        public IReadOnlyList<string> GetClubIds(string competitionId, string seasonId) =>
            new[] { "club-a", "club-b", "club-c", "club-d" };
        public void ReplaceStandings(string competitionId, string seasonId, IReadOnlyList<LeagueStanding> standings) =>
            StandingsReplaced = true;
    }

    private sealed class RecordingSimulator : IMatchdaySimulator
    {
        private readonly IMatchdaySimulator _inner;
        public RecordingSimulator(IMatchdaySimulator inner) => _inner = inner;
        public int FullCalls { get; private set; }
        public int HeadlessCalls { get; private set; }
        public MatchReport SimulateFull(MatchInput input)
        {
            FullCalls++;
            return _inner.SimulateFull(input);
        }
        public HeadlessMatchResult SimulateHeadless(MatchInput input)
        {
            HeadlessCalls++;
            return _inner.SimulateHeadless(input);
        }
    }

    private sealed class WrongSeedSimulator : IMatchdaySimulator
    {
        private readonly IMatchdaySimulator _inner;
        public WrongSeedSimulator(IMatchdaySimulator inner) => _inner = inner;
        public MatchReport SimulateFull(MatchInput input)
        {
            var report = _inner.SimulateFull(input);
            return new MatchReport(report.Score, report.Goalscorers, report.Events, report.Home, report.Away,
                report.DurationMinutes, null, input.Seed + 1, report.EngineVersion,
                report.RegulationScore, report.FitnessIntensity);
        }
        public HeadlessMatchResult SimulateHeadless(MatchInput input)
        {
            var report = SimulateFull(input);
            return report.ToHeadlessResult();
        }
    }

    private sealed class FakeStore : IMatchdayStore
    {
        private readonly IMatchdayTransaction _transaction;
        public FakeStore(IMatchdayTransaction transaction) => _transaction = transaction;
        public T ExecuteTransaction<T>(Func<IMatchdayTransaction, T> operation) => operation(_transaction);
    }

    private sealed class FakeTransaction : IMatchdayTransaction
    {
        public IReadOnlyList<MatchdayFixture> Fixtures { get; set; } =
            new[] { new MatchdayFixture("match-1", "club-a", "club-b", MatchCompetition.League, isProcessed: true) };
        public bool StandingsReplaced { get; private set; }
        public int AppliedMatches { get; private set; }
        public IReadOnlyList<MatchdayFixture> GetFixtures(string competitionId, string seasonId, int round) =>
            Fixtures;
        public bool IsMatchProcessed(string matchId) => matchId == "match-1";
        public MatchInput CreateMatchInput(MatchdayFixture fixture, ulong seed, bool isUserMatch) =>
            throw new InvalidOperationException("Processed matches must not be prepared for simulation.");
        public void ApplyMatch(ProcessedMatch match) => AppliedMatches++;
        public IReadOnlyList<ConfirmedMatchResult> GetConfirmedMatchResults(string competitionId, string seasonId, int round) =>
            new[] { new ConfirmedMatchResult("match-1", new LeagueResult("club-a", "club-b", 2, 1)) };
        public IReadOnlyList<LeagueResult> GetCompletedLeagueResults(string competitionId, string seasonId) =>
            Array.Empty<LeagueResult>();
        public IReadOnlyList<string> GetClubIds(string competitionId, string seasonId) => new[] { "club-a", "club-b" };
        public void ReplaceStandings(string competitionId, string seasonId, IReadOnlyList<LeagueStanding> standings) =>
            StandingsReplaced = true;
    }

    private sealed class ThrowingSimulator : IMatchdaySimulator
    {
        public MatchReport SimulateFull(MatchInput input) => throw new InvalidOperationException("Must not simulate.");
        public HeadlessMatchResult SimulateHeadless(MatchInput input) => throw new InvalidOperationException("Must not simulate.");
    }
}
