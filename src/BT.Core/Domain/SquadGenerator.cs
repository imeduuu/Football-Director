using System;
using System.Collections.Generic;
using System.Linq;
using BT.Core.Rng;

namespace BT.Core.Domain;

public enum SquadProfile { Favorite, UpperHalf, LowerHalf, RelegationCandidate }

/// <summary>Builds deterministic Slice and MVP squads with age and formation coverage constraints.</summary>
public sealed class SquadGenerator
{
    private readonly AttributeGenerator _attributes;
    private readonly OvrCalculator _ovrCalculator;
    private readonly BT.Core.SquadGenerationParams _parameters;

    public SquadGenerator(AttributeGenerator attributes, OvrCalculator ovrCalculator, BT.Core.SquadGenerationParams parameters)
    {
        _attributes = attributes ?? throw new ArgumentNullException(nameof(attributes));
        _ovrCalculator = ovrCalculator ?? throw new ArgumentNullException(nameof(ovrCalculator));
        _parameters = parameters ?? throw new ArgumentNullException(nameof(parameters));
    }

    public IReadOnlyList<Player> Generate(int size, string clubId, int divisionLevel, double clubReputation,
        string nationality, SquadProfile profile, ulong seed, ulong sequence = 0) =>
        GenerateDetailed(size, clubId, divisionLevel, clubReputation, nationality, profile, seed, sequence).Players;

    public GeneratedSquad GenerateDetailed(int size, string clubId, int divisionLevel, double clubReputation,
        string nationality, SquadProfile profile, ulong seed, ulong sequence = 0)
    {
        if (!_parameters.Compositions.TryGetValue(size, out var composition))
            throw new ArgumentOutOfRangeException(nameof(size), "Squad size has no configured composition.");
        if (string.IsNullOrWhiteSpace(clubId)) throw new ArgumentException("A club id is required.", nameof(clubId));
        if (string.IsNullOrWhiteSpace(nationality)) throw new ArgumentException("A nationality is required.", nameof(nationality));

        if (!_parameters.Profiles.TryGetValue(profile, out var bands)) throw new ArgumentOutOfRangeException(nameof(profile));
        var (meanMin, meanMax, starterMin, starterMax, benchMin, benchMax) =
            (bands.MeanMinimum, bands.MeanMaximum, bands.StarterMinimum, bands.StarterMaximum, bands.BenchMinimum, bands.BenchMaximum);
        var ages = CreateAges(size);
        // Weighted centre of the starter and bench bands (11 starters, the rest on the bench).
        var starterCentre = (bands.StarterMinimum + bands.StarterMaximum) / 2.0;
        var benchCentre = (bands.BenchMinimum + bands.BenchMaximum) / 2.0;
        var targetMean = (11 * starterCentre + (size - 11) * benchCentre) / size +
            (clubReputation - _parameters.ReferenceReputation) * _parameters.ReputationMeanShift -
            (divisionLevel - _parameters.ReferenceDivisionLevel) * _parameters.DivisionMeanShift;
        targetMean = targetMean < meanMin ? meanMin : targetMean > meanMax ? meanMax : targetMean;
        var adjustment = targetMean - _parameters.ReferenceOvr - _attributes.ExpectedContextShift(divisionLevel, clubReputation);
        var minimumCoverage = _parameters.MinimumBandCoverage;
        var parent = new Pcg32(seed, sequence);
        Candidate? best = null;
        var lastHardFailure = "no attempt was made";
        var attemptsUsed = 0;
        for (var attempt = 0; attempt < _parameters.MaxAttempts; attempt++)
        {
            attemptsUsed = attempt + 1;
            var positions = CreatePositions(composition);
            var rng = parent.Fork((ulong)attempt);
            Shuffle(positions, ref rng);
            var candidateAges = new List<int>(ages);
            Shuffle(candidateAges, ref rng);
            var squad = new List<Player>(size);
            var ovr = new int[size];
            var hasDefensiveMidfielderCover = false;
            for (var i = 0; i < size; i++)
            {
                var position = positions[i];
                var generated = _attributes.Generate(divisionLevel, clubReputation, candidateAges[i], RoleFor(position), ref rng,
                    meanAdjustment: adjustment);
                ovr[i] = generated.Ovr;
                var visible = new Dictionary<Attribute, int>(generated.Values);
                var hidden = Enum.GetValues(typeof(HiddenAttribute)).Cast<HiddenAttribute>()
                    .ToDictionary(x => x, _ => rng.NextInt(1, 100));
                var defensiveMidfielderCover = position == Position.CentralMidfielder && !hasDefensiveMidfielderCover;
                if (defensiveMidfielderCover) hasDefensiveMidfielderCover = true;
                squad.Add(new Player($"{clubId}-P{i + 1:00}", visible, hidden, candidateAges[i], nationality,
                    SecondaryPositions(position, defensiveMidfielderCover), null));
            }

            // Hard constraints: an attempt that breaks one is rejected and the next one is tried.
            var hardFailure = ValidateSquad(squad, size, composition);
            var lineup = hardFailure == null ? SelectBestLineup(squad) : null;
            if (hardFailure == null && lineup == null) hardFailure = "Generated squad cannot cover the 4-4-2 and 4-3-3 formations.";
            if (hardFailure != null || lineup == null)
            {
                lastHardFailure = hardFailure ?? lastHardFailure;
                continue;
            }

            var starterIndices = lineup.Select(x => x.PlayerIndex).ToHashSet();
            var reserves = Enumerable.Range(0, size).Where(i => !starterIndices.Contains(i)).Select(i => ovr[i]).ToArray();
            var starterRatings = lineup.Select(x => x.Ovr).ToArray();
            var starterCoverage = starterRatings.Count(value => value >= bands.StarterMinimum && value <= bands.StarterMaximum) / 11.0;
            var benchCoverage = reserves.Count(value => value >= bands.BenchMinimum && value <= bands.BenchMaximum) / (double)reserves.Length;
            var mean = ovr.Average();
            var meanWithin = mean >= meanMin && mean <= meanMax;
            var met = (meanWithin ? 1 : 0) + (starterCoverage >= minimumCoverage ? 1 : 0) + (benchCoverage >= minimumCoverage ? 1 : 0);
            var candidate = new Candidate(squad, lineup, attempt + 1, mean, meanWithin, met, starterCoverage, benchCoverage,
                mean < meanMin ? meanMin - mean : mean > meanMax ? mean - meanMax : 0.0);
            if (met == 3)
                return candidate.ToSquad(profile, targetMean, attemptsUsed, usedFallback: false);
            if (best == null || candidate.IsBetterThan(best)) best = candidate;
            adjustment += targetMean - mean;
        }

        if (best == null)
            throw new InvalidOperationException(FormattableString.Invariant(
                $"Could not generate a {profile} squad for club '{clubId}' after {_parameters.MaxAttempts} attempts: {lastHardFailure}"));
        return best.ToSquad(profile, targetMean, attemptsUsed, usedFallback: true);
    }

