using System;
using System.Collections.Generic;
using System.Linq;
using BT.Core.Domain;
using PlayerAttribute = BT.Core.Domain.Attribute;

namespace BT.Core.Sim;

/// <summary>
/// Deterministic optimal assignment of available players to formation slots (GDD 21 and 25).
/// The cost is lexicographic: fewest goalkeepers in outfield slots, fewest emergency goalkeepers, fewest adapted
/// players, highest emergency-goalkeeper rating, highest total score, then ordinal player id ranks (unique optimum).
/// </summary>
public sealed class LineupSelector
{
    // Numeric resolution used to turn double scores into integers for the exact solver (not a balance value).
    private const long ScoreScale = 1_000_000;
    private const int FixedComponents = 5;

    private readonly OvrCalculator _ovr;
    private readonly LineupSelectionWeights _weights;
    private readonly PositionalFamiliarityParams _familiarity;

    public LineupSelector(OvrCalculator ovr, LineupSelectionWeights weights, PositionalFamiliarityParams familiarity)
    {
        _ovr = ovr ?? throw new ArgumentNullException(nameof(ovr));
        _weights = weights ?? throw new ArgumentNullException(nameof(weights));
        _familiarity = familiarity ?? throw new ArgumentNullException(nameof(familiarity));
    }

    public LineupSelection Select(IReadOnlyList<LineupCandidate> candidates,
        IReadOnlyList<LineupSlot> slots)
    {
        if (candidates is null) throw new ArgumentNullException(nameof(candidates));
        if (slots is null) throw new ArgumentNullException(nameof(slots));
        if (slots.Count == 0 || slots.Any(slot => slot is null)) throw new ArgumentException("At least one valid slot is required.", nameof(slots));
        if (candidates.Any(candidate => candidate is null)) throw new ArgumentException("Candidates cannot contain null entries.", nameof(candidates));
        if (candidates.Select(candidate => candidate.Player.Id).Distinct(StringComparer.Ordinal).Count() != candidates.Count)
            throw new ArgumentException("Candidate player ids must be unique.", nameof(candidates));
        if (slots.Count(candidate => candidate.Position == Position.Goalkeeper) != 1)
            throw new ArgumentException("The formation must contain exactly one goalkeeper slot.", nameof(slots));

        var available = candidates.Where(candidate => !candidate.IsInjured && !candidate.IsSuspended)
            .OrderBy(candidate => candidate.Player.Id, StringComparer.Ordinal).ToArray();
        if (available.Length < slots.Count)
            return new LineupSelection(Array.AsReadOnly(Array.Empty<LineupDecision>()), 0.0, LineupSelectionStatus.InsufficientPlayers,
                available.Length, slots.Count, LineupAlerts.InsufficientPlayersKey);

        var edges = new ScoredEdge[slots.Count, available.Length];
        var costs = new LexCost[slots.Count, available.Length];
        for (var slotIndex = 0; slotIndex < slots.Count; slotIndex++)
            for (var rank = 0; rank < available.Length; rank++)
            {
                var edge = BuildEdge(slotIndex, slots[slotIndex], available[rank]);
                edges[slotIndex, rank] = edge;
                costs[slotIndex, rank] = BuildCost(edge, rank, slots.Count);
            }

        var columns = LexicographicAssignment.Solve(costs);
        var decisions = new LineupDecision[slots.Count];
        for (var slotIndex = 0; slotIndex < slots.Count; slotIndex++)
        {
            var edge = edges[slotIndex, columns[slotIndex]];
            decisions[slotIndex] = new LineupDecision(slotIndex, slots[slotIndex], edge.Candidate.Player.Id, edge.Kind, edge.Ovr,
                edge.Familiarity, edge.SelectionRating, edge.RatingPenalty, edge.OvrPoints, edge.FamiliarityPoints,
                edge.FitPoints, edge.MoralePoints, edge.LoadPoints, edge.Total);
        }
        return new LineupSelection(Array.AsReadOnly(decisions), decisions.Sum(item => item.TotalScore),
            LineupSelectionStatus.Complete, available.Length, slots.Count, null);
    }

