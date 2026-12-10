using System;
using System.Collections.Generic;
using System.Linq;
using BT.Core.Domain;
using PlayerAttribute = BT.Core.Domain.Attribute;

namespace BT.Core.Sim;

/// <summary>
/// Live on-pitch lineup of one team for engine V10_12 (GDD 6.7, 10.9, 25). It resolves the in-match consequences of
/// red cards and injuries (substitutions, emergency goalkeeper, playing with ten) without consuming randomness.
/// Slot <c>i</c> always keeps the position of the original starter <c>i</c> (Position is the occupied slot, E06-03),
/// so the lineup keeps exactly one goalkeeper and always matches its formation. A player who leaves without a
/// replacement stays in his slot as a departed placeholder: he never acts, saves or accrues minutes.
/// </summary>
internal sealed class MatchLineupState
{
    private readonly MatchTeamInput _original;
    private readonly MatchPlayerInput[] _slots;
    private readonly Position[] _slotPositions;
    private readonly int _goalkeeperSlot;
    private readonly HashSet<string> _departed = new(StringComparer.Ordinal);
    private readonly HashSet<string> _entered = new(StringComparer.Ordinal);
    private readonly IReadOnlyList<AutomaticSubstitutionRule> _rules;
    private readonly int _substitutionLimit;
    private readonly EmergencyGoalkeeperWeights _weights;
    private readonly int _familiarity;
    private int _changes;

    public MatchLineupState(MatchTeamInput original, IReadOnlyList<AutomaticSubstitutionRule> rules,
        int substitutionLimit, EmergencyGoalkeeperWeights weights, int familiarity)
    {
        _original = original ?? throw new ArgumentNullException(nameof(original));
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _weights = weights ?? throw new ArgumentNullException(nameof(weights));
        _substitutionLimit = substitutionLimit;
        _familiarity = familiarity;
        _slots = original.Starters.ToArray();
        _slotPositions = _slots.Select(player => player.Position).ToArray();
        _goalkeeperSlot = Array.IndexOf(_slotPositions, Position.Goalkeeper);
    }

    public string TeamId => _original.TeamId;

    /// <summary>The outfield player currently playing in goal, or null while a natural goalkeeper is there.</summary>
    public string? EmergencyKeeperId { get; private set; }

    /// <summary>Players on the pitch in slot order, including departed placeholders.</summary>
    public IReadOnlyList<MatchPlayerInput> Slots => _slots;

    public bool IsDeparted(string playerId) => _departed.Contains(playerId);

    /// <summary>Always-valid snapshot: current slots plus the original substitutes who have not entered.</summary>
    public MatchTeamInput ToTeamInput() => new(_original.TeamId, _slots, Bench(), _original.Tactics);

    /// <summary>Applies a rule substitution produced by the evaluator; returns the emergency goalkeeper event when one results.</summary>
    public IReadOnlyList<MatchEvent> ApplySubstitution(MatchEvent change)
    {
        var result = new List<MatchEvent>();
        var slot = SlotOf(change.PlayerId);
        var incoming = _original.Substitutes.FirstOrDefault(player => player.PlayerId == change.RelatedPlayerId &&
            !_entered.Contains(player.PlayerId));
        if (slot < 0 || incoming is null) return result;
        var outgoing = _slots[slot];
        _slots[slot] = Occupy(incoming, _slotPositions[slot]);
        _entered.Add(incoming.PlayerId);
        _changes++;
        if (slot != _goalkeeperSlot) return result;
        if (incoming.Position == Position.Goalkeeper) EmergencyKeeperId = null;
        else
        {
            EmergencyKeeperId = incoming.PlayerId;
            result.Add(EmergencyEvent(change.Minute, incoming, outgoing));
        }
        return result;
    }

