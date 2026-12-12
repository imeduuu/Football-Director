using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using BT.Core.Domain;
using BT.Core.Sim;
using BT.Data;
using Microsoft.Data.Sqlite;
using Xunit;

namespace BT.Core.Tests;

[Collection(HeavyWorldgenCollection.Name)]
public sealed class SqliteWorldStoreTests
{
    private const ulong GoldenSeed = 42;

    private static string NewPath() => Path.Combine(Path.GetTempPath(), "bt-world-" + Guid.NewGuid().ToString("N") + ".sqlite");

    private static void Cleanup(string path)
    {
        foreach (var file in new[] { path, path + "-wal", path + "-shm" }) if (File.Exists(file)) File.Delete(file);
    }

    private static long Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static SavedWorld ImportAndReload(string path, GeneratedWorld world, ParamsConfig parameters)
    {
        using (var save = SqliteSaveDatabase.Open(path))
            new SqliteWorldStore(save.Connection).Import(world, parameters);
        using (var reopened = SqliteSaveDatabase.Open(path))
            return new SqliteWorldStore(reopened.Connection).Load();
    }

    [Theory]
    [InlineData(10)]
    [InlineData(20)]
    public void GoldenWorldRoundTripsThroughSqliteWithCommittedHash(int clubs)
    {
        var path = NewPath();
        try
        {
            var world = WorldTestSupport.Generate(clubs, GoldenSeed);
            var loaded = ImportAndReload(path, world, WorldTestSupport.ProductionParams);
            var expected = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "golden", $"world_{clubs}.hash"), Encoding.ASCII).Trim();
            Assert.Equal(expected, WorldSerializer.ComputeHash(loaded.World));
            Assert.Equal(expected, WorldSerializer.ComputeHash(world));
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void LoadedWorldEqualsGeneratedWorldFieldByField()
    {
        var path = NewPath();
        try
        {
            var world = WorldTestSupport.Generate(10, GoldenSeed);
            var loaded = ImportAndReload(path, world, WorldTestSupport.ProductionParams).World;
            Assert.Equal((world.SeedWorld, world.GeneratorVersion, world.ClubPoolVersion, world.NamePoolVersion, world.SquadSize),
                (loaded.SeedWorld, loaded.GeneratorVersion, loaded.ClubPoolVersion, loaded.NamePoolVersion, loaded.SquadSize));
            Assert.Equal(world.Clubs.Count, loaded.Clubs.Count);
            for (var i = 0; i < world.Clubs.Count; i++)
            {
                var (a, b) = (world.Clubs[i], loaded.Clubs[i]);
                Assert.Equal((a.Division, a.WeeklyWageBill), (b.Division, b.WeeklyWageBill));
                Assert.Equal((a.Club.Id, a.Club.Name, a.Club.Nationality, a.Club.Profile, a.Club.Reputation, a.Club.PrimaryColor, a.Club.SecondaryColor,
                    a.Club.StadiumCapacity, a.Club.TransferBudget, a.Club.WeeklyWageBudget, a.Club.Status),
                    (b.Club.Id, b.Club.Name, b.Club.Nationality, b.Club.Profile, b.Club.Reputation, b.Club.PrimaryColor, b.Club.SecondaryColor,
                    b.Club.StadiumCapacity, b.Club.TransferBudget, b.Club.WeeklyWageBudget, b.Club.Status));
                Assert.Equal(a.Club.Staff.Select(s => (s.Id, s.Name, s.Role)), b.Club.Staff.Select(s => (s.Id, s.Name, s.Role)));
                var (x, y) = (a.Squad, b.Squad);
                Assert.Equal((x.Profile, x.Formation, x.Attempts, x.SelectedAttempt, x.UsedBestAttemptFallback, x.MeanWithinProfile),
                    (y.Profile, y.Formation, y.Attempts, y.SelectedAttempt, y.UsedBestAttemptFallback, y.MeanWithinProfile));
                foreach (var (left, right) in new[] { (x.TargetMeanOvr, y.TargetMeanOvr), (x.MeanOvr, y.MeanOvr), (x.StarterBandCoverage, y.StarterBandCoverage), (x.BenchBandCoverage, y.BenchBandCoverage) })
                    Assert.Equal(BitConverter.DoubleToInt64Bits(left), BitConverter.DoubleToInt64Bits(right));
                Assert.Equal(x.StarterIds, y.StarterIds);
                Assert.Equal(x.Players.Select(p => p.Id), y.Players.Select(p => p.Id));
            }
            Assert.Equal(world.Players.Count, loaded.Players.Count);
            for (var i = 0; i < world.Players.Count; i++)
            {
                var (a, b) = (world.Players[i], loaded.Players[i]);
                Assert.Equal((a.ClubId, a.Name, a.Role, a.Ovr, a.Potential), (b.ClubId, b.Name, b.Role, b.Ovr, b.Potential));
                Assert.Equal((a.Player.Id, a.Player.Age, a.Player.Nationality), (b.Player.Id, b.Player.Age, b.Player.Nationality));
                Assert.Equal(a.Player.Positions, b.Player.Positions);
                Assert.Equal(a.Player.VisibleAttributes.Select(p => (p.Key, p.Value)), b.Player.VisibleAttributes.Select(p => (p.Key, p.Value)));
                Assert.Equal(a.Player.HiddenAttributes.Select(p => (p.Key, p.Value)), b.Player.HiddenAttributes.Select(p => (p.Key, p.Value)));
                Assert.Null(b.Player.Contract);
                Assert.Equal((a.Contract.WeeklyWage, a.Contract.DurationYears, a.Contract.PromisedRole, a.Contract.SigningBonus, a.Contract.GoalBonus, a.Contract.CleanSheetBonus, a.Contract.ReleaseClause),
                    (b.Contract.WeeklyWage, b.Contract.DurationYears, b.Contract.PromisedRole, b.Contract.SigningBonus, b.Contract.GoalBonus, b.Contract.CleanSheetBonus, b.Contract.ReleaseClause));
            }
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void ImportWritesExplicitPreseasonFitnessAndInitialMorale()
    {
        var world = WorldTestSupport.Generate(10, GoldenSeed);
        var path = NewPath();
        try
        {
            var loaded = ImportAndReload(path, world, WorldTestSupport.ProductionParams);
            Assert.Equal(world.Players.Count, loaded.PlayerConditions.Count);
            Assert.All(loaded.PlayerConditions.Values, c => { Assert.Equal(75, c.Fitness); Assert.Equal(70, c.Morale); });
        }
        finally { Cleanup(path); }

        var custom = JsonNode.Parse(WorldTestSupport.ProductionParamsJson)!;
        custom["fitness"]!["preseasonTarget"] = 80;
        custom["morale"]!["initial"] = 65;
        path = NewPath();
        try
        {
            var loaded = ImportAndReload(path, world, ParamsConfig.LoadJson(custom.ToJsonString()));
            Assert.All(loaded.PlayerConditions.Values, c => { Assert.Equal(80, c.Fitness); Assert.Equal(65, c.Morale); });
        }
        finally { Cleanup(path); }

        custom["fitness"]!["preseasonTarget"] = 75.5;
        path = NewPath();
        try
        {
            using var save = SqliteSaveDatabase.Open(path);
            Assert.Throws<InvalidOperationException>(() =>
                new SqliteWorldStore(save.Connection).Import(world, ParamsConfig.LoadJson(custom.ToJsonString())));
            Assert.Equal(0, Scalar(save.Connection, "SELECT COUNT(*) FROM clubs;"));
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void ImportStoresDerivedTacticalProfilePerClub()
    {
        var world = WorldTestSupport.Generate(10, GoldenSeed);
        var parameters = WorldTestSupport.ProductionParams;
        var path = NewPath();
        try
        {
            var loaded = ImportAndReload(path, world, parameters);
            foreach (var club in world.Clubs)
            {
                var expected = ClubTacticalProfileDeriver.Derive(club.Club.Id, club.Club.Profile, parameters.TacticalAi.ClubProfiles);
                var actual = loaded.ClubTactics[club.Club.Id];
                Assert.Equal((expected.Aggression, expected.Directness), (actual.Aggression, actual.Directness));
            }
            Assert.Equal(world.Clubs.Select(c => c.Club.Id), loaded.ClubTactics.Keys);
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void ImportWritesInitialSeasonState()
    {
        var path = NewPath();
        try
        {
            var season = ImportAndReload(path, WorldTestSupport.Generate(10, GoldenSeed), WorldTestSupport.ProductionParams).Season;
            Assert.Equal(("1", 0, 0), (season.SeasonId, season.Day, season.CurrentRound));
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void ImportRejectsNonEmptySaveAndIsAtomic()
    {
        var world = WorldTestSupport.Generate(10, GoldenSeed);
        var parameters = WorldTestSupport.ProductionParams;
        var path = NewPath();
        try
        {
            using var save = SqliteSaveDatabase.Open(path);
            var store = new SqliteWorldStore(save.Connection);
            Execute(save.Connection, "CREATE TRIGGER trg_test_staff BEFORE INSERT ON staff BEGIN SELECT RAISE(ABORT, 'injected failure'); END;");
            Assert.Throws<SqliteException>(() => store.Import(world, parameters));
            foreach (var table in new[] { "world_generation", "clubs", "club_profiles", "players", "player_positions", "player_visible_attributes",
                "player_hidden_attributes", "player_contracts", "club_squad_generation", "club_squad_starters" })
                Assert.Equal(0, Scalar(save.Connection, $"SELECT COUNT(*) FROM {table};"));
            Assert.Equal(0, Scalar(save.Connection, "SELECT COUNT(*) FROM meta WHERE key='season_id';"));
            Execute(save.Connection, "DROP TRIGGER trg_test_staff;");
            store.Import(world, parameters);
            Assert.Throws<InvalidOperationException>(() => store.Import(world, parameters));
            Assert.Equal(world.Clubs.Count, Scalar(save.Connection, "SELECT COUNT(*) FROM clubs;"));
        }
        finally { Cleanup(path); }
    }

    [Theory]
    [InlineData("DELETE FROM player_contracts WHERE player_id=(SELECT MIN(player_id) FROM players);")]
    [InlineData("DELETE FROM player_visible_attributes WHERE player_id=(SELECT MIN(player_id) FROM players) AND attribute='Pace';")]
    [InlineData("DELETE FROM player_hidden_attributes WHERE player_id=(SELECT MIN(player_id) FROM players) AND attribute='Potential';")]
    [InlineData("DELETE FROM club_profiles WHERE club_id=(SELECT MIN(club_id) FROM clubs);")]
    [InlineData("DELETE FROM club_squad_starters WHERE slot_no=11 AND club_id=(SELECT MIN(club_id) FROM clubs);")]
    [InlineData("UPDATE players SET role=NULL WHERE player_id=(SELECT MIN(player_id) FROM players);")]
    [InlineData("DELETE FROM meta WHERE key='season_id';")]
    [InlineData("UPDATE world_generation SET squad_size=NULL;")]
    public void LoadRejectsIncompleteWorld(string damage)
    {
        var path = NewPath();
        try
        {
            using var save = SqliteSaveDatabase.Open(path);
            var store = new SqliteWorldStore(save.Connection);
            store.Import(WorldTestSupport.Generate(10, GoldenSeed), WorldTestSupport.ProductionParams);
            Execute(save.Connection, damage);
            Assert.Throws<InvalidOperationException>(() => store.Load());
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void LoadRejectsEmptySave()
    {
        var path = NewPath();
        try
        {
            using var save = SqliteSaveDatabase.Open(path);
            Assert.Throws<InvalidOperationException>(() => new SqliteWorldStore(save.Connection).Load());
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void PrimaryPositionMustMatchPlayersPosition()
    {
        var path = NewPath();
        try
        {
            using var save = SqliteSaveDatabase.Open(path);
            new SqliteWorldStore(save.Connection).Import(WorldTestSupport.Generate(10, GoldenSeed), WorldTestSupport.ProductionParams);
            Execute(save.Connection, "DELETE FROM player_positions WHERE player_id='CLUB-001-P01' AND position_order=1;");
            Assert.Throws<SqliteException>(() => Execute(save.Connection,
                "INSERT INTO player_positions(player_id,position_order,position) SELECT 'CLUB-001-P01',1,CASE position WHEN 'ST' THEN 'GK' ELSE 'ST' END FROM players WHERE player_id='CLUB-001-P01';"));
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void PrimaryPositionUpdateAndStarterMembershipAreEnforced()
    {
        var path = NewPath();
        try
        {
            using var save = SqliteSaveDatabase.Open(path);
            new SqliteWorldStore(save.Connection).Import(WorldTestSupport.Generate(10, GoldenSeed), WorldTestSupport.ProductionParams);
            Assert.Throws<SqliteException>(() => Execute(save.Connection,
                "UPDATE player_positions SET position=CASE position WHEN 'ST' THEN 'GK' ELSE 'ST' END WHERE player_id='CLUB-001-P01' AND position_order=1;"));
            Assert.Throws<SqliteException>(() => Execute(save.Connection,
                "UPDATE club_squad_starters SET player_id=(SELECT MIN(player_id) FROM players WHERE club_id<>'CLUB-001') WHERE club_id='CLUB-001' AND slot_no=1;"));
            Execute(save.Connection, "DELETE FROM club_squad_starters WHERE club_id='CLUB-001' AND slot_no=1;");
            Assert.Throws<SqliteException>(() => Execute(save.Connection,
                "INSERT INTO club_squad_starters(club_id,slot_no,player_id) SELECT 'CLUB-001',1,MIN(player_id) FROM players WHERE club_id<>'CLUB-001';"));
        }
        finally { Cleanup(path); }
    }

    [Theory]
    [InlineData("INSERT INTO world_generation(world_id,seed_world,generator_version) VALUES(1,'1','x');")]
    [InlineData("INSERT INTO clubs(club_id,name,nationality) VALUES('x','X','Lumenia');")]
    [InlineData("INSERT INTO meta(key,value) VALUES('season_id','9');")]
    public void ImportRejectsPartiallyPopulatedSaveWithoutWriting(string setup)
    {
        var path = NewPath();
        try
        {
            using var save = SqliteSaveDatabase.Open(path);
            Execute(save.Connection, setup);
            var clubsBefore = Scalar(save.Connection, "SELECT COUNT(*) FROM clubs;");
            Assert.Throws<InvalidOperationException>(() =>
                new SqliteWorldStore(save.Connection).Import(WorldTestSupport.Generate(10, GoldenSeed), WorldTestSupport.ProductionParams));
            Assert.Equal(clubsBefore, Scalar(save.Connection, "SELECT COUNT(*) FROM clubs;"));
            Assert.Equal(0, Scalar(save.Connection, "SELECT COUNT(*) FROM players;"));
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void SavedWorldRejectsMismatchedStateAndOutOfRangeValues()
    {
        var path = NewPath();
        try
        {
            var saved = ImportAndReload(path, WorldTestSupport.Generate(10, GoldenSeed), WorldTestSupport.ProductionParams);
            var tactics = saved.ClubTactics.ToDictionary(p => p.Key, p => p.Value);
            var conditions = saved.PlayerConditions.ToDictionary(p => p.Key, p => p.Value);
            Assert.Throws<ArgumentNullException>(() => new SavedWorld(null!, tactics, conditions, saved.Season));
            tactics.Remove("CLUB-001");
            Assert.Throws<ArgumentException>(() => new SavedWorld(saved.World, tactics, conditions, saved.Season));
            tactics["CLUB-001"] = saved.ClubTactics["CLUB-001"];
            conditions.Remove(conditions.Keys.First());
            Assert.Throws<ArgumentException>(() => new SavedWorld(saved.World, tactics, conditions, saved.Season));
            Assert.Throws<ArgumentOutOfRangeException>(() => new PlayerCondition(101, 50));
            Assert.Throws<ArgumentOutOfRangeException>(() => new PlayerCondition(50, -1));
            Assert.Throws<ArgumentException>(() => new SeasonState(" ", 0, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new SeasonState("1", -1, 0));
        }
        finally { Cleanup(path); }
    }
}