    private sealed class Candidate
    {
        public Candidate(List<Player> squad, Lineup lineup, int attempt, double mean, bool meanWithin, int criteriaMet,
            double starterCoverage, double benchCoverage, double meanDistance)
        {
            Squad = squad; Lineup = lineup; Attempt = attempt; Mean = mean; MeanWithin = meanWithin; CriteriaMet = criteriaMet;
            StarterCoverage = starterCoverage; BenchCoverage = benchCoverage; MeanDistance = meanDistance;
        }
        public List<Player> Squad { get; }
        public Lineup Lineup { get; }
        public int Attempt { get; }
        public double Mean { get; }
        public bool MeanWithin { get; }
        public int CriteriaMet { get; }
        public double StarterCoverage { get; }
        public double BenchCoverage { get; }
        public double MeanDistance { get; }

        /// <summary>Strict lexicographic improvement: criteria met, weakest coverage, total coverage, closeness of the mean.</summary>
        public bool IsBetterThan(Candidate other)
        {
            if (CriteriaMet != other.CriteriaMet) return CriteriaMet > other.CriteriaMet;
            var minimum = StarterCoverage < BenchCoverage ? StarterCoverage : BenchCoverage;
            var otherMinimum = other.StarterCoverage < other.BenchCoverage ? other.StarterCoverage : other.BenchCoverage;
            if (minimum != otherMinimum) return minimum > otherMinimum;
            var total = StarterCoverage + BenchCoverage;
            var otherTotal = other.StarterCoverage + other.BenchCoverage;
            if (total != otherTotal) return total > otherTotal;
            return MeanDistance < other.MeanDistance;
        }