    /// <summary>
    /// Resolves a red card or injury of one of this team's players. Returned events are in a fixed order:
    /// the substitution (without rule index) first, then the emergency goalkeeper event.
    /// </summary>
    public IReadOnlyList<MatchEvent> ResolveLoss(MatchEvent loss, Func<IReadOnlyList<FormationPoint>> formationPoints)
    {
        var result = new List<MatchEvent>();
        var playerId = loss.PlayerId;
        var slot = SlotOf(playerId);
        if (playerId is null || slot < 0 || _departed.Contains(playerId)) return result;
        var expelled = loss.Type == MatchEventType.RedCard;
        var minute = loss.Minute;

        if (slot != _goalkeeperSlot)
        {
            if (expelled) { _departed.Add(playerId); return result; }
            // Injured outfield player: a cover substitute if a change remains, otherwise the team plays a man short.
            var cover = _changes < _substitutionLimit ? CoverSubstitute(_slotPositions[slot]) : null;
            if (cover is null) { _departed.Add(playerId); return result; }
            result.Add(new MatchEvent(minute, MatchEventType.Substitution, TeamId, playerId, cover.PlayerId));
            _slots[slot] = Occupy(cover, _slotPositions[slot]);
            _entered.Add(cover.PlayerId);
            _changes++;
            return result;
        }

        var keeper = _slots[slot];
        var goalkeeperSubstitute = Bench().FirstOrDefault(player => player.Position == Position.Goalkeeper);
        var canChange = _changes < _substitutionLimit;
        if (expelled)
        {
            if (goalkeeperSubstitute is not null && canChange)
            {
                // Design: an outfielder makes way so the team keeps ten and the natural goalkeeper comes on.
                var leaving = MostAdvancedOutfielder(formationPoints());
                if (leaving >= 0)
                {
                    var outgoing = _slots[leaving];
                    result.Add(new MatchEvent(minute, MatchEventType.Substitution, TeamId, outgoing.PlayerId, goalkeeperSubstitute.PlayerId));
                    _slots[_goalkeeperSlot] = Occupy(goalkeeperSubstitute, Position.Goalkeeper);
                    _slots[leaving] = Occupy(keeper, _slotPositions[leaving]);
                    _departed.Add(keeper.PlayerId);
                    _entered.Add(goalkeeperSubstitute.PlayerId);
                    EmergencyKeeperId = null;
                    _changes++;
                    return result;
                }
            }
            MoveFromPitch(keeper, minute, FindDesignated(false).Id, result);
            return result;
        }

        // Injured goalkeeper.
        if (canChange)
        {
            if (goalkeeperSubstitute is not null)
            {
                result.Add(new MatchEvent(minute, MatchEventType.Substitution, TeamId, keeper.PlayerId, goalkeeperSubstitute.PlayerId));
                _slots[_goalkeeperSlot] = Occupy(goalkeeperSubstitute, Position.Goalkeeper);
                _entered.Add(goalkeeperSubstitute.PlayerId);
                EmergencyKeeperId = null;
                _changes++;
                return result;
            }
            var (designatedId, onBench) = FindDesignated(true);
            if (designatedId is not null && onBench)
            {
                var named = Bench().First(player => player.PlayerId == designatedId);
                result.Add(new MatchEvent(minute, MatchEventType.Substitution, TeamId, keeper.PlayerId, named.PlayerId));
                _slots[_goalkeeperSlot] = Occupy(named, Position.Goalkeeper);
                _entered.Add(named.PlayerId);
                EmergencyKeeperId = named.PlayerId;
                result.Add(EmergencyEvent(minute, named, keeper));
                _changes++;
                return result;
            }
            var pitchSlot = ChooseOnPitchEmergency(designatedId);
            var cover = pitchSlot >= 0 ? CoverSubstitute(_slotPositions[pitchSlot]) : null;
            if (pitchSlot >= 0 && cover is not null)
            {
                var emergency = _slots[pitchSlot];
                result.Add(new MatchEvent(minute, MatchEventType.Substitution, TeamId, keeper.PlayerId, cover.PlayerId));
                _slots[_goalkeeperSlot] = Occupy(emergency, Position.Goalkeeper);
                _slots[pitchSlot] = Occupy(cover, _slotPositions[pitchSlot]);
                _entered.Add(cover.PlayerId);
                EmergencyKeeperId = emergency.PlayerId;
                result.Add(EmergencyEvent(minute, emergency, keeper));
                _changes++;
                return result;
            }
        }
        // No changes left or no usable bench: an on-pitch player goes in goal and the team plays with ten.
        MoveFromPitch(keeper, minute, FindDesignated(false).Id, result);
        return result;
    }