    /// <summary>
    /// Rating used to select a goalkeeper-slot player who has no goalkeeper position:
    /// EGR = round((gw*Goalkeeping + pw*Positioning) * familiarity/100 * ratingFactor). The unpenalized rating
    /// (same formula without ratingFactor) is returned through <paramref name="unpenalized"/>.
    /// </summary>
    internal static int EmergencyGoalkeeperRating(Player player, int familiarity, EmergencyGoalkeeperWeights weights, out int unpenalized)
    {
        if (player is null) throw new ArgumentNullException(nameof(player));
        return EmergencyGoalkeeperRating(player.VisibleAttributes[PlayerAttribute.Goalkeeping],
            player.VisibleAttributes[PlayerAttribute.Positioning], familiarity, weights, out unpenalized);
    }

    /// <summary>Same rating from explicit attribute values (used in match with a player's effective attributes).</summary>
    internal static int EmergencyGoalkeeperRating(int goalkeeping, int positioning, int familiarity,
        EmergencyGoalkeeperWeights weights, out int unpenalized)
    {
        if (weights is null) throw new ArgumentNullException(nameof(weights));
        var baseValue = weights.GoalkeepingWeight * goalkeeping + weights.PositioningWeight * positioning;
        unpenalized = checked((int)(baseValue * familiarity / 100.0 + 0.5));
        return checked((int)(baseValue * familiarity / 100.0 * weights.RatingFactor + 0.5));
    }

    private ScoredEdge BuildEdge(int slotIndex, LineupSlot slot, LineupCandidate candidate)
    {
        var player = candidate.Player;
        var natural = player.Positions.Contains(slot.Position);
        var hasGoalkeeperPosition = player.Positions.Contains(Position.Goalkeeper);
        var kind = natural ? LineupAssignmentKind.Natural
            : slot.Position == Position.Goalkeeper ? LineupAssignmentKind.EmergencyGoalkeeper
            : hasGoalkeeperPosition ? LineupAssignmentKind.AdaptedGoalkeeper : LineupAssignmentKind.Adapted;

        int familiarity;
        if (natural) familiarity = candidate.GetFamiliarity(slot.Position);
        else
        {
            familiarity = candidate.TryGetFamiliarity(slot.Position, out var trained) ? trained : _familiarity.Minimum;
            familiarity = familiarity < _familiarity.Minimum ? _familiarity.Minimum
                : familiarity > _familiarity.Maximum ? _familiarity.Maximum : familiarity;
        }

        var ovr = _ovr.Calculate(player, slot.Role, familiarity);
        var rating = ovr;
        var penalty = 0;
        if (kind == LineupAssignmentKind.EmergencyGoalkeeper)
        {
            rating = EmergencyGoalkeeperRating(player, familiarity, _weights.EmergencyGoalkeeper, out var unpenalized);
            penalty = unpenalized - rating;
        }

        var calculatedFitFactor = 1.0 - (_weights.FitnessNeutral - candidate.Fitness) * _weights.FitnessDeclinePerPoint;
        var fitFactor = candidate.Fitness >= _weights.FitnessNeutral ? 1.0 :
            calculatedFitFactor < _weights.FitnessMinimumFactor ? _weights.FitnessMinimumFactor : calculatedFitFactor;
        var moraleFactor = _weights.MoraleBaseFactor + candidate.Morale / 100.0 * _weights.MoraleRangeFactor;
        var ovrPoints = rating * _weights.OvrWeight;
        var familiarityPoints = familiarity * _weights.FamiliarityWeight;
        var fitPoints = rating * (fitFactor - 1.0) * _weights.FitnessWeight;
        var moralePoints = rating * (moraleFactor - 1.0) * _weights.MoraleWeight;
        var loadPoints = candidate.RecentLoad * _weights.RecentLoadWeight;
        return new ScoredEdge(slotIndex, candidate, kind, ovr, familiarity, rating, penalty, ovrPoints,
            familiarityPoints, fitPoints, moralePoints, loadPoints,
            ovrPoints + familiarityPoints + fitPoints + moralePoints + loadPoints);
    }