        public GeneratedSquad ToSquad(SquadProfile profile, double targetMean, int attemptsUsed, bool usedFallback) =>
            new GeneratedSquad(Squad.AsReadOnly(), profile, targetMean, Mean,
                Lineup.Select(x => Squad[x.PlayerIndex].Id).ToArray(), Lineup.Formation, attemptsUsed,
                StarterCoverage, BenchCoverage, usedFallback, Attempt, MeanWithin);
    }

    private Lineup? SelectBestLineup(IReadOnlyList<Player> squad)
    {
        var fourFourTwo = new[]
        {
            new LineupSlot(Position.Goalkeeper, Role.Goalkeeper), new LineupSlot(Position.LeftBack, Role.DefensiveFullBack),
            new LineupSlot(Position.CentreBack, Role.CentreBackMarker), new LineupSlot(Position.CentreBack, Role.CentreBackMarker),
            new LineupSlot(Position.RightBack, Role.DefensiveFullBack), new LineupSlot(Position.LeftWinger, Role.Winger),
            new LineupSlot(Position.CentralMidfielder, Role.BoxToBoxMidfielder), new LineupSlot(Position.CentralMidfielder, Role.BoxToBoxMidfielder),
            new LineupSlot(Position.RightWinger, Role.Winger), new LineupSlot(Position.Striker, Role.AdvancedForward),
            new LineupSlot(Position.Striker, Role.AdvancedForward)
        };
        var fourThreeThree = new[]
        {
            new LineupSlot(Position.Goalkeeper, Role.Goalkeeper), new LineupSlot(Position.LeftBack, Role.DefensiveFullBack),
            new LineupSlot(Position.CentreBack, Role.CentreBackMarker), new LineupSlot(Position.CentreBack, Role.CentreBackMarker),
            new LineupSlot(Position.RightBack, Role.DefensiveFullBack), new LineupSlot(Position.DefensiveMidfielder, Role.DefensiveMidfielderDestroyer),
            new LineupSlot(Position.CentralMidfielder, Role.BoxToBoxMidfielder), new LineupSlot(Position.CentralMidfielder, Role.BoxToBoxMidfielder),
            new LineupSlot(Position.LeftWinger, Role.Winger), new LineupSlot(Position.RightWinger, Role.Winger),
            new LineupSlot(Position.Striker, Role.AdvancedForward)
        };
        var best442 = BestAssignment(squad, fourFourTwo);
        var best433 = BestAssignment(squad, fourThreeThree);
        if (best442 == null || best433 == null) return null;
        return best433.Sum(x => x.Ovr) > best442.Sum(x => x.Ovr) ? new Lineup("4-3-3", best433) : new Lineup("4-4-2", best442);
    }

