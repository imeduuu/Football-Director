using System;
using System.IO;
using System.Linq;
using BT.Core;
using BT.Core.Competition;
using BT.Core.Domain;
using BT.Core.Rng;
using BT.Core.Sim;
using BT.Data;
using Microsoft.Data.Sqlite;
using Xunit;
using PlayerAttribute = BT.Core.Domain.Attribute;

namespace BT.Core.Tests;

/// <summary>E05-11 end to end through the real persistence path: MatchdayProcessor + SqliteMatchdayStore (FIT wear, statistics).</summary>
public sealed class KnockoutExtraTimeStoreTests
{
    private const int Stamina = 60;
    private const int OriginalFitness = 100;

    [Theory]
    [InlineData(EngineVersion.V10_11)]
    [InlineData(EngineVersion.V10_12)]
    public void TiedKnockoutPersistsExtraTimeWearAndExcludesShootoutKicksFromStatistics(EngineVersion version)
    {
        var simulator = CreateSimulator();
        var (worldSeed, expectedFullReport) = FindTiedWorldSeed(simulator, version);
        var regular = simulator.SimulateFull(Input(SeedFor(worldSeed), version, knockout: false));
        Assert.True(expectedFullReport.DurationMinutes >= 120);
        Assert.Equal(regular.DurationMinutes + 30, expectedFullReport.DurationMinutes);

        WithSave(save =>
        {
            SeedFixture(save.Connection, version, SeedFor(worldSeed));
            new MatchdayProcessor(new SqliteMatchdayStore(save.Connection, StoreInjuries), simulator)
                .Process(worldSeed, "league", 1, 1, "season", "home", new PointsRules(3, 1, 0));

            var report = expectedFullReport;
            Assert.Equal(report.Score.HomeGoals, Convert.ToInt32(Scalar(save.Connection, "SELECT home_score FROM matches;")));
            Assert.Equal(report.Score.AwayGoals, Convert.ToInt32(Scalar(save.Connection, "SELECT away_score FROM matches;")));
            // The persisted score is the tied score (shootout kicks are not goals) and the shootout was needed.
            Assert.Equal(Scalar(save.Connection, "SELECT home_score FROM matches;"), Scalar(save.Connection, "SELECT away_score FROM matches;"));
            Assert.NotNull(report.Shootout);

            var starters = report.Home.Ratings.Concat(report.Away.Ratings).Where(r => r.Started && r.MinutesPlayed == report.DurationMinutes).ToArray();
            Assert.NotEmpty(starters);
            var checkedWear = 0;
            foreach (var starter in starters)
            {
                var fit = Convert.ToInt32(Scalar(save.Connection, $"SELECT fit FROM players WHERE player_id='{starter.PlayerId}';"));
                var original = Convert.ToInt32(Scalar(save.Connection, $"SELECT fitness FROM fixture_match_players WHERE player_id='{starter.PlayerId}';"));
                Assert.Equal(OriginalFitness, original);
                var extraTimeFit = Math.Clamp((int)Math.Round(original - report.DurationMinutes / 90.0 * (28 - Stamina / 6.0) * report.FitnessIntensity, MidpointRounding.AwayFromZero), 0, 100);
                var regularFit = Math.Clamp((int)Math.Round(original - regular.DurationMinutes / 90.0 * (28 - Stamina / 6.0) * regular.FitnessIntensity, MidpointRounding.AwayFromZero), 0, 100);
                Assert.Equal(extraTimeFit, fit);
                Assert.True(fit < regularFit, "A 120+ minute starter must be more worn than after regular time.");
                checkedWear++;
            }
            Assert.True(checkedWear >= 10);

            var scoreSum = report.Score.HomeGoals + report.Score.AwayGoals;
            Assert.Equal((long)scoreSum, Scalar(save.Connection, "SELECT coalesce(sum(goals),0) FROM player_match_stats;"));
            Assert.Equal((long)scoreSum, Scalar(save.Connection, "SELECT count(*) FROM match_event_records WHERE event_type IN ('Goal','OwnGoal');"));
            Assert.Equal((long)scoreSum, Scalar(save.Connection, "SELECT count(*) FROM match_events WHERE event_type='goal';"));
            Assert.Equal(0L, Scalar(save.Connection, "SELECT count(*) FROM match_appearances WHERE minutes_played>120;"));
            Assert.Equal(120L, Scalar(save.Connection, "SELECT duration_minutes FROM matches;"));
            // Shootout misses are only recorded as events; they never become shots or goals.
            Assert.Equal((long)report.Events.Count(e => e.Type == MatchEventType.PenaltyMiss),
                Scalar(save.Connection, "SELECT count(*) FROM match_event_records WHERE event_type='PenaltyMiss';"));
            Assert.Equal((long)report.Home.Shots + report.Away.Shots, Scalar(save.Connection, "SELECT sum(shots) FROM match_team_stats;"));
        });
    }