    private static LexCost BuildCost(ScoredEdge edge, int rank, int slotCount)
    {
        var components = new long[FixedComponents + slotCount];
        components[0] = edge.Kind == LineupAssignmentKind.AdaptedGoalkeeper ? 1 : 0;
        components[1] = edge.Kind == LineupAssignmentKind.EmergencyGoalkeeper ? 1 : 0;
        components[2] = edge.Kind is LineupAssignmentKind.Adapted or LineupAssignmentKind.AdaptedGoalkeeper ? 1 : 0;
        components[3] = edge.Kind == LineupAssignmentKind.EmergencyGoalkeeper ? -(long)edge.SelectionRating : 0;
        components[4] = checked(-ScaleScore(edge.Total));
        components[FixedComponents + edge.SlotIndex] = rank;
        return new LexCost(components);
    }

    // Round half away from zero to 1e-6; checked so a non-finite or oversized score fails loudly.
    private static long ScaleScore(double score)
    {
        var scaled = score * ScoreScale;
        return checked((long)(scaled >= 0 ? scaled + 0.5 : scaled - 0.5));
    }

    private sealed class ScoredEdge
    {
        public ScoredEdge(int slotIndex, LineupCandidate candidate, LineupAssignmentKind kind, int ovr, int familiarity,
            int selectionRating, int ratingPenalty, double ovrPoints, double familiarityPoints, double fitPoints,
            double moralePoints, double loadPoints, double total)
        {
            SlotIndex = slotIndex; Candidate = candidate; Kind = kind; Ovr = ovr; Familiarity = familiarity;
            SelectionRating = selectionRating; RatingPenalty = ratingPenalty; OvrPoints = ovrPoints;
            FamiliarityPoints = familiarityPoints; FitPoints = fitPoints; MoralePoints = moralePoints; LoadPoints = loadPoints; Total = total;
        }
        public int SlotIndex { get; }
        public LineupCandidate Candidate { get; }
        public LineupAssignmentKind Kind { get; }
        public int Ovr { get; }
        public int Familiarity { get; }
        public int SelectionRating { get; }
        public int RatingPenalty { get; }
        public double OvrPoints { get; }
        public double FamiliarityPoints { get; }
        public double FitPoints { get; }
        public double MoralePoints { get; }
        public double LoadPoints { get; }
        public double Total { get; }
    }
}

/// <summary>How a player fills a slot: in a listed position or with a fallback.</summary>
public enum LineupAssignmentKind { Natural, Adapted, EmergencyGoalkeeper, AdaptedGoalkeeper }

public enum LineupSelectionStatus { Complete, InsufficientPlayers }

/// <summary>Localization keys of lineup alerts and statuses (catalog: data/i18n).</summary>
public static class LineupAlerts
{
    public const string AdaptedPositionKey = "lineup.alerts.adapted_position";
    public const string EmergencyGoalkeeperKey = "lineup.alerts.emergency_goalkeeper";
    public const string InsufficientPlayersKey = "lineup.status.insufficient_players";
}

/// <summary>Weights of the emergency goalkeeper rating (GDD 25); provisional values come from params.json.</summary>
public sealed class EmergencyGoalkeeperWeights
{
    public EmergencyGoalkeeperWeights(double goalkeepingWeight, double positioningWeight, double ratingFactor)
    {
        var sumError = goalkeepingWeight + positioningWeight - 1.0;
        if (sumError < 0) sumError = -sumError;
        if (!double.IsFinite(goalkeepingWeight) || !double.IsFinite(positioningWeight) || !double.IsFinite(ratingFactor) ||
            goalkeepingWeight is < 0 or > 1 || positioningWeight is < 0 or > 1 || sumError > RoleProfiles.WeightSumTolerance ||
            ratingFactor is <= 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(goalkeepingWeight), "Emergency goalkeeper weights are invalid.");
        GoalkeepingWeight = goalkeepingWeight; PositioningWeight = positioningWeight; RatingFactor = ratingFactor;
    }
    public double GoalkeepingWeight { get; }
    public double PositioningWeight { get; }
    public double RatingFactor { get; }
}