    private IReadOnlyList<LineupPick>? BestAssignment(IReadOnlyList<Player> squad, IReadOnlyList<LineupSlot> slots)
    {
        var stateCount = 1 << slots.Count;
        var ratings = new int[squad.Count, slots.Count];
        for (var playerIndex = 0; playerIndex < squad.Count; playerIndex++)
            for (var slotIndex = 0; slotIndex < slots.Count; slotIndex++)
                if (squad[playerIndex].Positions.Contains(slots[slotIndex].Position))
                    ratings[playerIndex, slotIndex] = _ovrCalculator.Calculate(squad[playerIndex], slots[slotIndex].Role, 100);
        var canPlay = new bool[squad.Count, slots.Count];
        for (var playerIndex = 0; playerIndex < squad.Count; playerIndex++)
            for (var slotIndex = 0; slotIndex < slots.Count; slotIndex++)
                canPlay[playerIndex, slotIndex] = squad[playerIndex].Positions.Contains(slots[slotIndex].Position);
        // choice[player][mask] is the slot given to that player in the best way to fill mask after considering
        // players 0..player, or -1 when the player is skipped (the previous layer's best is kept on ties).
        var choice = new sbyte[squad.Count][];
        var scores = new int[stateCount];
        var nextScores = new int[stateCount];
        Array.Fill(scores, int.MinValue);
        scores[0] = 0;
        for (var playerIndex = 0; playerIndex < squad.Count; playerIndex++)
        {
            Array.Copy(scores, nextScores, stateCount);
            var layer = new sbyte[stateCount];
            Array.Fill(layer, (sbyte)-1);
            choice[playerIndex] = layer;
            for (var mask = 0; mask < stateCount; mask++)
            {
                if (scores[mask] == int.MinValue) continue;
                for (var slotIndex = 0; slotIndex < slots.Count; slotIndex++)
                {
                    var bit = 1 << slotIndex;
                    if ((mask & bit) != 0 || !canPlay[playerIndex, slotIndex]) continue;
                    var nextMask = mask | bit;
                    var score = scores[mask] + ratings[playerIndex, slotIndex];
                    if (score <= nextScores[nextMask]) continue;
                    nextScores[nextMask] = score;
                    layer[nextMask] = (sbyte)slotIndex;
                }
            }
            (scores, nextScores) = (nextScores, scores);
        }
        var finalMask = stateCount - 1;
        if (scores[finalMask] == int.MinValue) return null;
        var assigned = new int[slots.Count];
        var currentMask = finalMask;
        for (var playerIndex = squad.Count - 1; playerIndex >= 0; playerIndex--)
        {
            var slotIndex = choice[playerIndex][currentMask];
            if (slotIndex < 0) continue;
            assigned[slotIndex] = playerIndex;
            currentMask &= ~(1 << slotIndex);
        }
        return slots.Select((slot, index) => new LineupPick(assigned[index], ratings[assigned[index], index])).ToArray();
    }

    private static List<Position> CreatePositions(BT.Core.SquadComposition c)
    {
        var result = Enumerable.Repeat(Position.Goalkeeper, c.Goalkeepers).ToList();
        result.Add(Position.LeftBack);
        result.Add(Position.RightBack);
        result.AddRange(Enumerable.Repeat(Position.CentreBack, c.Defenders - 2));
        result.AddRange(Enumerable.Repeat(Position.CentralMidfielder, c.Midfielders - 2));
        result.Add(Position.LeftWinger);
        result.Add(Position.RightWinger);
        result.AddRange(Enumerable.Repeat(Position.Striker, c.Forwards));
        return result;
    }

    private static List<int> CreateAges(int size)
    {
        var result = new List<int>(size);
        for (var pair = 0; pair < size / 2; pair++)
        {
            var offset = pair % 8 + 1;
            result.Add(26 - offset);
            result.Add(26 + offset);
        }
        if ((size & 1) != 0) result.Add(26);
        return result;
    }

    private static IReadOnlyList<Position> SecondaryPositions(Position primary, bool defensiveMidfielderCover = false) => primary switch
    {
        Position.LeftBack or Position.RightBack => new[] { primary, Position.CentreBack },
        Position.CentralMidfielder when defensiveMidfielderCover => new[] { primary, Position.DefensiveMidfielder },
        _ => new[] { primary }
    };

    private static Role RoleFor(Position position) => position switch
    {
        Position.Goalkeeper => Role.Goalkeeper,
        Position.CentreBack => Role.CentreBackMarker,
        Position.LeftBack or Position.RightBack => Role.DefensiveFullBack,
        Position.DefensiveMidfielder => Role.DefensiveMidfielderDestroyer,
        Position.CentralMidfielder => Role.BoxToBoxMidfielder,
        Position.AttackingMidfielder => Role.AttackingMidfielderPlaymaker,
        Position.LeftWinger or Position.RightWinger => Role.Winger,
        Position.Striker => Role.AdvancedForward,
        _ => throw new ArgumentOutOfRangeException(nameof(position))
    };

