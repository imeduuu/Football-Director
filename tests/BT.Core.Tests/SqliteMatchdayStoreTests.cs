using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BT.Core;
using BT.Core.Competition;
using BT.Core.Domain;
using BT.Core.Rng;
using BT.Core.Sim;
using BT.Data;
using PlayerAttribute = BT.Core.Domain.Attribute;
using Xunit;

namespace BT.Core.Tests;

public sealed class SqliteMatchdayStoreTests
{
    [Fact]
    public void ReplacesStandingsInsideSqliteTransactionAndPersistsRows()
    {
        WithSave(save =>
        {
            Seed(save);
            var table = LeagueStandings.Calculate(new[] { "home", "away" }, new[] { new LeagueResult("home", "away", 2, 0) },
                new PointsRules(3, 1, 0), "league", "season");
            new SqliteMatchdayStore(save.Connection, StoreInjuries).ExecuteTransaction(tx => { tx.ReplaceStandings("league", "season", table); return 0; });
            using var q = save.Connection.CreateCommand(); q.CommandText = "SELECT club_id,played,points FROM standings WHERE season_id='season' ORDER BY club_id;";
            using var r = q.ExecuteReader(); Assert.True(r.Read()); Assert.Equal("away", r.GetString(0)); Assert.Equal(1, r.GetInt32(1)); Assert.Equal(0, r.GetInt32(2));
            Assert.True(r.Read()); Assert.Equal("home", r.GetString(0)); Assert.Equal(3, r.GetInt32(2)); Assert.False(r.Read());
        });
    }

    [Fact]
    public void RollsBackEarlierWritesWhenStandingsReplacementFails()
    {
        WithSave(save =>
        {
            Seed(save);
            var store = new SqliteMatchdayStore(save.Connection, StoreInjuries);
            var invalid = LeagueStandings.Calculate(new[] { "missing-club" }, Array.Empty<LeagueResult>(),
                new PointsRules(3, 1, 0), "league", "season");
            Assert.ThrowsAny<Exception>(() => store.ExecuteTransaction(tx =>
            {
                // DELETE succeeds; inserting a missing club violates the real schema FK.
                tx.ReplaceStandings("league", "season", invalid); return 0;
            }));
            using var verify = save.Connection.CreateCommand(); verify.CommandText = "SELECT count(*) FROM standings WHERE season_id='season' AND club_id='home';";
            Assert.Equal(1L, verify.ExecuteScalar());
        });
    }

    [Fact]
    public void RollsBackAllWorkWhenAnErrorOccursAfterAClosureWrite()
    {
        WithSave(save =>
        {
            Seed(save); var store = new SqliteMatchdayStore(save.Connection, StoreInjuries);
            Assert.Throws<InvalidOperationException>(() => store.ExecuteTransaction<int>(tx =>
            {
                tx.ReplaceStandings("league", "season", Array.Empty<LeagueStanding>());
                throw new InvalidOperationException("injected mid-close failure");
            }));
            using var q = save.Connection.CreateCommand(); q.CommandText = "SELECT count(*) FROM standings WHERE season_id='season';";
            Assert.Equal(2L, q.ExecuteScalar());
        });
    }

