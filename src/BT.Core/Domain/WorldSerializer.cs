using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using BT.Core.Rng;
using PlayerAttribute = BT.Core.Domain.Attribute;

namespace BT.Core.Domain;

/// <summary>Canonical CSV export of a generated world: RFC 4180 quoting, LF line endings, invariant culture (GDD 20.8).</summary>
public static class WorldSerializer
{
    public static string ClubsCsv(GeneratedWorld world)
    {
        if (world is null) throw new ArgumentNullException(nameof(world));
        var rows = new List<string> { "id,name,division,profile,status,country,reputation,primaryColor,secondaryColor,stadiumCapacity,transferBudget,weeklyWageBudget" };
        foreach (var worldClub in world.Clubs.OrderBy(c => c.Club.Id, StringComparer.Ordinal))
        {
            var c = worldClub.Club;
            rows.Add(Csv(c.Id, c.Name, I(worldClub.Division), c.Profile.ToString(), c.Status.ToString(), c.Nationality, I(c.Reputation),
                c.PrimaryColor, c.SecondaryColor, I(c.StadiumCapacity), I(c.TransferBudget), I(c.WeeklyWageBudget)));
        }
        return string.Join("\n", rows) + "\n";
    }

    public static string PlayersCsv(GeneratedWorld world)
    {
        if (world is null) throw new ArgumentNullException(nameof(world));
        var attrs = Enum.GetValues(typeof(PlayerAttribute)).Cast<PlayerAttribute>().ToArray();
        var hidden = Enum.GetValues(typeof(HiddenAttribute)).Cast<HiddenAttribute>().Where(a => a != HiddenAttribute.Potential).ToArray();
        var header = new[] { "id", "clubId", "name", "nationality", "age", "positions", "role" }
            .Concat(attrs.Select(a => a.ToString())).Concat(hidden.Select(a => a.ToString()))
            .Concat(new[] { "ovr", "potential", "weeklyWage", "durationYears", "promisedRole", "signingBonus", "goalBonus", "cleanSheetBonus", "releaseClause" });
        var rows = new List<string> { string.Join(",", header) };
        rows.AddRange(world.Players.OrderBy(p => p.Player.Id, StringComparer.Ordinal).Select(p => Csv(
            new[] { p.Player.Id, p.ClubId, p.Name, p.Player.Nationality, I(p.Player.Age), string.Join(";", p.Player.Positions), p.Role.ToString() }
            .Concat(attrs.Select(a => I(p.Player.VisibleAttributes[a])))
            .Concat(hidden.Select(a => I(p.Player.HiddenAttributes[a])))
            .Concat(new[] { I(p.Ovr), I(p.Potential), I(p.Contract.WeeklyWage), I(p.Contract.DurationYears), p.Contract.PromisedRole?.ToString() ?? "",
                I(p.Contract.SigningBonus), I(p.Contract.GoalBonus), I(p.Contract.CleanSheetBonus),
                p.Contract.ReleaseClause is null ? "" : I(p.Contract.ReleaseClause.Value) }).ToArray())));
        return string.Join("\n", rows) + "\n";
    }

    public static string StaffCsv(GeneratedWorld world)
    {
        if (world is null) throw new ArgumentNullException(nameof(world));
        return "id,clubId,name,role\n" + string.Join("\n", world.Clubs.OrderBy(c => c.Club.Id, StringComparer.Ordinal).SelectMany(c =>
            c.Club.Staff.OrderBy(s => s.Id, StringComparer.Ordinal).Select(s => Csv(s.Id, c.Club.Id, s.Name, s.Role.ToString())))) + "\n";
    }

    /// <summary>
    /// Canonical byte representation used for the world hash: UTF-8 without BOM and LF line endings. One metadata line
    /// (seed, generator version, pool versions, club count and squad size) is followed by the exact exported CSVs, each
    /// introduced by its section header. Generation parameters are frozen by the generator version and are not included.
    /// </summary>
    public static byte[] CanonicalBytes(GeneratedWorld world)
    {
        if (world is null) throw new ArgumentNullException(nameof(world));
        var text = new StringBuilder()
            .Append("seed=").Append(world.SeedWorld)
            .Append(";generatorVersion=").Append(world.GeneratorVersion)
            .Append(";clubPoolVersion=").Append(world.ClubPoolVersion)
            .Append(";namePoolVersion=").Append(world.NamePoolVersion)
            .Append(";clubs=").Append(I(world.Clubs.Count))
            .Append(";squadSize=").Append(I(world.SquadSize)).Append('\n')
            .Append("[clubs.csv]\n").Append(ClubsCsv(world))
            .Append("[players.csv]\n").Append(PlayersCsv(world))
            .Append("[staff.csv]\n").Append(StaffCsv(world))
            .ToString();
        return new UTF8Encoding(false).GetBytes(text);
    }

    /// <summary>The xxHash64 of <see cref="CanonicalBytes"/> as 16 lowercase hexadecimal digits.</summary>
    public static string ComputeHash(GeneratedWorld world) =>
        StableHash64.Compute(CanonicalBytes(world)).ToString("x16", CultureInfo.InvariantCulture);

    private static string Csv(params string[] fields) =>
        string.Join(",", fields.Select(v => "\"" + v.Replace("\"", "\"\"") + "\""));

    private static string I(long value) => value.ToString(CultureInfo.InvariantCulture);
}
