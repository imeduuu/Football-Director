using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BT.Core;
using BT.Core.Domain;
using BT.Core.Sim;
using Microsoft.Data.Sqlite;
using PlayerAttribute = BT.Core.Domain.Attribute;

namespace BT.Data;

/// <summary>Persists a <see cref="GeneratedWorld"/> in the save slot and reloads it identically (schema v7).</summary>
public sealed class SqliteWorldStore
{
    private static readonly string[] PositionCodes = { "GK", "CB", "LB", "RB", "DM", "CM", "AM", "LW", "RW", "ST" };

    private readonly SqliteConnection _connection;

    public SqliteWorldStore(SqliteConnection connection) =>
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));

    /// <summary>
    /// Writes the generated world together with each club's derived tactical profile, the preseason fitness and initial
    /// morale of every player, and the initial season state. Requires an empty save; the write is atomic.
    /// </summary>
    public void Import(GeneratedWorld world, ParamsConfig parameters)
    {
        if (world is null) throw new ArgumentNullException(nameof(world));
        if (parameters is null) throw new ArgumentNullException(nameof(parameters));

        var target = parameters.Fitness.PreseasonTarget;
        if (target != Math.Floor(target) || target < 0 || target > 100)
            throw new InvalidOperationException("fitness.preseasonTarget must be a whole number within [0,100] to be stored.");
        var fitness = (int)target;
        var morale = parameters.Morale.Initial;
        if (morale < 0 || morale > 100) throw new InvalidOperationException("morale.initial must be within [0,100].");

        var playersByClub = world.Players.GroupBy(p => p.ClubId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
        var tactics = new Dictionary<string, ClubTacticalProfile>(StringComparer.Ordinal);
        foreach (var club in world.Clubs)
        {
            ValidateClub(club, playersByClub.TryGetValue(club.Club.Id, out var members) ? members : Array.Empty<WorldPlayer>(), world.SquadSize);
            tactics.Add(club.Club.Id, ClubTacticalProfileDeriver.Derive(club.Club.Id, club.Club.Profile, parameters.TacticalAi.ClubProfiles));
        }

        using var transaction = _connection.BeginTransaction(deferred: false);
        try
        {
            if (Count(transaction, "SELECT COUNT(*) FROM world_generation;") != 0 ||
                Count(transaction, "SELECT COUNT(*) FROM clubs;") != 0 ||
                Count(transaction, "SELECT COUNT(*) FROM meta WHERE key='season_id';") != 0)
                throw new InvalidOperationException("A generated world can only be imported into an empty save.");

            Write(transaction, world, tactics, fitness, morale);
            transaction.Commit();
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }

    private static void ValidateClub(WorldClub club, WorldPlayer[] members, int squadSize)
    {
        var squad = club.Squad;
        var squadIds = squad.Players.Select(p => p.Id).ToArray();
        var memberIds = members.Select(p => p.Player.Id).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        if (squad.Profile != club.Club.Profile)
            throw new InvalidOperationException($"Club '{club.Club.Id}' squad profile differs from the club profile.");
        if (!squadIds.SequenceEqual(memberIds, StringComparer.Ordinal) || squadIds.Length != squadSize)
            throw new InvalidOperationException($"Club '{club.Club.Id}' players do not match its generated squad.");
        if (squad.StarterIds.Count != 11 || squad.StarterIds.Distinct(StringComparer.Ordinal).Count() != 11 ||
            squad.StarterIds.Any(id => !squadIds.Contains(id, StringComparer.Ordinal)))
            throw new InvalidOperationException($"Club '{club.Club.Id}' starters are not 11 distinct squad members.");
        if (members.Sum(p => p.Contract.WeeklyWage) != club.WeeklyWageBill)
            throw new InvalidOperationException($"Club '{club.Club.Id}' wage bill differs from its contracts.");
    }

    private void Write(SqliteTransaction transaction, GeneratedWorld world, Dictionary<string, ClubTacticalProfile> tactics, int fitness, int morale)
    {
        using var generation = Command(transaction, @"INSERT INTO world_generation(world_id,seed_world,generator_version,club_pool_version,name_pool_version,squad_size)
VALUES(1,$seed,$generator,$clubPool,$namePool,$squadSize);");
        generation.Parameters.AddWithValue("$seed", world.SeedWorld);
        generation.Parameters.AddWithValue("$generator", world.GeneratorVersion);
        generation.Parameters.AddWithValue("$clubPool", world.ClubPoolVersion);
        generation.Parameters.AddWithValue("$namePool", world.NamePoolVersion);
        generation.Parameters.AddWithValue("$squadSize", world.SquadSize);
        generation.ExecuteNonQuery();

        using var clubInsert = Command(transaction, "INSERT INTO clubs(club_id,name,nationality) VALUES($id,$name,$nationality);");
        var clubId = clubInsert.Parameters.Add("$id", SqliteType.Text);
        var clubName = clubInsert.Parameters.Add("$name", SqliteType.Text);
        var clubNationality = clubInsert.Parameters.Add("$nationality", SqliteType.Text);
        using var profileInsert = Command(transaction, @"INSERT INTO club_profiles(club_id,division,squad_profile,reputation,primary_color,secondary_color,
stadium_capacity,transfer_budget,weekly_wage_budget,tactical_aggression,tactical_directness)
VALUES($id,$division,$profile,$reputation,$primary,$secondary,$capacity,$transfer,$wage,$aggression,$directness);");
        var pId = profileInsert.Parameters.Add("$id", SqliteType.Text);
        var pDivision = profileInsert.Parameters.Add("$division", SqliteType.Integer);
        var pProfile = profileInsert.Parameters.Add("$profile", SqliteType.Text);
        var pReputation = profileInsert.Parameters.Add("$reputation", SqliteType.Integer);
        var pPrimary = profileInsert.Parameters.Add("$primary", SqliteType.Text);
        var pSecondary = profileInsert.Parameters.Add("$secondary", SqliteType.Text);
        var pCapacity = profileInsert.Parameters.Add("$capacity", SqliteType.Integer);
        var pTransfer = profileInsert.Parameters.Add("$transfer", SqliteType.Integer);
        var pWage = profileInsert.Parameters.Add("$wage", SqliteType.Integer);
        var pAggression = profileInsert.Parameters.Add("$aggression", SqliteType.Integer);
        var pDirectness = profileInsert.Parameters.Add("$directness", SqliteType.Integer);
        using var staffInsert = Command(transaction, "INSERT INTO staff(staff_id,club_id,name,role) VALUES($id,$club,$name,$role);");
        var sId = staffInsert.Parameters.Add("$id", SqliteType.Text);
        var sClub = staffInsert.Parameters.Add("$club", SqliteType.Text);
        var sName = staffInsert.Parameters.Add("$name", SqliteType.Text);
        var sRole = staffInsert.Parameters.Add("$role", SqliteType.Text);
        foreach (var worldClub in world.Clubs)
        {
            var club = worldClub.Club;
            clubId.Value = club.Id; clubName.Value = club.Name; clubNationality.Value = club.Nationality;
            clubInsert.ExecuteNonQuery();
            var tactic = tactics[club.Id];
            pId.Value = club.Id; pDivision.Value = worldClub.Division; pProfile.Value = club.Profile.ToString();
            pReputation.Value = club.Reputation; pPrimary.Value = club.PrimaryColor; pSecondary.Value = club.SecondaryColor;
            pCapacity.Value = club.StadiumCapacity; pTransfer.Value = club.TransferBudget; pWage.Value = club.WeeklyWageBudget;
            pAggression.Value = tactic.Aggression; pDirectness.Value = tactic.Directness;
            profileInsert.ExecuteNonQuery();
            foreach (var member in club.Staff)
            {
                sId.Value = member.Id; sClub.Value = club.Id; sName.Value = member.Name; sRole.Value = member.Role.ToString();
                staffInsert.ExecuteNonQuery();
            }
        }

        using var playerInsert = Command(transaction, @"INSERT INTO players(player_id,club_id,full_name,age,nationality,position,ovr,role,fit,morale)
VALUES($id,$club,$name,$age,$nationality,$position,$ovr,$role,$fit,$morale);");
        var id = playerInsert.Parameters.Add("$id", SqliteType.Text);
        var club0 = playerInsert.Parameters.Add("$club", SqliteType.Text);
        var name = playerInsert.Parameters.Add("$name", SqliteType.Text);
        var age = playerInsert.Parameters.Add("$age", SqliteType.Integer);
        var nationality = playerInsert.Parameters.Add("$nationality", SqliteType.Text);
        var position = playerInsert.Parameters.Add("$position", SqliteType.Text);
        var ovr = playerInsert.Parameters.Add("$ovr", SqliteType.Integer);
        var role = playerInsert.Parameters.Add("$role", SqliteType.Text);
        var fit = playerInsert.Parameters.Add("$fit", SqliteType.Integer);
        var mor = playerInsert.Parameters.Add("$morale", SqliteType.Integer);
        using var positionInsert = Command(transaction, "INSERT INTO player_positions(player_id,position_order,position) VALUES($id,$order,$position);");
        var ppId = positionInsert.Parameters.Add("$id", SqliteType.Text);
        var ppOrder = positionInsert.Parameters.Add("$order", SqliteType.Integer);
        var ppPosition = positionInsert.Parameters.Add("$position", SqliteType.Text);
        using var visibleInsert = Command(transaction, "INSERT INTO player_visible_attributes(player_id,attribute,value) VALUES($id,$attribute,$value);");
        var vId = visibleInsert.Parameters.Add("$id", SqliteType.Text);
        var vAttribute = visibleInsert.Parameters.Add("$attribute", SqliteType.Text);
        var vValue = visibleInsert.Parameters.Add("$value", SqliteType.Integer);
        using var hiddenInsert = Command(transaction, "INSERT INTO player_hidden_attributes(player_id,attribute,value) VALUES($id,$attribute,$value);");
        var hId = hiddenInsert.Parameters.Add("$id", SqliteType.Text);
        var hAttribute = hiddenInsert.Parameters.Add("$attribute", SqliteType.Text);
        var hValue = hiddenInsert.Parameters.Add("$value", SqliteType.Integer);
        using var contractInsert = Command(transaction, @"INSERT INTO player_contracts(player_id,weekly_wage,duration_years,promised_role,signing_bonus,goal_bonus,clean_sheet_bonus,release_clause)
VALUES($id,$wage,$years,$role,$signing,$goal,$cleanSheet,$release);");
        var cId = contractInsert.Parameters.Add("$id", SqliteType.Text);
        var cWage = contractInsert.Parameters.Add("$wage", SqliteType.Integer);
        var cYears = contractInsert.Parameters.Add("$years", SqliteType.Integer);
        var cRole = contractInsert.Parameters.Add("$role", SqliteType.Text);
        var cSigning = contractInsert.Parameters.Add("$signing", SqliteType.Integer);
        var cGoal = contractInsert.Parameters.Add("$goal", SqliteType.Integer);
        var cClean = contractInsert.Parameters.Add("$cleanSheet", SqliteType.Integer);
        var cRelease = contractInsert.Parameters.Add("$release", SqliteType.Integer);
        foreach (var worldPlayer in world.Players)
        {
            var player = worldPlayer.Player;
            id.Value = player.Id; club0.Value = worldPlayer.ClubId; name.Value = worldPlayer.Name; age.Value = player.Age;
            nationality.Value = player.Nationality; position.Value = PositionCodes[(int)player.Positions[0]];
            ovr.Value = worldPlayer.Ovr; role.Value = worldPlayer.Role.ToString(); fit.Value = fitness; mor.Value = morale;
            playerInsert.ExecuteNonQuery();
            for (var i = 0; i < player.Positions.Count; i++)
            {
                ppId.Value = player.Id; ppOrder.Value = i + 1; ppPosition.Value = PositionCodes[(int)player.Positions[i]];
                positionInsert.ExecuteNonQuery();
            }
            foreach (var pair in player.VisibleAttributes)
            {
                vId.Value = player.Id; vAttribute.Value = pair.Key.ToString(); vValue.Value = pair.Value;
                visibleInsert.ExecuteNonQuery();
            }
            foreach (var pair in player.HiddenAttributes)
            {
                hId.Value = player.Id; hAttribute.Value = pair.Key.ToString(); hValue.Value = pair.Value;
                hiddenInsert.ExecuteNonQuery();
            }
            var contract = worldPlayer.Contract;
            cId.Value = player.Id; cWage.Value = contract.WeeklyWage; cYears.Value = contract.DurationYears;
            cRole.Value = contract.PromisedRole?.ToString() ?? (object)DBNull.Value;
            cSigning.Value = contract.SigningBonus; cGoal.Value = contract.GoalBonus; cClean.Value = contract.CleanSheetBonus;
            cRelease.Value = contract.ReleaseClause ?? (object)DBNull.Value;
            contractInsert.ExecuteNonQuery();
        }

        using var squadInsert = Command(transaction, @"INSERT INTO club_squad_generation(club_id,formation_id,target_mean_ovr,mean_ovr,attempts,selected_attempt,
starter_band_coverage,bench_band_coverage,used_best_attempt_fallback,mean_within_profile)
VALUES($club,$formation,$target,$mean,$attempts,$selected,$starters,$bench,$fallback,$within);");
        var qClub = squadInsert.Parameters.Add("$club", SqliteType.Text);
        var qFormation = squadInsert.Parameters.Add("$formation", SqliteType.Text);
        var qTarget = squadInsert.Parameters.Add("$target", SqliteType.Real);
        var qMean = squadInsert.Parameters.Add("$mean", SqliteType.Real);
        var qAttempts = squadInsert.Parameters.Add("$attempts", SqliteType.Integer);
        var qSelected = squadInsert.Parameters.Add("$selected", SqliteType.Integer);
        var qStarters = squadInsert.Parameters.Add("$starters", SqliteType.Real);
        var qBench = squadInsert.Parameters.Add("$bench", SqliteType.Real);
        var qFallback = squadInsert.Parameters.Add("$fallback", SqliteType.Integer);
        var qWithin = squadInsert.Parameters.Add("$within", SqliteType.Integer);
        using var starterInsert = Command(transaction, "INSERT INTO club_squad_starters(club_id,slot_no,player_id) VALUES($club,$slot,$player);");
        var rClub = starterInsert.Parameters.Add("$club", SqliteType.Text);
        var rSlot = starterInsert.Parameters.Add("$slot", SqliteType.Integer);
        var rPlayer = starterInsert.Parameters.Add("$player", SqliteType.Text);
        foreach (var worldClub in world.Clubs)
        {
            var squad = worldClub.Squad;
            qClub.Value = worldClub.Club.Id; qFormation.Value = squad.Formation; qTarget.Value = squad.TargetMeanOvr; qMean.Value = squad.MeanOvr;
            qAttempts.Value = squad.Attempts; qSelected.Value = squad.SelectedAttempt; qStarters.Value = squad.StarterBandCoverage;
            qBench.Value = squad.BenchBandCoverage; qFallback.Value = squad.UsedBestAttemptFallback ? 1 : 0;
            qWithin.Value = squad.MeanWithinProfile ? 1 : 0;
            squadInsert.ExecuteNonQuery();
            for (var slot = 0; slot < squad.StarterIds.Count; slot++)
            {
                rClub.Value = worldClub.Club.Id; rSlot.Value = slot + 1; rPlayer.Value = squad.StarterIds[slot];
                starterInsert.ExecuteNonQuery();
            }
        }

        using var meta = Command(transaction, "INSERT INTO meta(key,value) VALUES($key,$value);");
        var mKey = meta.Parameters.Add("$key", SqliteType.Text);
        var mValue = meta.Parameters.Add("$value", SqliteType.Text);
        foreach (var (key, value) in new[] { ("season_id", "1"), ("season_day", "0"), ("current_round", "0") })
        {
            mKey.Value = key; mValue.Value = value;
            meta.ExecuteNonQuery();
        }
    }

    /// <summary>Rebuilds the saved world with its tactical profiles, player conditions and season state.</summary>
    public SavedWorld Load()
    {
        try
        {
            return LoadCore();
        }
        catch (ArgumentException exception)
        {
            throw new InvalidOperationException("The saved world contains invalid data: " + exception.Message, exception);
        }
    }

    private SavedWorld LoadCore()
    {
        string seed, generator, clubPool, namePool;
        int squadSize;
        using (var command = Command(null, "SELECT seed_world,generator_version,club_pool_version,name_pool_version,squad_size FROM world_generation;"))
        using (var reader = command.ExecuteReader())
        {
            if (!reader.Read()) throw new InvalidOperationException("The save has no generated world.");
            if (reader.IsDBNull(2) || reader.IsDBNull(3) || reader.IsDBNull(4))
                throw new InvalidOperationException("The saved world generation record is incomplete.");
            seed = reader.GetString(0); generator = reader.GetString(1); clubPool = reader.GetString(2);
            namePool = reader.GetString(3); squadSize = reader.GetInt32(4);
            if (reader.Read()) throw new InvalidOperationException("The save has more than one world generation record.");
        }

        var staffByClub = new Dictionary<string, List<Staff>>(StringComparer.Ordinal);
        using (var command = Command(null, "SELECT staff_id,club_id,name,role FROM staff;"))
        using (var reader = command.ExecuteReader())
            while (reader.Read())
            {
                var clubId = reader.GetString(1);
                if (!staffByClub.TryGetValue(clubId, out var list)) staffByClub.Add(clubId, list = new List<Staff>());
                list.Add(new Staff(reader.GetString(0), reader.GetString(2), ParseEnum<StaffRole>(reader.GetString(3))));
            }

        var visible = new Dictionary<string, Dictionary<PlayerAttribute, int>>(StringComparer.Ordinal);
        using (var command = Command(null, "SELECT player_id,attribute,value FROM player_visible_attributes;"))
        using (var reader = command.ExecuteReader())
            while (reader.Read())
                Bucket(visible, reader.GetString(0)).Add(ParseEnum<PlayerAttribute>(reader.GetString(1)), reader.GetInt32(2));
        var hidden = new Dictionary<string, Dictionary<HiddenAttribute, int>>(StringComparer.Ordinal);
        using (var command = Command(null, "SELECT player_id,attribute,value FROM player_hidden_attributes;"))
        using (var reader = command.ExecuteReader())
            while (reader.Read())
                Bucket(hidden, reader.GetString(0)).Add(ParseEnum<HiddenAttribute>(reader.GetString(1)), reader.GetInt32(2));
        var positions = new Dictionary<string, SortedDictionary<int, Position>>(StringComparer.Ordinal);
        using (var command = Command(null, "SELECT player_id,position_order,position FROM player_positions;"))
        using (var reader = command.ExecuteReader())
            while (reader.Read())
            {
                var code = Array.IndexOf(PositionCodes, reader.GetString(2));
                if (code < 0) throw new InvalidOperationException("The saved world has an unknown position code.");
                Bucket(positions, reader.GetString(0)).Add(reader.GetInt32(1), (Position)code);
            }
        var contracts = new Dictionary<string, Contract>(StringComparer.Ordinal);
        using (var command = Command(null, "SELECT player_id,weekly_wage,duration_years,promised_role,signing_bonus,goal_bonus,clean_sheet_bonus,release_clause FROM player_contracts;"))
        using (var reader = command.ExecuteReader())
            while (reader.Read())
            {
                var promised = reader.IsDBNull(3) ? (ContractRole?)null : ParseEnum<ContractRole>(reader.GetString(3));
                var wage = reader.GetInt64(1);
                var years = reader.GetInt32(2);
                contracts.Add(reader.GetString(0), promised is null
                    ? new Contract(wage, years)
                    : new Contract(wage, years, promised.Value, reader.GetInt64(4), reader.GetInt64(5), reader.GetInt64(6),
                        reader.IsDBNull(7) ? (long?)null : reader.GetInt64(7)));
            }

        var worldPlayers = new List<WorldPlayer>();
        var conditions = new Dictionary<string, PlayerCondition>(StringComparer.Ordinal);
        var squadPlayers = new Dictionary<string, List<Player>>(StringComparer.Ordinal);
        var rows = new List<(string Id, string ClubId, string Name, int Age, string Nationality, string Position, int Ovr, string? Role, int Fit, int Morale)>();
        using (var command = Command(null, "SELECT player_id,club_id,full_name,age,nationality,position,ovr,role,fit,morale FROM players;"))
        using (var reader = command.ExecuteReader())
            while (reader.Read())
                rows.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3), reader.GetString(4),
                    reader.GetString(5), reader.GetInt32(6), reader.IsDBNull(7) ? null : reader.GetString(7), reader.GetInt32(8), reader.GetInt32(9)));
        rows.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        foreach (var row in rows)
        {
            if (row.Role is null) throw new InvalidOperationException($"Player '{row.Id}' has no stored role.");
            if (!visible.TryGetValue(row.Id, out var visibleValues) || !hidden.TryGetValue(row.Id, out var hiddenValues) ||
                !positions.TryGetValue(row.Id, out var positionMap) || !contracts.TryGetValue(row.Id, out var contract))
                throw new InvalidOperationException($"Player '{row.Id}' is missing attributes, positions or contract.");
            var ordered = positionMap.Keys.ToArray();
            if (ordered.Where((order, index) => order != index + 1).Any())
                throw new InvalidOperationException($"Player '{row.Id}' has non-consecutive stored positions.");
            var list = positionMap.Values.ToArray();
            if (PositionCodes[(int)list[0]] != row.Position)
                throw new InvalidOperationException($"Player '{row.Id}' primary position differs from its stored positions.");
            var player = new Player(row.Id, visibleValues, hiddenValues, row.Age, row.Nationality, list, null);
            worldPlayers.Add(new WorldPlayer(player, row.ClubId, row.Name, contract, ParseEnum<Role>(row.Role), row.Ovr,
                player.HiddenAttributes[HiddenAttribute.Potential]));
            conditions.Add(row.Id, new PlayerCondition(row.Fit, row.Morale));
            if (!squadPlayers.TryGetValue(row.ClubId, out var members)) squadPlayers.Add(row.ClubId, members = new List<Player>());
            members.Add(player);
        }

        var starters = new Dictionary<string, SortedDictionary<int, string>>(StringComparer.Ordinal);
        using (var command = Command(null, "SELECT club_id,slot_no,player_id FROM club_squad_starters;"))
        using (var reader = command.ExecuteReader())
            while (reader.Read())
                Bucket(starters, reader.GetString(0)).Add(reader.GetInt32(1), reader.GetString(2));

        var worldClubs = new List<WorldClub>();
        var tactics = new Dictionary<string, ClubTacticalProfile>(StringComparer.Ordinal);
        var clubRows = new List<(string Id, string Name, string Nationality, int Division, string Profile, int Reputation, string Primary,
            string Secondary, int Capacity, long Transfer, long WageBudget, int Aggression, int Directness,
            string Formation, double Target, double Mean, int Attempts, int Selected, double StarterCoverage, double BenchCoverage,
            bool Fallback, bool Within)>();
        using (var command = Command(null, @"SELECT c.club_id,c.name,c.nationality,p.division,p.squad_profile,p.reputation,p.primary_color,p.secondary_color,
p.stadium_capacity,p.transfer_budget,p.weekly_wage_budget,p.tactical_aggression,p.tactical_directness,
g.formation_id,g.target_mean_ovr,g.mean_ovr,g.attempts,g.selected_attempt,g.starter_band_coverage,g.bench_band_coverage,
g.used_best_attempt_fallback,g.mean_within_profile
FROM clubs c LEFT JOIN club_profiles p ON p.club_id=c.club_id LEFT JOIN club_squad_generation g ON g.club_id=c.club_id;"))
        using (var reader = command.ExecuteReader())
            while (reader.Read())
            {
                if (reader.IsDBNull(3) || reader.IsDBNull(13))
                    throw new InvalidOperationException($"Club '{reader.GetString(0)}' has no stored profile or squad generation record.");
                clubRows.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3), reader.GetString(4),
                    reader.GetInt32(5), reader.GetString(6), reader.GetString(7), reader.GetInt32(8), reader.GetInt64(9), reader.GetInt64(10),
                    reader.GetInt32(11), reader.GetInt32(12), reader.GetString(13), reader.GetDouble(14), reader.GetDouble(15),
                    reader.GetInt32(16), reader.GetInt32(17), reader.GetDouble(18), reader.GetDouble(19), reader.GetInt32(20) != 0,
                    reader.GetInt32(21) != 0));
            }
        clubRows.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        foreach (var row in clubRows)
        {
            var profile = ParseEnum<SquadProfile>(row.Profile);
            var staff = (staffByClub.TryGetValue(row.Id, out var staffList) ? staffList : new List<Staff>())
                .OrderBy(s => s.Id, StringComparer.Ordinal).ToArray();
            var club = new Club(row.Id, row.Name, row.Nationality, profile, row.Reputation, row.Primary, row.Secondary,
                row.Capacity, row.Transfer, row.WageBudget, staff);
            var members = squadPlayers.TryGetValue(row.Id, out var found) ? found : new List<Player>();
            if (members.Count != squadSize)
                throw new InvalidOperationException($"Club '{row.Id}' has {members.Count} players but the world squad size is {squadSize}.");
            if (!starters.TryGetValue(row.Id, out var slots) || slots.Count != 11 || slots.Keys.Where((slot, index) => slot != index + 1).Any())
                throw new InvalidOperationException($"Club '{row.Id}' does not have exactly 11 consecutive starters.");
            var squad = new GeneratedSquad(members, profile, row.Target, row.Mean, slots.Values.ToArray(), row.Formation, row.Attempts,
                row.StarterCoverage, row.BenchCoverage, row.Fallback, row.Selected, row.Within);
            long bill = 0;
            foreach (var member in members) bill += contracts[member.Id].WeeklyWage;
            worldClubs.Add(new WorldClub(club, row.Division, squad, bill));
            tactics.Add(row.Id, new ClubTacticalProfile(row.Aggression, row.Directness));
        }

        var world = new GeneratedWorld(seed, generator, clubPool, namePool, squadSize, worldClubs.ToArray(), worldPlayers.ToArray());
        var seasonId = ReadMeta("season_id");
        var season = new SeasonState(seasonId, ReadMetaInt("season_day"), ReadMetaInt("current_round"));
        return new SavedWorld(world, tactics, conditions, season);
    }

    private string ReadMeta(string key)
    {
        using var command = Command(null, "SELECT value FROM meta WHERE key=$key;");
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string ?? throw new InvalidOperationException($"The save has no '{key}' meta value.");
    }

    private int ReadMetaInt(string key) =>
        int.TryParse(ReadMeta(key), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new InvalidOperationException($"The save meta value '{key}' is not a non-negative integer.");

    private static TValue Bucket<TValue>(Dictionary<string, TValue> map, string key) where TValue : new()
    {
        if (!map.TryGetValue(key, out var value)) map.Add(key, value = new TValue());
        return value;
    }

    private static T ParseEnum<T>(string value) where T : struct, Enum =>
        Enum.TryParse<T>(value, false, out var parsed) && Enum.IsDefined(typeof(T), parsed)
            ? parsed
            : throw new InvalidOperationException($"The saved world has an unknown {typeof(T).Name} value '{value}'.");

    private long Count(SqliteTransaction? transaction, string sql)
    {
        using var command = Command(transaction, sql);
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private SqliteCommand Command(SqliteTransaction? transaction, string sql)
    {
        var command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }
}