    [Theory]
    [InlineData(3, 0L)]   // Approved threshold: 1-3 days Tocando, 4+ Lesionado.
    [InlineData(0, 0L)]   // Every injury is Lesionado.
    [InlineData(30, 0L)]  // Every injury is Tocando.
    public void StoredInjuryAvailabilityFollowsTheSingleConfiguredThreshold(int threshold, long mismatches)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "config", "params.json")))!;
        node["injuries"]!["touchingMaximumDays"] = threshold;
        var injuries = ParamsConfig.LoadJson(node.ToJsonString()).Injuries;
        WithSave(save =>
        {
            SeedMatchday(save.Connection);
            new MatchdayProcessor(new SqliteMatchdayStore(save.Connection, injuries), CreateSimulator())
                .Process(123, "league", 1, 1, "season", "home", new PointsRules(3, 1, 0));
            Assert.True(Convert.ToInt64(Scalar(save.Connection, "SELECT count(*) FROM player_match_injuries;")) > 0);
            Assert.Equal(mismatches, Scalar(save.Connection,
                $"SELECT count(*) FROM player_match_injuries WHERE availability <> CASE WHEN recovery_days <= {threshold} THEN 'tocando' ELSE 'lesionado' END;"));
        });
    }

    [Fact]
    public void MatchdayPersistsResultsEventsAppearancesEffectsFixturesAndStandings()
    {
        WithSave(save =>
        {
            SeedMatchday(save.Connection);
            var result = RunMatchday(save.Connection);
            Assert.Equal(2, result.Matches.Count);
            Assert.Equal(4, result.Standings.Count);
            Assert.Equal(2L, Scalar(save.Connection, "SELECT count(*) FROM matches;"));
            Assert.Equal("1.0.0", Scalar(save.Connection, "SELECT min(rules_version) FROM matches;"));
            Assert.Equal(4L, Scalar(save.Connection, "SELECT count(*) FROM match_team_stats;"));
            Assert.True(Convert.ToInt64(Scalar(save.Connection, "SELECT count(*) FROM match_appearances;")) >= 22);
            Assert.Equal(44L, Scalar(save.Connection, "SELECT count(*) FROM player_match_stats;"));
            Assert.Equal(2L, Scalar(save.Connection, "SELECT count(*) FROM fixtures WHERE status='played';"));
            Assert.Equal(4L, Scalar(save.Connection, "SELECT count(*) FROM standings WHERE played=1;"));
            Assert.True(Convert.ToInt64(Scalar(save.Connection, "SELECT count(*) FROM match_events;")) > 0);
            Assert.Equal(result.Matches.Sum(match => (long)(match.Report ?? match.Headless!.Report).Events.Count), Convert.ToInt64(Scalar(save.Connection, "SELECT count(*) FROM match_event_records;")));
            Assert.Equal(0L, Scalar(save.Connection,
                "SELECT count(*) FROM (SELECT match_id FROM match_event_records GROUP BY match_id HAVING min(event_no)<>1 OR max(event_no)<>count(*));"));
            var reports = result.Matches.Select(match => match.Report ?? match.Headless!.Report).ToArray();
            Assert.Equal(reports.Sum(report => (long)report.Injuries.Count), Convert.ToInt64(Scalar(save.Connection, "SELECT count(*) FROM player_match_injuries;")));
            Assert.Equal(reports.SelectMany(report => report.Injuries).Select(injury => injury.PlayerId).Distinct(StringComparer.Ordinal).Count(), Convert.ToInt32(Scalar(save.Connection, "SELECT count(*) FROM player_availability;")));
            Assert.Equal(0L, Scalar(save.Connection, "SELECT count(*) FROM player_availability a JOIN player_match_injuries i ON i.match_id=a.injury_match_id AND i.event_no=a.injury_event_no WHERE a.days_remaining<>i.recovery_days;"));
            Assert.Equal(reports.SelectMany(report => report.Cards).Select(card => card.PlayerId).Distinct(StringComparer.Ordinal).Count(), Convert.ToInt32(Scalar(save.Connection, "SELECT count(*) FROM player_discipline;")));
            Assert.Equal(0L, Scalar(save.Connection, "SELECT count(*) FROM player_discipline WHERE discipline_id='' OR source_competition_id='' OR rules_package_id='';"));
            Assert.Equal(0L, Scalar(save.Connection, "SELECT count(*) FROM player_discipline WHERE rules_package_id<>'slice-league' OR rule_version<>'1.0.0';"));
            Assert.True(Convert.ToInt32(Scalar(save.Connection, "SELECT min(fit) FROM players;")) < 100);
        });
    }

    [Fact]
    public void RetryReturnsConfirmedResultsWithoutResimulationOrReapplyingEffects()
    {
        WithSave(save =>
        {
            SeedMatchday(save.Connection);
            var first = RunMatchday(save.Connection);
            var playerState = Scalar(save.Connection,
                "SELECT group_concat(player_id || ':' || fit || ':' || morale,'|') FROM (SELECT player_id,fit,morale FROM players ORDER BY player_id);");
            var eventCount = Scalar(save.Connection, "SELECT count(*) FROM match_event_records;");
            using (var duplicate = save.Connection.CreateCommand())
            {
                duplicate.CommandText = @"INSERT INTO matches(match_id,fixture_id,home_club_id,away_club_id,home_score,away_score,seed,engine_version,rules_version,home_xg,away_xg,duration_minutes)
SELECT 'duplicate-result',fixture_id,home_club_id,away_club_id,home_score,away_score,seed,engine_version,rules_version,home_xg,away_xg,duration_minutes
FROM matches WHERE fixture_id='fixture-a';";
                Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => duplicate.ExecuteNonQuery());
            }

            var retry = RunMatchday(save.Connection, new RejectingSimulator());

            Assert.Empty(retry.Matches);
            Assert.Equal(2, retry.ConfirmedResults.Count);
            Assert.Equal(first.ConfirmedResults.Count, retry.ConfirmedResults.Count);
            for (var i = 0; i < first.ConfirmedResults.Count; i++)
            {
                Assert.Equal(first.ConfirmedResults[i].FixtureId, retry.ConfirmedResults[i].FixtureId);
                Assert.Equal(first.ConfirmedResults[i].Result.HomeClubId, retry.ConfirmedResults[i].Result.HomeClubId);
                Assert.Equal(first.ConfirmedResults[i].Result.AwayClubId, retry.ConfirmedResults[i].Result.AwayClubId);
                Assert.Equal(first.ConfirmedResults[i].Result.HomeGoals, retry.ConfirmedResults[i].Result.HomeGoals);
                Assert.Equal(first.ConfirmedResults[i].Result.AwayGoals, retry.ConfirmedResults[i].Result.AwayGoals);
            }
            Assert.Equal(2L, Scalar(save.Connection, "SELECT count(*) FROM matches;"));
            Assert.Equal(2L, Scalar(save.Connection, "SELECT count(DISTINCT fixture_id) FROM matches;"));
            Assert.Equal(eventCount, Scalar(save.Connection, "SELECT count(*) FROM match_event_records;"));
            Assert.Equal(playerState, Scalar(save.Connection,
                "SELECT group_concat(player_id || ':' || fit || ':' || morale,'|') FROM (SELECT player_id,fit,morale FROM players ORDER BY player_id);"));
            Assert.Equal(first.Standings.Select(standing => standing.Points),
                retry.Standings.Select(standing => standing.Points));
        });
    }

    [Fact]
    public void ConcurrentMatchdayClosuresSerializeAndPersistOneResultPerFixture()
    {
        WithSharedSaves((firstSave, secondSave) =>
        {
            SeedMatchday(firstSave.Connection);
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            using var secondStarted = new ManualResetEventSlim();
            var firstSimulator = new BlockingSimulator(CreateSimulator(), entered, release);
            // Dedicated threads: pool-scheduled closures can starve behind CPU-heavy parallel tests.
            var firstTask = StartDedicated(() => RunMatchday(firstSave.Connection, firstSimulator));
            WaitForSignal(entered, firstTask, "the first closure to enter simulation while holding the SQLite write transaction");
            var secondTask = StartDedicated(() =>
            {
                secondStarted.Set();
                return RunMatchday(secondSave.Connection, new RejectingSimulator());
            });

            try
            {
                WaitForSignal(secondStarted, secondTask, "the second closure to start");
                // Negative check: load can only delay the second closure, so this cannot fail spuriously.
                Assert.False(secondTask.Wait(TimeSpan.FromMilliseconds(250)),
                    "The second closure should wait for the first SQLite write transaction.");
            }
            finally
            {
                release.Set();
            }

            Assert.True(Task.WaitAll(new Task[] { firstTask, secondTask }, SafetyNetTimeout),
                $"Safety net: both SQLite closures did not finish within {SafetyNetTimeout.TotalSeconds:0} s after the first transaction was released.");
            var first = firstTask.GetAwaiter().GetResult();
            var second = secondTask.GetAwaiter().GetResult();

            Assert.Equal(2, first.Matches.Count);
            Assert.Equal(2, first.ConfirmedResults.Count);
            Assert.Empty(second.Matches);
            Assert.Equal(2, second.ConfirmedResults.Count);
            Assert.Equal(2, firstSimulator.Calls);
            Assert.Equal(2L, Scalar(firstSave.Connection, "SELECT count(*) FROM matches;"));
            Assert.Equal(2L, Scalar(firstSave.Connection, "SELECT count(DISTINCT fixture_id) FROM matches;"));
            Assert.Equal(0L, Scalar(firstSave.Connection,
                "SELECT count(*) FROM (SELECT match_id,event_no FROM match_event_records GROUP BY match_id,event_no HAVING count(*)>1);"));
        });
    }

    [Fact]
    public void MatchdayAppliesConfiguredFitnessAndResultAndRatingMoraleOnlyToAppearances()
    {
        WithSave(save =>
        {
            SeedMatchday(save.Connection);
            var result = RunMatchday(save.Connection);
            foreach (var match in result.Matches)
            {
                var report = match.Report ?? match.Headless!.Report;
                foreach (var (club, team, ownGoals, opponentGoals) in new[]
                {
                    (match.Fixture.HomeClubId, report.Home, report.Score.HomeGoals, report.Score.AwayGoals),
                    (match.Fixture.AwayClubId, report.Away, report.Score.AwayGoals, report.Score.HomeGoals)
                })
                {
                    foreach (var appearance in team.Ratings)
                    {
                        using var q = save.Connection.CreateCommand();
                        q.CommandText = @"SELECT p.fit,p.morale,p.ovr,a.value,s.fitness,s.morale FROM players p
JOIN fixture_match_player_attributes a ON a.fixture_id=$fixture AND a.club_id=p.club_id AND a.player_id=p.player_id AND a.attribute='Stamina'
JOIN fixture_match_players s ON s.fixture_id=a.fixture_id AND s.club_id=a.club_id AND s.player_id=a.player_id
WHERE p.player_id=$player AND p.club_id=$club;";
                        q.Parameters.AddWithValue("$fixture", match.Fixture.MatchId);
                        q.Parameters.AddWithValue("$player", appearance.PlayerId); q.Parameters.AddWithValue("$club", club);
                        using var reader = q.ExecuteReader(); Assert.True(reader.Read());
                        var fit = reader.GetInt32(0); var morale = reader.GetInt32(1); var ovr = reader.GetInt32(2); var stamina = reader.GetInt32(3);
                        var originalFit = reader.GetInt32(4); var originalMorale = reader.GetInt32(5);
                        var expectedFit = Math.Clamp((int)Math.Round(originalFit - appearance.MinutesPlayed / 90.0 * (28 - stamina / 6.0) * report.FitnessIntensity, MidpointRounding.AwayFromZero), 0, 100);
                        var delta = ownGoals > opponentGoals ? 4 : ownGoals < opponentGoals ? -4 : 0;
                        if (appearance.Rating > 7.5) delta += 3;
                        Assert.Equal(expectedFit, fit);
                        Assert.Equal(Math.Clamp(originalMorale + delta, 0, 100), morale);
                        Assert.Equal(60, ovr);
                        Assert.InRange(fit, 0, 100); Assert.InRange(morale, 0, 100);
                    }
                    Assert.DoesNotContain(team.Ratings, rating => rating.PlayerId.EndsWith("bench", StringComparison.Ordinal));
                }
            }
            Assert.Equal(0L, Scalar(save.Connection, "SELECT count(*) FROM match_appearances a JOIN fixture_match_players p ON p.fixture_id=a.match_id AND p.player_id=a.player_id WHERE p.is_starter=0;"));
            Assert.Equal(4L, Scalar(save.Connection, "SELECT count(*) FROM fixture_match_players p JOIN players x ON x.player_id=p.player_id WHERE p.is_starter=0 AND x.fit=100 AND x.morale=60 AND NOT EXISTS(SELECT 1 FROM match_appearances a WHERE a.match_id=p.fixture_id AND a.player_id=p.player_id);"));
        });
    }

    [Fact]
    public void PendingDisciplineBanIsConsumedInsideTheMatchdayTransaction()
    {
        WithSave(save =>
        {
            SeedMatchday(save.Connection);
            using (var insert = save.Connection.CreateCommand())
            {
                insert.CommandText = @"INSERT INTO player_discipline
(player_id,accumulation_group,yellow_count,service_competition_id,pending_matches,cause,origin_fixture_id,rule_version,discipline_id,source_competition_id,rules_package_id)
VALUES('ah0','league',0,'league',1,'directRed','fixture-a','1.0.0','ah0:league:league','league','slice-league');";
                insert.ExecuteNonQuery();
            }

            RunMatchday(save.Connection);

            using var verify = save.Connection.CreateCommand();
            verify.CommandText = "SELECT pending_matches FROM player_discipline WHERE player_id='ah0';";
            Assert.Equal(0L, Convert.ToInt64(verify.ExecuteScalar()));
        });
    }

    [Fact]
    public void RollsBackWholeMatchdayWhenSecondMatchWriteFails()
    {
        WithSave(save =>
        {
            SeedMatchday(save.Connection);
            using (var trigger = save.Connection.CreateCommand())
            { trigger.CommandText = "CREATE TRIGGER fail_second_match BEFORE INSERT ON matches WHEN NEW.fixture_id='fixture-b' BEGIN SELECT RAISE(ABORT,'injected second-match failure'); END;"; trigger.ExecuteNonQuery(); }
            Assert.ThrowsAny<Exception>(() => RunMatchday(save.Connection));
            Assert.Equal(0L, Scalar(save.Connection, "SELECT count(*) FROM matches;"));
            Assert.Equal(0L, Scalar(save.Connection, "SELECT count(*) FROM match_appearances;"));
            Assert.Equal(0L, Scalar(save.Connection, "SELECT count(*) FROM match_events;"));
            Assert.Equal(0L, Scalar(save.Connection, "SELECT count(*) FROM fixtures WHERE status='played';"));
            Assert.Equal(4L, Scalar(save.Connection, "SELECT count(*) FROM standings WHERE played=0;"));
            Assert.Equal(100L, Scalar(save.Connection, "SELECT min(fit) FROM players;"));
        });
    }

    [Fact]
    public void RollsBackPersistedMatchesWhenStandingsRebuildFails()
    {
        WithSave(save =>
        {
            SeedMatchday(save.Connection);
            using (var trigger = save.Connection.CreateCommand())
            { trigger.CommandText = "CREATE TRIGGER fail_standings BEFORE INSERT ON standings WHEN NEW.season_id='season' BEGIN SELECT RAISE(ABORT,'injected standings failure'); END;"; trigger.ExecuteNonQuery(); }
            Assert.ThrowsAny<Exception>(() => RunMatchday(save.Connection));
            Assert.Equal(0L, Scalar(save.Connection, "SELECT count(*) FROM matches;"));
            Assert.Equal(0L, Scalar(save.Connection, "SELECT count(*) FROM match_appearances;"));
            Assert.Equal(0L, Scalar(save.Connection, "SELECT count(*) FROM match_events;"));
            Assert.Equal(0L, Scalar(save.Connection, "SELECT count(*) FROM fixtures WHERE status='played';"));
            Assert.Equal(4L, Scalar(save.Connection, "SELECT count(*) FROM standings WHERE played=0;"));
            Assert.Equal(100L, Scalar(save.Connection, "SELECT min(fit) FROM players;"));
        });
    }

    // Coordination uses explicit signals; this timeout only stops a deadlocked test from hanging the run.
    private static readonly TimeSpan SafetyNetTimeout = TimeSpan.FromSeconds(60);

    private static Task<T> StartDedicated<T>(Func<T> work) =>
        Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>Waits for a signal, surfacing the owner's real exception if it fails before signalling.</summary>
    private static void WaitForSignal(ManualResetEventSlim signal, Task owner, string description)
    {
        var index = WaitHandle.WaitAny(new[] { signal.WaitHandle, ((IAsyncResult)owner).AsyncWaitHandle }, SafetyNetTimeout);
        if (signal.IsSet) return;
        if (index != WaitHandle.WaitTimeout)
        {
            owner.GetAwaiter().GetResult();
            Assert.Fail($"The task finished without signalling {description}.");
        }
        Assert.Fail($"Safety net: timed out after {SafetyNetTimeout.TotalSeconds:0} s waiting for {description}.");
    }

    private static object? Scalar(Microsoft.Data.Sqlite.SqliteConnection connection, string sql)
    { using var q = connection.CreateCommand(); q.CommandText = sql; return q.ExecuteScalar(); }

    private static void SeedMatchday(Microsoft.Data.Sqlite.SqliteConnection connection)
    {
        using (var q = connection.CreateCommand())
        {
            q.CommandText = @"INSERT INTO clubs VALUES('home','Home','Lumenia'),('away','Away','Lumenia'),('home2','Home 2','Lumenia'),('away2','Away 2','Lumenia');
INSERT INTO fixtures(fixture_id,season_id,round_no,home_club_id,away_club_id,scheduled_day) VALUES('fixture-a','season',1,'home','away',1),('fixture-b','season',1,'home2','away2',1);
INSERT INTO standings(season_id,club_id,played,won,drawn,lost,goals_for,goals_against,points) VALUES('season','home',0,0,0,0,0,0,0),('season','away',0,0,0,0,0,0,0),('season','home2',0,0,0,0,0,0,0),('season','away2',0,0,0,0,0,0,0);";
            q.ExecuteNonQuery();
        }
        var formations = FormationCatalog.Load(Path.Combine(AppContext.BaseDirectory, "config", "formations.json"));
        var points = formations["4-3-3"].Points;
        var attributes = Enum.GetValues(typeof(PlayerAttribute)).Cast<PlayerAttribute>().ToDictionary(a => a, _ => 60);
        var snapshots = new SqliteMatchInputStore(connection);
        foreach (var (fixture, home, away, prefix) in new[] { ("fixture-a", "home", "away", "a"), ("fixture-b", "home2", "away2", "b") })
        {
            MatchTeamInput Team(string club, string side)
            {
                var players = new MatchPlayerInput[11];
                for (var i = 0; i < 11; i++)
                {
                    var id = prefix + side + i; players[i] = new MatchPlayerInput(id, points[i].Position, attributes, i == 0 ? 0 : 85, 100);
                    using var insert = connection.CreateCommand(); insert.CommandText = "INSERT INTO players(player_id,club_id,full_name,age,nationality,position,ovr,fit,morale) VALUES($id,$club,$name,24,'Lumenia',$position,60,100,60);";
                    insert.Parameters.AddWithValue("$id", id); insert.Parameters.AddWithValue("$club", club); insert.Parameters.AddWithValue("$name", id); insert.Parameters.AddWithValue("$position", DbPosition(points[i].Position)); insert.ExecuteNonQuery();
                }
                var substituteId = prefix + side + "bench";
                using (var insert = connection.CreateCommand()) { insert.CommandText = "INSERT INTO players(player_id,club_id,full_name,age,nationality,position,ovr,fit,morale) VALUES($id,$club,$name,24,'Lumenia','ST',60,100,60);"; insert.Parameters.AddWithValue("$id", substituteId); insert.Parameters.AddWithValue("$club", club); insert.Parameters.AddWithValue("$name", substituteId); insert.ExecuteNonQuery(); }
                var substitute = new MatchPlayerInput(substituteId, Position.Striker, attributes, 85, 60);
                return new MatchTeamInput(club, players, new[] { substitute }, new MatchTactics("4-3-3", TacticalMentality.Balanced, PassingStyle.Mixed, PressingStyle.Medium, DefensiveLine.Normal, TeamWidth.Normal));
            }
            var seed = SeedDeriver.MatchSeed(123, "league", 1, 1, fixture);
            var input = new MatchInput(Team(home, "h"), Team(away, "v"), seed, EngineVersion.V10_10);
            snapshots.Save(fixture, "league", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "config", "competitions", "slice-league.v1.json")), input);
        }
    }

    private static string DbPosition(Position p) => p switch
    { Position.Goalkeeper => "GK", Position.CentreBack => "CB", Position.LeftBack => "LB", Position.RightBack => "RB", Position.DefensiveMidfielder => "DM", Position.CentralMidfielder => "CM", Position.AttackingMidfielder => "AM", Position.LeftWinger => "LW", Position.RightWinger => "RW", Position.Striker => "ST", _ => throw new ArgumentOutOfRangeException(nameof(p)) };

    private static MatchdayResult RunMatchday(Microsoft.Data.Sqlite.SqliteConnection connection,
        IMatchdaySimulator? simulator = null)
    {
        return new MatchdayProcessor(new SqliteMatchdayStore(connection, StoreInjuries), simulator ?? CreateSimulator())
            .Process(123, "league", 1, 1, "season", "home", new PointsRules(3, 1, 0));
    }

    private static InjuryParams StoreInjuries =>
        ParamsConfig.Load(Path.Combine(AppContext.BaseDirectory, "config", "params.json")).Injuries;

    private static MatchdaySimulator CreateSimulator() =>
        new(ParamsConfig.Load(Path.Combine(AppContext.BaseDirectory, "config", "params.json")),
            FormationCatalog.Load(Path.Combine(AppContext.BaseDirectory, "config", "formations.json")));

    private static void Seed(SqliteSaveDatabase save)
    {
        using var q = save.Connection.CreateCommand();
        q.CommandText = @"INSERT INTO clubs VALUES('home','Home','Lumenia'),('away','Away','Lumenia');
INSERT INTO standings(season_id,club_id,played,won,drawn,lost,goals_for,goals_against,points) VALUES('season','home',0,0,0,0,0,0,0),('season','away',0,0,0,0,0,0,0);";
        q.ExecuteNonQuery();
    }

    private static void WithSave(Action<SqliteSaveDatabase> test)
    {
        var path = Path.Combine(Path.GetTempPath(), "bt-matchday-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try { using var save = SqliteSaveDatabase.Open(path); test(save); }
        finally { if (File.Exists(path)) File.Delete(path); if (File.Exists(path + "-wal")) File.Delete(path + "-wal"); if (File.Exists(path + "-shm")) File.Delete(path + "-shm"); }
    }

    private static void WithSharedSaves(Action<SqliteSaveDatabase, SqliteSaveDatabase> test)
    {
        var path = Path.Combine(Path.GetTempPath(), "bt-concurrent-matchday-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            using var first = SqliteSaveDatabase.Open(path);
            using var second = SqliteSaveDatabase.Open(path);
            test(first, second);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(path + "-wal")) File.Delete(path + "-wal");
            if (File.Exists(path + "-shm")) File.Delete(path + "-shm");
        }
    }

    private sealed class RejectingSimulator : IMatchdaySimulator
    {
        public MatchReport SimulateFull(MatchInput input) => throw new InvalidOperationException("A confirmed match must not be simulated again.");
        public HeadlessMatchResult SimulateHeadless(MatchInput input) => throw new InvalidOperationException("A confirmed match must not be simulated again.");
    }

    private sealed class BlockingSimulator : IMatchdaySimulator
    {
        private readonly IMatchdaySimulator _inner;
        private readonly ManualResetEventSlim _entered;
        private readonly ManualResetEventSlim _release;
        private int _calls;

        public BlockingSimulator(IMatchdaySimulator inner, ManualResetEventSlim entered, ManualResetEventSlim release)
        {
            _inner = inner;
            _entered = entered;
            _release = release;
        }

        public int Calls => Volatile.Read(ref _calls);

        public MatchReport SimulateFull(MatchInput input)
        {
            BlockFirstCall();
            return _inner.SimulateFull(input);
        }

        public HeadlessMatchResult SimulateHeadless(MatchInput input)
        {
            BlockFirstCall();
            return _inner.SimulateHeadless(input);
        }

        private void BlockFirstCall()
        {
            if (Interlocked.Increment(ref _calls) != 1) return;
            _entered.Set();
            if (!_release.Wait(SafetyNetTimeout))
                throw new TimeoutException($"Safety net: the first match simulation was not released within {SafetyNetTimeout.TotalSeconds:0} s.");
        }
    }
}
