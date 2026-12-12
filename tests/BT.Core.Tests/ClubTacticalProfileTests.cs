using System;
using System.IO;
using System.Linq;
using System.Text;
using BT.Core.Domain;
using BT.Core.Rng;
using BT.Core.Sim;
using Xunit;

namespace BT.Core.Tests;

public sealed class ClubTacticalProfileTests
{
    private static ClubTacticalProfileParams Production => WorldTestSupport.ProductionParams.TacticalAi.ClubProfiles;

    private static ClubTacticalProfileParams WithRange(int range, int aggression = 65, int directness = 40) =>
        ParamsConfig.LoadJson(Override(range, aggression, directness)).TacticalAi.ClubProfiles;

    private static string Override(int range, int aggression, int directness)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(WorldTestSupport.ProductionParamsJson)!;
        var clubProfiles = node["tacticalAi"]!["clubProfiles"]!;
        clubProfiles["variationRange"] = range;
        foreach (var profile in clubProfiles["profiles"]!.AsArray())
        {
            profile!["aggression"] = aggression;
            profile["directness"] = directness;
        }
        return node.ToJsonString();
    }

    private static (int Aggression, int Directness) Offsets(string clubId, int range)
    {
        var hash = StableHash64.Compute(new UTF8Encoding(false).GetBytes(clubId));
        var span = (ulong)(2 * range + 1);
        return ((int)((hash & 0xFFFFFFFFUL) % span) - range, (int)((hash >> 32) % span) - range);
    }

    [Fact]
    public void DeriveAddsHashOffsetToProfileBase()
    {
        var derived = ClubTacticalProfileDeriver.Derive("CLUB-001", SquadProfile.Favorite, Production);
        Assert.Equal(59, derived.Aggression);
        Assert.Equal(48, derived.Directness);
    }

    [Theory]
    [InlineData("CLUB-001", -6, 8)]
    [InlineData("CLUB-002", 4, -1)]
    [InlineData("CLUB-003", 5, -6)]
    [InlineData("CLUB-004", -6, -5)]
    [InlineData("CLUB-005", 0, -8)]
    [InlineData("CLUB-006", -10, -7)]
    [InlineData("CLUB-007", 3, -8)]
    [InlineData("CLUB-008", 10, -4)]
    [InlineData("CLUB-009", 5, -1)]
    [InlineData("CLUB-010", 9, 2)]
    public void OffsetsMatchStableHash64ReferenceVectors(string clubId, int aggressionOffset, int directnessOffset)
    {
        Assert.Equal((aggressionOffset, directnessOffset), Offsets(clubId, 10));
        var derived = ClubTacticalProfileDeriver.Derive(clubId, SquadProfile.UpperHalf, Production);
        Assert.Equal(55 + aggressionOffset, derived.Aggression);
        Assert.Equal(45 + directnessOffset, derived.Directness);
    }

    [Fact]
    public void OffsetsReachBothEndsOfTheRange()
    {
        Assert.Equal(-10, ClubTacticalProfileDeriver.Derive("CLUB-006", SquadProfile.UpperHalf, Production).Aggression - 55);
        Assert.Equal(10, ClubTacticalProfileDeriver.Derive("CLUB-008", SquadProfile.UpperHalf, Production).Aggression - 55);
    }

    [Fact]
    public void OffsetsNeverExceedConfiguredRange()
    {
        var parameters = Production;
        foreach (var profile in Enum.GetValues(typeof(SquadProfile)).Cast<SquadProfile>())
            for (var i = 1; i <= 40; i++)
            {
                var derived = ClubTacticalProfileDeriver.Derive($"CLUB-{i:000}", profile, parameters);
                var baseValues = parameters.Profiles[profile];
                Assert.InRange(derived.Aggression - baseValues.Aggression, -10, 10);
                Assert.InRange(derived.Directness - baseValues.Directness, -10, 10);
            }
    }

    [Fact]
    public void ResultIsClampedToZeroAndHundred()
    {
        var low = WithRange(50, 0, 0);
        var high = WithRange(50, 100, 100);
        for (var i = 1; i <= 40; i++)
        {
            var id = $"CLUB-{i:000}";
            var down = ClubTacticalProfileDeriver.Derive(id, SquadProfile.Favorite, low);
            var up = ClubTacticalProfileDeriver.Derive(id, SquadProfile.Favorite, high);
            Assert.InRange(down.Aggression, 0, 100); Assert.InRange(down.Directness, 0, 100);
            Assert.InRange(up.Aggression, 0, 100); Assert.InRange(up.Directness, 0, 100);
            var (aggression, directness) = Offsets(id, 50);
            Assert.Equal(Math.Max(0, aggression), down.Aggression);
            Assert.Equal(Math.Max(0, directness), down.Directness);
            Assert.Equal(Math.Min(100, 100 + aggression), up.Aggression);
            Assert.Equal(Math.Min(100, 100 + directness), up.Directness);
        }
    }

    [Fact]
    public void ZeroRangeReturnsBase()
    {
        var derived = ClubTacticalProfileDeriver.Derive("CLUB-007", SquadProfile.LowerHalf, WithRange(0));
        Assert.Equal(65, derived.Aggression);
        Assert.Equal(40, derived.Directness);
    }

    [Fact]
    public void DeriveIsDeterministic()
    {
        var first = ClubTacticalProfileDeriver.Derive("CLUB-017", SquadProfile.RelegationCandidate, Production);
        var second = ClubTacticalProfileDeriver.Derive("CLUB-017", SquadProfile.RelegationCandidate, Production);
        Assert.Equal((first.Aggression, first.Directness), (second.Aggression, second.Directness));
    }

    [Fact]
    public void RejectsBlankIdNullParamsAndUndefinedProfile()
    {
        Assert.Throws<ArgumentException>(() => ClubTacticalProfileDeriver.Derive(" ", SquadProfile.Favorite, Production));
        Assert.Throws<ArgumentNullException>(() => ClubTacticalProfileDeriver.Derive("CLUB-001", SquadProfile.Favorite, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => ClubTacticalProfileDeriver.Derive("CLUB-001", (SquadProfile)99, Production));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClubTacticalProfile(-1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClubTacticalProfile(0, 101));
    }
}