public sealed class LineupSlot
{
    public LineupSlot(Position position, Role role)
    {
        Position = Enum.IsDefined(typeof(Position), position) ? position : throw new ArgumentOutOfRangeException(nameof(position));
        Role = Enum.IsDefined(typeof(Role), role) ? role : throw new ArgumentOutOfRangeException(nameof(role));
    }
    public Position Position { get; }
    public Role Role { get; }
}

/// <summary>Match-day state required by the section 21 lineup score.</summary>
public sealed class LineupCandidate
{
    private readonly IReadOnlyDictionary<Position, int> _familiarity;
    public LineupCandidate(Player player, int fitness, int morale, int recentLoad,
        IReadOnlyDictionary<Position, int> positionalFamiliarity, bool isSuspended = false, bool isInjured = false)
    {
        Player = player ?? throw new ArgumentNullException(nameof(player));
        Fitness = fitness is >= 0 and <= 100 ? fitness : throw new ArgumentOutOfRangeException(nameof(fitness));
        Morale = morale is >= 0 and <= 100 ? morale : throw new ArgumentOutOfRangeException(nameof(morale));
        RecentLoad = recentLoad is >= 0 and <= 100 ? recentLoad : throw new ArgumentOutOfRangeException(nameof(recentLoad));
        if (positionalFamiliarity is null) throw new ArgumentNullException(nameof(positionalFamiliarity));
        if (positionalFamiliarity.Any(pair => !Enum.IsDefined(typeof(Position), pair.Key) || pair.Value is < 0 or > 100))
            throw new ArgumentException("Positional familiarity must be in [0,100].", nameof(positionalFamiliarity));
        _familiarity = new System.Collections.ObjectModel.ReadOnlyDictionary<Position, int>(new Dictionary<Position, int>(positionalFamiliarity));
        IsSuspended = isSuspended; IsInjured = isInjured;
    }
    public Player Player { get; }
    public int Fitness { get; }
    public int Morale { get; }
    public int RecentLoad { get; }
    public bool IsSuspended { get; }
    public bool IsInjured { get; }
    internal bool TryGetFamiliarity(Position position, out int value) => _familiarity.TryGetValue(position, out value);
    internal int GetFamiliarity(Position position) => _familiarity.TryGetValue(position, out var value)
        ? value : throw new InvalidOperationException($"Player '{Player.Id}' has no familiarity value for '{position}'.");
}

/// <summary>Versioned lineup score weights. Values are score points per input unit.</summary>
public sealed class LineupSelectionWeights
{
    public LineupSelectionWeights(double ovrWeight, double familiarityWeight, double fitnessWeight,
        double moraleWeight, double recentLoadWeight, double fitnessNeutral, double fitnessDeclinePerPoint,
        double fitnessMinimumFactor, double moraleBaseFactor, double moraleRangeFactor,
        EmergencyGoalkeeperWeights emergencyGoalkeeper)
    {
        EmergencyGoalkeeper = emergencyGoalkeeper ?? throw new ArgumentNullException(nameof(emergencyGoalkeeper));
        var values = new[] { ovrWeight, familiarityWeight, fitnessWeight, moraleWeight, recentLoadWeight,
            fitnessNeutral, fitnessDeclinePerPoint, fitnessMinimumFactor, moraleBaseFactor, moraleRangeFactor };
        if (values.Any(value => !double.IsFinite(value)) || ovrWeight < 0 || familiarityWeight < 0 ||
            fitnessWeight < 0 || moraleWeight < 0 || recentLoadWeight > 0 || fitnessNeutral is < 0 or > 100 ||
            fitnessDeclinePerPoint < 0 || fitnessMinimumFactor is <= 0 or > 1 || moraleBaseFactor <= 0 || moraleRangeFactor < 0)
            throw new ArgumentOutOfRangeException(nameof(ovrWeight), "Lineup weights and modifiers are invalid.");
        OvrWeight = ovrWeight; FamiliarityWeight = familiarityWeight; FitnessWeight = fitnessWeight; MoraleWeight = moraleWeight;
        RecentLoadWeight = recentLoadWeight; FitnessNeutral = fitnessNeutral; FitnessDeclinePerPoint = fitnessDeclinePerPoint;
        FitnessMinimumFactor = fitnessMinimumFactor; MoraleBaseFactor = moraleBaseFactor; MoraleRangeFactor = moraleRangeFactor;
    }
    public double OvrWeight { get; }
    public double FamiliarityWeight { get; }
    public double FitnessWeight { get; }
    public double MoraleWeight { get; }
    public double RecentLoadWeight { get; }
    public double FitnessNeutral { get; }
    public double FitnessDeclinePerPoint { get; }
    public double FitnessMinimumFactor { get; }
    public double MoraleBaseFactor { get; }
    public double MoraleRangeFactor { get; }
    public EmergencyGoalkeeperWeights EmergencyGoalkeeper { get; }
}