    // An on-pitch outfield player takes goal; the lost keeper stays as a departed placeholder in his slot.
    private void MoveFromPitch(MatchPlayerInput keeper, int minute, string? designatedId, List<MatchEvent> result)
    {
        var pitchSlot = ChooseOnPitchEmergency(designatedId);
        _departed.Add(keeper.PlayerId);
        if (pitchSlot < 0) return;
        var emergency = _slots[pitchSlot];
        _slots[_goalkeeperSlot] = Occupy(emergency, Position.Goalkeeper);
        _slots[pitchSlot] = Occupy(keeper, _slotPositions[pitchSlot]);
        EmergencyKeeperId = emergency.PlayerId;
        result.Add(EmergencyEvent(minute, emergency, keeper));
    }

    // EmergencyGoalkeeperId of the first rule (by index) naming a usable player; the rule minute is ignored.
    private (string? Id, bool OnBench) FindDesignated(bool allowBench)
    {
        foreach (var rule in _rules)
        {
            var id = rule.EmergencyGoalkeeperId;
            if (id is null) continue;
            if (IsEligibleOnPitch(id)) return (id, false);
            if (allowBench && Bench().Any(player => player.PlayerId == id && player.Position != Position.Goalkeeper)) return (id, true);
        }
        return (null, false);
    }

    private bool IsEligibleOnPitch(string playerId)
    {
        var slot = SlotOf(playerId);
        return slot >= 0 && slot != _goalkeeperSlot && !_departed.Contains(playerId);
    }

    // Slot of the outfield player who takes goal: the designated one if on the pitch, else the best by the E06-05 formula.
    private int ChooseOnPitchEmergency(string? designatedId)
    {
        if (designatedId is not null && IsEligibleOnPitch(designatedId)) return SlotOf(designatedId);
        var best = -1;
        var bestRating = 0;
        for (var index = 0; index < _slots.Length; index++)
        {
            if (index == _goalkeeperSlot || _departed.Contains(_slots[index].PlayerId)) continue;
            var attributes = _slots[index].EffectiveAttributes;
            var rating = LineupSelector.EmergencyGoalkeeperRating(attributes[PlayerAttribute.Goalkeeping],
                attributes[PlayerAttribute.Positioning], _familiarity, _weights, out _);
            if (best < 0 || rating > bestRating ||
                rating == bestRating && string.CompareOrdinal(_slots[index].PlayerId, _slots[best].PlayerId) < 0)
            { best = index; bestRating = rating; }
        }
        return best;
    }

    // Most advanced (highest formation Y), then lowest fitness, then ordinal id among the non-departed outfielders.
    private int MostAdvancedOutfielder(IReadOnlyList<FormationPoint> points)
    {
        var best = -1;
        for (var index = 0; index < _slots.Length; index++)
        {
            if (index == _goalkeeperSlot || _departed.Contains(_slots[index].PlayerId)) continue;
            if (best < 0) { best = index; continue; }
            var comparison = points[index].Y.CompareTo(points[best].Y);
            if (comparison == 0) comparison = _slots[best].Fitness.CompareTo(_slots[index].Fitness);
            if (comparison == 0) comparison = string.CompareOrdinal(_slots[best].PlayerId, _slots[index].PlayerId);
            if (comparison > 0) best = index;
        }
        return best;
    }

    // Same position as the vacated slot first, otherwise the first outfield bench player in input order; never a goalkeeper.
    private MatchPlayerInput? CoverSubstitute(Position slotPosition)
    {
        var outfield = Bench().Where(player => player.Position != Position.Goalkeeper).ToArray();
        return outfield.FirstOrDefault(player => player.Position == slotPosition) ?? outfield.FirstOrDefault();
    }

    private MatchPlayerInput[] Bench() => _original.Substitutes.Where(player => !_entered.Contains(player.PlayerId)).ToArray();

    private int SlotOf(string? playerId) => playerId is null ? -1 : Array.FindIndex(_slots, player => player.PlayerId == playerId);

    private MatchEvent EmergencyEvent(int minute, MatchPlayerInput emergency, MatchPlayerInput replaced) =>
        new(minute, MatchEventType.EmergencyGoalkeeper, TeamId, emergency.PlayerId, replaced.PlayerId);

    // Re-snapshots a player with the position of the slot he occupies; all other values are copied.
    private static MatchPlayerInput Occupy(MatchPlayerInput player, Position position) =>
        player.Position == position ? player
            : new MatchPlayerInput(player.PlayerId, position, player.EffectiveAttributes, player.Fitness, player.Morale,
                player.ShirtNumber, player.IsExtraCommunity, player.IsInjured, player.IsSuspended);
}
