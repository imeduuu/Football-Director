using System;
using System.Text;
using BT.Core.Domain;
using BT.Core.Rng;

namespace BT.Core.Sim;

/// <summary>Base aggression and directness (0-100) of a club's manager, used by the initial-tactics rule.</summary>
public sealed class ClubTacticalProfile
{
    public ClubTacticalProfile(int aggression, int directness)
    {
        Aggression = aggression is >= 0 and <= 100 ? aggression : throw new ArgumentOutOfRangeException(nameof(aggression));
        Directness = directness is >= 0 and <= 100 ? directness : throw new ArgumentOutOfRangeException(nameof(directness));
    }

    public int Aggression { get; }
    public int Directness { get; }
}

/// <summary>Derives a club's tactical profile from its squad profile plus a deterministic per-club offset (decision D1).</summary>
public static class ClubTacticalProfileDeriver
{
    /// <summary>
    /// Adds to the profile base a hash-derived offset in [-R,+R] for each trait, where R is the configured variation range.
    /// The xxHash64 of the UTF-8 club id supplies the aggression offset (low 32 bits) and the directness offset (high 32 bits).
    /// </summary>
    public static ClubTacticalProfile Derive(string clubId, SquadProfile profile, ClubTacticalProfileParams parameters)
    {
        if (string.IsNullOrWhiteSpace(clubId)) throw new ArgumentException("A club id is required.", nameof(clubId));
        if (parameters is null) throw new ArgumentNullException(nameof(parameters));
        if (!Enum.IsDefined(typeof(SquadProfile), profile) || !parameters.Profiles.TryGetValue(profile, out var baseValues))
            throw new ArgumentOutOfRangeException(nameof(profile));
        var range = parameters.VariationRange;
        var hash = StableHash64.Compute(new UTF8Encoding(false).GetBytes(clubId));
        var span = (ulong)(2 * range + 1);
        var aggressionOffset = (int)((hash & 0xFFFFFFFFUL) % span) - range;
        var directnessOffset = (int)((hash >> 32) % span) - range;
        return new ClubTacticalProfile(Clamp(baseValues.Aggression + aggressionOffset), Clamp(baseValues.Directness + directnessOffset));
    }

    private static int Clamp(int value) => value < 0 ? 0 : value > 100 ? 100 : value;
}