/// <summary>Selection output and auditable, slot-ordered decision log.</summary>
public sealed class LineupSelection
{
    internal LineupSelection(IReadOnlyList<LineupDecision> decisions, double totalScore, LineupSelectionStatus status,
        int availablePlayerCount, int requiredPlayerCount, string? reasonKey)
    {
        Decisions = decisions; TotalScore = totalScore; Status = status; AvailablePlayerCount = availablePlayerCount;
        RequiredPlayerCount = requiredPlayerCount; ReasonKey = reasonKey;
    }
    public IReadOnlyList<LineupDecision> Decisions { get; }
    public double TotalScore { get; }
    public LineupSelectionStatus Status { get; }
    public int AvailablePlayerCount { get; }
    public int RequiredPlayerCount { get; }
    /// <summary>Localization key explaining a non-complete status; null when complete.</summary>
    public string? ReasonKey { get; }
}

public sealed class LineupDecision
{
    internal LineupDecision(int slotIndex, LineupSlot slot, string playerId, LineupAssignmentKind kind, int ovr, int familiarity,
        int selectionRating, int ratingPenalty, double ovrPoints, double familiarityPoints, double fitnessPoints,
        double moralePoints, double loadPoints, double totalScore)
    {
        SlotIndex = slotIndex; Slot = slot; PlayerId = playerId; Kind = kind; Ovr = ovr; Familiarity = familiarity;
        SelectionRating = selectionRating; RatingPenalty = ratingPenalty; OvrPoints = ovrPoints;
        FamiliarityPoints = familiarityPoints; FitnessPoints = fitnessPoints; MoralePoints = moralePoints; LoadPoints = loadPoints; TotalScore = totalScore;
    }
    public int SlotIndex { get; }
    public LineupSlot Slot { get; }
    public string PlayerId { get; }
    public LineupAssignmentKind Kind { get; }
    /// <summary>Real OVR in the slot role (never modified by the emergency penalty).</summary>
    public int Ovr { get; }
    public int Familiarity { get; }
    /// <summary>Rating used for scoring: the OVR, or the emergency goalkeeper rating (EGR).</summary>
    public int SelectionRating { get; }
    /// <summary>Emergency goalkeeper penalty in rating points (EGR0 - EGR); 0 otherwise.</summary>
    public int RatingPenalty { get; }
    public bool IsAdapted => Kind is LineupAssignmentKind.Adapted or LineupAssignmentKind.AdaptedGoalkeeper;
    public bool IsEmergencyGoalkeeper => Kind == LineupAssignmentKind.EmergencyGoalkeeper;
    public string? AlertKey => IsEmergencyGoalkeeper ? LineupAlerts.EmergencyGoalkeeperKey
        : IsAdapted ? LineupAlerts.AdaptedPositionKey : null;
    /// <summary>OvrPoints = SelectionRating x ovrWeight.</summary>
    public double OvrPoints { get; }
    public double FamiliarityPoints { get; }
    public double FitnessPoints { get; }
    public double MoralePoints { get; }
    public double LoadPoints { get; }
    public double TotalScore { get; }
}