    private static ulong SeedFor(ulong worldSeed) => SeedDeriver.MatchSeed(worldSeed, "league", 1, 1, "fixture-k");

    private static (ulong WorldSeed, MatchReport Report) FindTiedWorldSeed(MatchdaySimulator simulator, EngineVersion version)
    {
        for (ulong world = 1; world <= 2000; world++)
        {
            var regular = simulator.SimulateFull(Input(SeedFor(world), version, knockout: false));
            if (regular.Score.HomeGoals != regular.Score.AwayGoals) continue;
            var full = simulator.SimulateFull(Input(SeedFor(world), version, knockout: true));
            if (full.Shootout is not null) return (world, full);
        }
        throw new InvalidOperationException("No tied knockout world seed found among the fixed candidates.");
    }

    private static MatchInput Input(ulong seed, EngineVersion version, bool knockout) =>
        new(Team("home", "h"), Team("away", "v"), seed, version, isKnockout: knockout);

    private static MatchTeamInput Team(string club, string prefix)
    {
        var formations = FormationCatalog.Load(Path.Combine(AppContext.BaseDirectory, "config", "formations.json"));
        var attributes = Enum.GetValues(typeof(PlayerAttribute)).Cast<PlayerAttribute>().ToDictionary(a => a, _ => Stamina);
        var points = formations["4-4-2"].Points;
        var starters = points.Select((point, i) => new MatchPlayerInput(prefix + i, point.Position, attributes, OriginalFitness, 60)).ToArray();
        return new MatchTeamInput(club, starters, Array.Empty<MatchPlayerInput>(),
            new MatchTactics("4-4-2", TacticalMentality.Balanced, PassingStyle.Mixed, PressingStyle.Medium, DefensiveLine.Normal, TeamWidth.Normal));
    }

    private static void SeedFixture(SqliteConnection connection, EngineVersion version, ulong seed)
    {
        using (var q = connection.CreateCommand())
        {
            q.CommandText = @"INSERT INTO clubs VALUES('home','Home','Lumenia'),('away','Away','Lumenia');
INSERT INTO fixtures(fixture_id,season_id,round_no,home_club_id,away_club_id,scheduled_day) VALUES('fixture-k','season',1,'home','away',1);
INSERT INTO standings(season_id,club_id,played,won,drawn,lost,goals_for,goals_against,points) VALUES('season','home',0,0,0,0,0,0,0),('season','away',0,0,0,0,0,0,0);";
            q.ExecuteNonQuery();
        }
        var input = Input(seed, version, knockout: true);
        foreach (var (club, team) in new[] { ("home", input.HomeTeam), ("away", input.AwayTeam) })
            foreach (var player in team.Starters)
            {
                using var insert = connection.CreateCommand();
                insert.CommandText = "INSERT INTO players(player_id,club_id,full_name,age,nationality,position,ovr,fit,morale) VALUES($id,$club,$id,24,'Lumenia',$position,60,100,60);";
                insert.Parameters.AddWithValue("$id", player.PlayerId); insert.Parameters.AddWithValue("$club", club);
                insert.Parameters.AddWithValue("$position", DbPosition(player.Position)); insert.ExecuteNonQuery();
            }
        new SqliteMatchInputStore(connection).Save("fixture-k", "league",
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "config", "competitions", "slice-league.v1.json")), input);
    }

    private static string DbPosition(Position p) => p switch
    { Position.Goalkeeper => "GK", Position.CentreBack => "CB", Position.LeftBack => "LB", Position.RightBack => "RB", Position.DefensiveMidfielder => "DM", Position.CentralMidfielder => "CM", Position.AttackingMidfielder => "AM", Position.LeftWinger => "LW", Position.RightWinger => "RW", Position.Striker => "ST", _ => throw new ArgumentOutOfRangeException(nameof(p)) };

    private static object? Scalar(SqliteConnection connection, string sql)
    { using var q = connection.CreateCommand(); q.CommandText = sql; return q.ExecuteScalar(); }

    private static InjuryParams StoreInjuries =>
        ParamsConfig.Load(Path.Combine(AppContext.BaseDirectory, "config", "params.json")).Injuries;

    private static MatchdaySimulator CreateSimulator() =>
        new(ParamsConfig.Load(Path.Combine(AppContext.BaseDirectory, "config", "params.json")),
            FormationCatalog.Load(Path.Combine(AppContext.BaseDirectory, "config", "formations.json")));

    private static void WithSave(Action<SqliteSaveDatabase> test)
    {
        var path = Path.Combine(Path.GetTempPath(), "bt-knockout-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try { using var save = SqliteSaveDatabase.Open(path); test(save); }
        finally { foreach (var suffix in new[] { "", "-wal", "-shm" }) if (File.Exists(path + suffix)) File.Delete(path + suffix); }
    }
}