    private static string? ValidateSquad(IReadOnlyList<Player> squad, int expectedSize,
        BT.Core.SquadComposition c)
    {
        if (squad.Count != expectedSize || squad.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != expectedSize)
            return "Generated squad has an invalid size or duplicate player ids.";
        var meanAge = squad.Average(x => x.Age);
        if (meanAge is < 25 or > 27) return "Generated squad age mean is outside 25-27.";
        var primaryCounts = squad.GroupBy(x => x.Positions[0]).ToDictionary(x => x.Key, x => x.Count());
        int Count(Position p) => primaryCounts.TryGetValue(p, out var count) ? count : 0;
        if (Count(Position.Goalkeeper) != c.Goalkeepers ||
            Count(Position.LeftBack) + Count(Position.RightBack) + Count(Position.CentreBack) != c.Defenders ||
            Count(Position.CentralMidfielder) + Count(Position.LeftWinger) + Count(Position.RightWinger) != c.Midfielders ||
            Count(Position.Striker) != c.Forwards || Count(Position.Goalkeeper) < 2 ||
            c.Defenders < 2 || c.Midfielders < 2 || c.Forwards < 2)
            return "Generated squad does not match its required line composition.";

        var outfield = squad.Where(x => x.Positions[0] != Position.Goalkeeper).ToArray();
        bool CanCover(Position p, int required) => outfield.Count(x => x.Positions.Contains(p)) >= required;
        if (!CanCover(Position.LeftBack, 1) || !CanCover(Position.RightBack, 1) ||
            !CanCover(Position.CentreBack, 2) || !CanCover(Position.CentralMidfielder, 3) ||
            !CanCover(Position.DefensiveMidfielder, 1) ||
            !CanCover(Position.LeftWinger, 1) || !CanCover(Position.RightWinger, 1) ||
            !CanCover(Position.Striker, 2))
            return "Generated squad cannot cover a required Slice formation position.";
        return null;
    }

    private static void Shuffle<T>(IList<T> values, ref Pcg32 rng)
    {
        for (var i = values.Count - 1; i > 0; i--)
        {
            var j = rng.NextInt(0, i + 1);
            (values[i], values[j]) = (values[j], values[i]);
        }
    }

    private sealed class LineupSlot
    {
        public LineupSlot(Position position, Role role) { Position = position; Role = role; }
        public Position Position { get; }
        public Role Role { get; }
    }
    private sealed class LineupPick
    {
        public LineupPick(int playerIndex, int ovr) { PlayerIndex = playerIndex; Ovr = ovr; }
        public int PlayerIndex { get; }
        public int Ovr { get; }
    }
    private sealed class Lineup : IReadOnlyList<LineupPick>
    {
        private readonly IReadOnlyList<LineupPick> _picks;
        public Lineup(string formation, IReadOnlyList<LineupPick> picks) { Formation = formation; _picks = picks; }
        public string Formation { get; }
        public int Count => _picks.Count;
        public LineupPick this[int index] => _picks[index];
        public IEnumerator<LineupPick> GetEnumerator() => _picks.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

/// <summary>Generated squad plus the generation metadata required for reproducibility and reporting.</summary>
public sealed class GeneratedSquad
{
    internal GeneratedSquad(IReadOnlyList<Player> players, SquadProfile profile, double targetMeanOvr,
        double meanOvr, IReadOnlyList<string> starterIds, string formation, int attempts,
        double starterBandCoverage, double benchBandCoverage, bool usedBestAttemptFallback, int selectedAttempt,
        bool meanWithinProfile)
    {
        Players = players; Profile = profile; TargetMeanOvr = targetMeanOvr; MeanOvr = meanOvr;
        StarterIds = Array.AsReadOnly(starterIds.ToArray()); Formation = formation; Attempts = attempts;
        StarterBandCoverage = starterBandCoverage; BenchBandCoverage = benchBandCoverage;
        UsedBestAttemptFallback = usedBestAttemptFallback; SelectedAttempt = selectedAttempt; MeanWithinProfile = meanWithinProfile;
    }
    public IReadOnlyList<Player> Players { get; }
    public SquadProfile Profile { get; }
    public double TargetMeanOvr { get; }
    public double MeanOvr { get; }
    public IReadOnlyList<string> StarterIds { get; }
    public string Formation { get; }
    /// <summary>Attempts consumed, including the selected one.</summary>
    public int Attempts { get; }
    public double StarterBandCoverage { get; }
    public double BenchBandCoverage { get; }
    /// <summary>True when no attempt met every indicative band and the best valid attempt was returned.</summary>
    public bool UsedBestAttemptFallback { get; }
    /// <summary>One-based number of the attempt whose squad was returned.</summary>
    public int SelectedAttempt { get; }
    public bool MeanWithinProfile { get; }
}
