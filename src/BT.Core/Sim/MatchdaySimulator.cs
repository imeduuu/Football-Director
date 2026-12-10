using System;
using System.Collections.Generic;
using System.Linq;
using BT.Core;
using BT.Core.Domain;
using BT.Core.Rng;
using PlayerAttribute = BT.Core.Domain.Attribute;

namespace BT.Core.Sim;

/// <summary>Seeded interval simulator. Both public modes execute this same authoritative core.</summary>
public sealed class MatchdaySimulator : BT.Core.Competition.IMatchdaySimulator
{
    private readonly ParamsConfig _parameters;
    private readonly FormationCatalog _formations;

    public MatchdaySimulator(ParamsConfig parameters, FormationCatalog formations)
    {
        _parameters = parameters ?? throw new ArgumentNullException(nameof(parameters));
        _formations = formations ?? throw new ArgumentNullException(nameof(formations));
    }

    public MatchReport SimulateFull(MatchInput input) => SimulateCore(input, Array.Empty<MatchEvent>());

    public HeadlessMatchResult SimulateHeadless(MatchInput input) => SimulateCore(input, Array.Empty<MatchEvent>()).ToHeadlessResult();

    /// <summary>
    /// Test seam: injects red cards or injuries at fixed regular-time minutes (multiples of five, V10_12 only) so the
    /// in-match contingency rules (GDD 10.9) can be exercised deterministically. The engine itself never expels or
    /// injures goalkeepers. Scripted incidents consume no randomness.
    /// </summary>
    internal MatchReport SimulateFull(MatchInput input, IReadOnlyList<MatchEvent> scriptedIncidents)
    {
        if (input is null) throw new ArgumentNullException(nameof(input));
        if (scriptedIncidents is null) throw new ArgumentNullException(nameof(scriptedIncidents));
        if (input.EngineVersion < EngineVersion.V10_12)
            throw new ArgumentException("Scripted incidents require engine version V10_12 or later.", nameof(scriptedIncidents));
        foreach (var incident in scriptedIncidents)
        {
            if (incident is null || incident.Type is not (MatchEventType.RedCard or MatchEventType.Injury) ||
                incident.Minute is < 5 or > 90 || incident.Minute % 5 != 0 ||
                incident.TeamId != input.HomeTeam.TeamId && incident.TeamId != input.AwayTeam.TeamId)
                throw new ArgumentException("Scripted incidents must be red cards or injuries of a team in the match at a regular-time minute multiple of five.", nameof(scriptedIncidents));
        }
        return SimulateCore(input, scriptedIncidents);
    }

    /// <summary>Per-match state of engine V10_12 (live lineups and the cursor over already resolved incidents).</summary>
    private sealed class ContingencyContext
    {
        public ContingencyContext(MatchLineupState home, MatchLineupState away, IReadOnlyList<MatchEvent> script)
        { Home = home; Away = away; Script = script; }
        public MatchLineupState Home { get; }
        public MatchLineupState Away { get; }
        public IReadOnlyList<MatchEvent> Script { get; }
        public int Cursor { get; set; }
    }

    private MatchReport SimulateCore(MatchInput input, IReadOnlyList<MatchEvent> scriptedIncidents)
    {
        if (input is null) throw new ArgumentNullException(nameof(input));
        var rng = new Pcg32(input.Seed, (ulong)input.EngineVersion);
        var homePoints = GetPoints(input.HomeTeam);
        var awayPoints = GetPoints(input.AwayTeam);
        var homeMid = Strength(input.HomeTeam, homePoints, 35, 70);
        var awayMid = Strength(input.AwayTeam, awayPoints, 35, 70);
        var homePossession = SimulationFormulas.CalculatePossession(homeMid, input.HomeTeam.Tactics.Passing,
            awayMid, input.AwayTeam.Tactics.Passing, _parameters);
        var homeGrid = new int[9]; var awayGrid = new int[9];
        var shots = new int[2]; var onTarget = new int[2]; var xg = new double[2];
        var events = new List<MatchEvent>();
        var scorers = new List<MatchScorer>();
        var state = new MatchState(input.HomeTeam.TeamId, input.AwayTeam.TeamId, _parameters.MatchSimulation, input.IsKnockout);
        var appearances = new MatchAppearanceTracker(input);
        ContingencyContext? v12 = null;
        if (input.EngineVersion >= EngineVersion.V10_12)
        {
            var emergencyWeights = _parameters.LineupSelection.EmergencyGoalkeeper;
            var familiarity = _parameters.PositionalFamiliarity.Minimum;
            v12 = new ContingencyContext(
                new MatchLineupState(input.HomeTeam, input.HomeSubstitutionRules, input.SubstitutionLimit, emergencyWeights, familiarity),
                new MatchLineupState(input.AwayTeam, input.AwaySubstitutionRules, input.SubstitutionLimit, emergencyWeights, familiarity),
                scriptedIncidents);
        }

        for (var interval = 0; interval < 18; interval++)
        {
            state.AdvanceInterval();
            var minute = state.CurrentMinute;
            var homeActive = v12 is null ? CurrentTeam(input.HomeTeam, events) : v12.Home.ToTeamInput();
            var awayActive = v12 is null ? CurrentTeam(input.AwayTeam, events) : v12.Away.ToTeamInput();
            appearances.Advance(homeActive, awayActive, events, 5, v12 is null ? null : id => v12.Home.IsDeparted(id) || v12.Away.IsDeparted(id));
            ResolveAttack(input, 0, homeActive, awayActive, GetPoints(homeActive), GetPoints(awayActive), homeGrid, shots, onTarget, xg, scorers, events, state, minute, ref rng, v12?.Home, v12?.Away);
            ResolveAttack(input, 1, awayActive, homeActive, GetPoints(awayActive), GetPoints(homeActive), awayGrid, shots, onTarget, xg, scorers, events, state, minute, ref rng, v12?.Away, v12?.Home);
            if (v12 is not null) ResolveContingencies(v12, state, events, appearances, minute, true);
            ApplySubstitutions(input, state, events, appearances, minute, v12);
            if (interval == 8)
            {
                state.CompleteRegularPeriod();
                ResolveAddedTime(state, 0, input, homeGrid, awayGrid, shots, onTarget, xg, scorers, events, appearances, v12, ref rng);
                state.CompleteAddedTime(); state.StartSecondHalf();
            }
        }
        state.CompleteRegularPeriod();
        ResolveAddedTime(state, 1, input, homeGrid, awayGrid, shots, onTarget, xg, scorers, events, appearances, v12, ref rng);
        state.CompleteAddedTime();
        var regulationScore = state.Score;

        PenaltyShootoutState? shootout = null;
        if (input.IsKnockout && state.Score.HomeGoals == state.Score.AwayGoals)
        {
            state.StartExtraTime();
            for (var interval = 0; interval < 6; interval++)
            {
                if (state.Phase == MatchPhase.ExtraTimeHalfTime) state.StartExtraTimeSecondHalf();
                // Nominal 91-120 clock (GDD 10.3): never earlier than the last recorded event (regulation may end after 90'
                // with added time), and compressed into minute 120 at most.
                var eventMinute = state.CurrentMinute + 5;
                var recorded = state.Events;
                if (recorded.Count > 0 && recorded[recorded.Count - 1].Minute > eventMinute) eventMinute = recorded[recorded.Count - 1].Minute;
                if (eventMinute > 120) eventMinute = 120;
                var homeActive = v12 is null ? CurrentTeam(input.HomeTeam, events) : v12.Home.ToTeamInput();
                var awayActive = v12 is null ? CurrentTeam(input.AwayTeam, events) : v12.Away.ToTeamInput();
                appearances.Advance(homeActive, awayActive, events, 5, v12 is null ? null : id => v12.Home.IsDeparted(id) || v12.Away.IsDeparted(id));
                ResolveAttack(input, 0, homeActive, awayActive, GetPoints(homeActive), GetPoints(awayActive), homeGrid, shots, onTarget, xg, scorers, events, state, eventMinute, ref rng, v12?.Home, v12?.Away);
                ResolveAttack(input, 1, awayActive, homeActive, GetPoints(awayActive), GetPoints(homeActive), awayGrid, shots, onTarget, xg, scorers, events, state, eventMinute, ref rng, v12?.Away, v12?.Home);
                if (v12 is not null) ResolveContingencies(v12, state, events, appearances, eventMinute, false);
                ApplySubstitutions(input, state, events, appearances, eventMinute, v12);
                state.AdvanceExtraTimeInterval();
            }
            if (state.Score.HomeGoals == state.Score.AwayGoals)
                shootout = ResolveShootout(input, state, ref rng, events, v12);
        }

        var score = state.Score;
        var homeRatings = RateTeam(input.HomeTeam, scorers, events, score, true, appearances);
        var awayRatings = RateTeam(input.AwayTeam, scorers, events, score, false, appearances);
        var homeReport = CreateTeamReport(0, homePossession, shots, onTarget, xg, homeGrid, homeRatings, input.HomeTeam.TeamId, events);
        var awayReport = CreateTeamReport(1, 100.0 - homePossession, shots, onTarget, xg, awayGrid, awayRatings, input.AwayTeam.TeamId, events);
        events = events.OrderBy(matchEvent => matchEvent.Minute)
            .ThenBy(matchEvent => matchEvent.TeamId, StringComparer.Ordinal)
            .ThenBy(matchEvent => matchEvent.Type).ToList();
        scorers.Sort((left, right) => left.Minute != right.Minute
            ? left.Minute.CompareTo(right.Minute) : StringComparer.Ordinal.Compare(left.PlayerId, right.PlayerId));
        return new MatchReport(score, scorers, events, homeReport, awayReport, appearances.DurationMinutes, shootout,
            input.Seed, input.EngineVersion, regulationScore, _parameters.MatchSimulation.FitnessIntensity);
    }

    private void ResolveAddedTime(MatchState state, int half, MatchInput input,
        int[] homeGrid, int[] awayGrid, int[] shots, int[] onTarget, double[] xg,
        List<MatchScorer> scorers, List<MatchEvent> events, MatchAppearanceTracker appearances,
        ContingencyContext? v12, ref Pcg32 rng)
    {
        var added = half == 0 ? state.FirstHalfAddedTime : state.SecondHalfAddedTime;
        var initialMinute = state.CurrentMinute;
        while (state.CurrentMinute < initialMinute + added)
        {
            state.AdvanceAddedTimeMinute();
            var homeActive = v12 is null ? CurrentTeam(input.HomeTeam, events) : v12.Home.ToTeamInput();
            var awayActive = v12 is null ? CurrentTeam(input.AwayTeam, events) : v12.Away.ToTeamInput();
            appearances.Advance(homeActive, awayActive, events, 1, v12 is null ? null : id => v12.Home.IsDeparted(id) || v12.Away.IsDeparted(id));
            ResolveAttack(input, 0, homeActive, awayActive, GetPoints(homeActive), GetPoints(awayActive), homeGrid, shots, onTarget, xg, scorers, events, state, state.CurrentMinute, ref rng, v12?.Home, v12?.Away);
            ResolveAttack(input, 1, awayActive, homeActive, GetPoints(awayActive), GetPoints(homeActive), awayGrid, shots, onTarget, xg, scorers, events, state, state.CurrentMinute, ref rng, v12?.Away, v12?.Home);
            if (v12 is not null) ResolveContingencies(v12, state, events, appearances, state.CurrentMinute, false);
            ApplySubstitutions(input, state, events, appearances, state.CurrentMinute, v12);
            added = half == 0 ? state.FirstHalfAddedTime : state.SecondHalfAddedTime;
        }
    }

    private void ApplySubstitutions(MatchInput input, MatchState state, List<MatchEvent> events,
        MatchAppearanceTracker appearances, int minute, ContingencyContext? v12)
    {
        foreach (var (team, rules) in new[]
        {
            (input.HomeTeam, input.HomeSubstitutionRules),
            (input.AwayTeam, input.AwaySubstitutionRules)
        })
        {
            if (rules.Count == 0) continue;
            // V10_12 evaluates the rules against the live lineup so they see reactive changes and emergency goalkeepers.
            var lineup = v12 is null ? null : team.TeamId == input.HomeTeam.TeamId ? v12.Home : v12.Away;
            var changes = AutomaticSubstitutionEvaluator.Evaluate(lineup is null ? team : lineup.ToTeamInput(), rules, events, minute,
                input.SubstitutionMode, input.SubstitutionLimit);
            var applied = new List<MatchEvent>();
            foreach (var change in changes)
            {
                state.RecordEvent(change);
                events.Add(change);
                applied.Add(change);
                if (lineup is null || change.Type != MatchEventType.Substitution) continue;
                foreach (var emergency in lineup.ApplySubstitution(change))
                {
                    state.RecordEvent(emergency);
                    events.Add(emergency);
                    applied.Add(emergency);
                }
            }
            appearances.RegisterSubstitutions(lineup is null ? changes : applied);
        }
    }

    // V10_12 (GDD 6.7, 10.9): reactive handling of the red cards and injuries produced since the last call.
    private void ResolveContingencies(ContingencyContext v12, MatchState state, List<MatchEvent> events,
        MatchAppearanceTracker appearances, int minute, bool injectScript)
    {
        if (injectScript)
            foreach (var incident in v12.Script)
                if (incident.Minute == minute)
                {
                    state.RecordEvent(incident);
                    events.Add(incident);
                }
        for (; v12.Cursor < events.Count; v12.Cursor++)
        {
            var incident = events[v12.Cursor];
            if (incident.Type is not (MatchEventType.RedCard or MatchEventType.Injury)) continue;
            var lineup = incident.TeamId == v12.Home.TeamId ? v12.Home : v12.Away;
            var produced = lineup.ResolveLoss(incident, () => GetPoints(lineup.ToTeamInput()));
            foreach (var matchEvent in produced)
            {
                state.RecordEvent(matchEvent);
                events.Add(matchEvent);
            }
            appearances.RegisterSubstitutions(produced);
        }
    }

    private static MatchTeamInput CurrentTeam(MatchTeamInput original, IReadOnlyList<MatchEvent> events)
    {
        var active = original.Starters.ToList();
        foreach (var change in events.Where(e => e.TeamId == original.TeamId && e.Type == MatchEventType.Substitution))
        {
            var outgoingIndex = active.FindIndex(player => player.PlayerId == change.PlayerId);
            var incoming = original.Substitutes.FirstOrDefault(player => player.PlayerId == change.RelatedPlayerId);
            if (outgoingIndex < 0 || incoming is null) continue;
            active[outgoingIndex] = incoming;
        }
        var activeIds = new HashSet<string>(active.Select(player => player.PlayerId), StringComparer.Ordinal);
        var bench = original.Starters.Concat(original.Substitutes).Where(player => !activeIds.Contains(player.PlayerId)).ToArray();
        return new MatchTeamInput(original.TeamId, active, bench, original.Tactics);
    }

    private void ResolveAttack(MatchInput input, int side, MatchTeamInput attack, MatchTeamInput defend,
        IReadOnlyList<FormationPoint> attackPoints, IReadOnlyList<FormationPoint> defendPoints,
        int[] zoneMap, int[] shots, int[] onTarget, double[] xg, List<MatchScorer> scorers,
        List<MatchEvent> events, MatchState state, int minute, ref Pcg32 rng,
        MatchLineupState? attackLineup = null, MatchLineupState? defendLineup = null)
    {
        var engineVersion = input.EngineVersion;
        var isNeutralVenue = input.IsNeutralVenue;
        var attackerIndex = ChooseOutfieldIndex(attack, state, attackLineup, ref rng);
        var defenderIndex = ChooseOutfieldIndex(defend, state, defendLineup, ref rng);
        var attacker = attack.Starters[attackerIndex];
        var defender = defend.Starters[defenderIndex];
        var point = attackPoints[attackerIndex];
        var zone = Zone(point);
        zoneMap[(int)zone]++;
        RecordStat(state, events, new MatchEvent(minute, MatchEventType.PassAttempt, attack.TeamId, attacker.PlayerId));
        if (rng.NextDouble() < attacker.EffectiveAttributes[PlayerAttribute.Passing] / 100.0)
            RecordStat(state, events, new MatchEvent(minute, MatchEventType.PassCompleted, attack.TeamId, attacker.PlayerId));
        // Slice incident inputs: strictness 50 and the contact roll in [0,100) are fixed rules (GDD 10.5).
        var contact = rng.NextInt(0, 100);
        var incidents = SliceIncidentResolver.Resolve(minute, attack, defend, zone, attackerIndex, defenderIndex,
            50, contact, _parameters.Injuries, ref rng);
        foreach (var incident in incidents)
        {
            state.RecordEvent(incident);
            events.Add(incident);
        }
        var atk = (attacker.EffectiveAttributes[PlayerAttribute.Vision] + attacker.EffectiveAttributes[PlayerAttribute.Dribbling] +
                   attacker.EffectiveAttributes[PlayerAttribute.Pace] + attacker.EffectiveAttributes[PlayerAttribute.Finishing]) / 4.0;
        var def = (defender.EffectiveAttributes[PlayerAttribute.Marking] + defender.EffectiveAttributes[PlayerAttribute.Tackling] +
                   defender.EffectiveAttributes[PlayerAttribute.Positioning] + defender.EffectiveAttributes[PlayerAttribute.Strength]) / 4.0;
        var shotCreation = _parameters.MatchSimulation.ShotCreation;
        var pressure = shotCreation.PressingFactors[defend.Tactics.Pressing];
        var defensiveStrength = def * pressure;
        var progression = atk / (defensiveStrength < 1.0 ? 1.0 : defensiveStrength);
        progression *= shotCreation.MentalityFactors[attack.Tactics.Mentality];
        progression /= shotCreation.DefensiveLineFactors[defend.Tactics.DefensiveLine];
        // V10_11 (GDD 10.5/10.2): venue factor and smooth odds model; earlier versions keep the V14-R threshold.
        bool createsShot;
        if (engineVersion >= EngineVersion.V10_11)
        {
            var venue = isNeutralVenue ? 1.0 : shotCreation.VenueProgressionFactor;
            var venueProgression = side == 0 ? progression * venue : progression / venue;
            createsShot = rng.NextDouble() < SimulationFormulas.CalculateShotProbability(venueProgression,
                shotCreation.BaseShotProbability, shotCreation.ProgressionExponent, shotCreation.ProgressionLogCap);
        }
        else
        {
            createsShot = SimulationFormulas.ProgressionCreatesShot(progression, shotCreation.LegacyThreshold,
                shotCreation.LegacyThresholdVariability, ref rng);
        }
        if (!createsShot)
        {
            var defensiveAction = rng.NextInt(0, 2) == 0 ? MatchEventType.TackleWon : MatchEventType.InterceptionWon;
            RecordStat(state, events, new MatchEvent(minute, defensiveAction, defend.TeamId, defender.PlayerId));
            return;
        }

        shots[side]++;
        var shotEvent = new MatchEvent(minute, MatchEventType.Shot, attack.TeamId, attacker.PlayerId);
        state.RecordEvent(shotEvent); events.Add(shotEvent);
        var resolution = _parameters.MatchSimulation.ShotResolution;
        var rawDistance = resolution.DistanceBaseMetres - point.Y * resolution.DistancePerPitchUnit + rng.NextDouble() * resolution.DistanceRandomRangeMetres;
        var distance = rawDistance < resolution.DistanceMinimumMetres ? resolution.DistanceMinimumMetres : rawDistance;
        var angle = rng.NextDouble() * resolution.AngleRandomRangeDegrees;
        var assistType = rng.NextInt(0, 4) switch { 0 => ShotAssistType.ThroughBall, 1 => ShotAssistType.Cross, 2 => ShotAssistType.Cutback, _ => ShotAssistType.None };
        var quality = SimulationFormulas.CalculateExpectedGoals(new ShotOpportunity(distance, angle, assistType, pressure - shotCreation.PressingFactors[PressingStyle.LowBlock], ShotSituation.OpenPlay), _parameters);
        xg[side] += quality;
        if (quality >= resolution.ClearChanceThreshold) RecordStat(state, events, new MatchEvent(minute, MatchEventType.ClearChance, attack.TeamId, attacker.PlayerId));
        var keeper = defend.Starters.First(player => player.Position == Position.Goalkeeper);
        var keeperGoalkeeping = keeper.EffectiveAttributes[PlayerAttribute.Goalkeeping];
        var keeperAgility = keeper.EffectiveAttributes[PlayerAttribute.Agility];
        if (defendLineup is not null && defendLineup.EmergencyKeeperId == keeper.PlayerId)
        {
            keeperGoalkeeping = PenalizeEmergencyAttribute(keeperGoalkeeping, _parameters.MatchSimulation.EmergencyGoalkeeperSaveFactor);
            keeperAgility = PenalizeEmergencyAttribute(keeperAgility, _parameters.MatchSimulation.EmergencyGoalkeeperSaveFactor);
        }
        var probability = SimulationFormulas.CalculateGoalProbability(quality,
            attacker.EffectiveAttributes[PlayerAttribute.Finishing], attacker.EffectiveAttributes[PlayerAttribute.Composure],
            keeperGoalkeeping, keeperAgility, _parameters);
        var scored = rng.NextDouble() < probability;
        // Goals are always on target; missed shots use a bounded target estimate based on shot quality and finishing.
        var onTargetShot = scored || rng.NextDouble() < ShotOnTargetProbability(resolution, quality, attacker.EffectiveAttributes[PlayerAttribute.Finishing]);
        if (onTargetShot)
        {
            onTarget[side]++;
            var targetEvent = new MatchEvent(minute, MatchEventType.ShotOnTarget, attack.TeamId, attacker.PlayerId);
            state.RecordEvent(targetEvent); events.Add(targetEvent);
        }
        if (!scored && onTargetShot)
            RecordStat(state, events, new MatchEvent(minute, MatchEventType.Save, defend.TeamId, keeper.PlayerId));
        if (!scored) return;
        var ownGoal = rng.NextDouble() < resolution.OwnGoalProbability;
        var scorerTeam = attack.TeamId;
        var goalEvent = new MatchEvent(minute, ownGoal ? MatchEventType.OwnGoal : MatchEventType.Goal,
            ownGoal ? defend.TeamId : attack.TeamId, ownGoal ? defender.PlayerId : attacker.PlayerId);
        state.RecordEvent(goalEvent); events.Add(goalEvent);
        string? assist = null;
        if (!ownGoal)
        {
            assist = attack.Starters[ChooseOutfieldIndex(attack, state, attackLineup, ref rng)].PlayerId;
            if (assist == attacker.PlayerId) assist = null;
        }
        scorers.Add(new MatchScorer(scorerTeam, ownGoal ? defender.PlayerId : attacker.PlayerId, minute, ownGoal, assist));

    }

    private static double ShotOnTargetProbability(ShotResolutionParams resolution, double quality, int finishing)
    {
        var probability = resolution.OnTargetBase + quality * resolution.OnTargetXgWeight + finishing * resolution.OnTargetFinishingWeight;
        return probability < resolution.OnTargetMinimum ? resolution.OnTargetMinimum
            : probability > resolution.OnTargetMaximum ? resolution.OnTargetMaximum : probability;
    }

    private static void RecordStat(MatchState state, List<MatchEvent> events, MatchEvent matchEvent)
    {
        state.RecordEvent(matchEvent);
        events.Add(matchEvent);
    }

    private static MatchTeamReport CreateTeamReport(int side, double possession, int[] shots, int[] onTarget,
        double[] xg, int[] grid, IReadOnlyList<MatchPlayerRating> ratings, string teamId, IReadOnlyList<MatchEvent> events)
    {
        int Count(MatchEventType type) => events.Count(e => e.TeamId == teamId && e.Type == type);
        return new MatchTeamReport(possession, shots[side], onTarget[side], xg[side], new MatchZoneMap(grid), ratings,
            Count(MatchEventType.ClearChance), Count(MatchEventType.PassCompleted), Count(MatchEventType.PassAttempt),
            Count(MatchEventType.DefensiveActionWon) + Count(MatchEventType.TackleWon) + Count(MatchEventType.InterceptionWon),
            Count(MatchEventType.Foul), Count(MatchEventType.Corner), Count(MatchEventType.TackleWon), Count(MatchEventType.InterceptionWon),
            teamId);
    }

    private IReadOnlyList<FormationPoint> GetPoints(MatchTeamInput team)
    {
        var formation = _formations[team.Tactics.FormationId];
        var byPosition = formation.Points.GroupBy(point => point.Position).ToDictionary(group => group.Key, group => group.ToArray());
        var selectedCounts = team.Starters.GroupBy(player => player.Position)
            .ToDictionary(group => group.Key, group => group.Count());
        if (byPosition.Any(pair => !selectedCounts.TryGetValue(pair.Key, out var count) || count != pair.Value.Length) ||
            selectedCounts.Any(pair => !byPosition.TryGetValue(pair.Key, out var points) || points.Length != pair.Value))
            throw new InvalidOperationException($"The starting lineup does not match formation '{formation.Id}'.");
        var offsets = new Dictionary<Position, int>();
        var result = new List<FormationPoint>(11);
        foreach (var player in team.Starters)
        {
            var candidates = byPosition[player.Position];
            offsets.TryGetValue(player.Position, out var offset);
            var point = candidates[offset];
            var widthFactor = _parameters.MatchSimulation.WidthFactors[team.Tactics.Width];
            var adjustedX = 50 + (point.X - 50) * widthFactor;
            if (adjustedX < 0) adjustedX = 0;
            if (adjustedX > 100) adjustedX = 100;
            result.Add(new FormationPoint(point.Position, (int)adjustedX, point.Y));
            offsets[player.Position] = offset + 1;
        }
        return result;
    }

    private static double Strength(MatchTeamInput team, IReadOnlyList<FormationPoint> points, int minY, int maxY)
    {
        var values = team.Starters.Select((player, index) => (player, point: points[index]))
            .Where(item => item.point.Y >= minY && item.point.Y < maxY)
            .Select(item => (item.player.EffectiveAttributes[PlayerAttribute.Passing] + item.player.EffectiveAttributes[PlayerAttribute.Vision] + item.player.EffectiveAttributes[PlayerAttribute.Positioning]) / 3.0)
            .ToArray();
        return values.Length == 0 ? team.Starters.Where(player => player.Position != Position.Goalkeeper)
            .Average(player => player.EffectiveAttributes[PlayerAttribute.Passing]) : values.Average();
    }

    private static MatchZone Zone(FormationPoint point)
    {
        var row = point.Y < 35 ? 0 : point.Y < 70 ? 1 : 2;
        var col = point.X < 33 ? 0 : point.X < 67 ? 1 : 2;
        return (MatchZone)(row * 3 + col);
    }

    private PenaltyShootoutState ResolveShootout(MatchInput input, MatchState match,
        ref Pcg32 rng, List<MatchEvent> events, ContingencyContext? v12)
    {
        match.StartPenaltyShootout();
        var tally = new PenaltyShootoutState();
        // V10_12 uses the final on-pitch lineup (goalkeeper slot and takers); earlier versions use the original starters.
        var keeperHome = (v12 is null ? input.HomeTeam.Starters : v12.Home.Slots).First(player => player.Position == Position.Goalkeeper);
        var keeperAway = (v12 is null ? input.AwayTeam.Starters : v12.Away.Slots).First(player => player.Position == Position.Goalkeeper);
        var attempts = 0;
        while (!tally.IsComplete)
        {
            if (++attempts > 10000) throw new InvalidOperationException("Penalty shootout exceeded its deterministic safety bound.");
            var homeKick = tally.HomeKicks == tally.AwayKicks;
            var team = homeKick ? input.HomeTeam : input.AwayTeam;
            var kickIndex = homeKick ? tally.HomeKicks : tally.AwayKicks;
            var expelled = events.Where(matchEvent => matchEvent.TeamId == team.TeamId && matchEvent.Type == MatchEventType.RedCard)
                .Select(matchEvent => matchEvent.PlayerId).ToHashSet(StringComparer.Ordinal);
            var takerLineup = v12 is null ? null : homeKick ? v12.Home : v12.Away;
            var outfield = (takerLineup is null ? team.Starters : takerLineup.Slots)
                .Where(player => player.Position != Position.Goalkeeper && !expelled.Contains(player.PlayerId) &&
                    (takerLineup is null || !takerLineup.IsDeparted(player.PlayerId))).ToArray();
            if (outfield.Length == 0) throw new InvalidOperationException("A team without an eligible penalty taker cannot take part in a shootout.");
            var shooter = outfield[kickIndex % outfield.Length];
            var defendingKeeper = homeKick ? keeperAway : keeperHome;
            var keeperGoalkeeping = defendingKeeper.EffectiveAttributes[PlayerAttribute.Goalkeeping];
            var keeperAgility = defendingKeeper.EffectiveAttributes[PlayerAttribute.Agility];
            var keeperLineup = v12 is null ? null : homeKick ? v12.Away : v12.Home;
            if (keeperLineup is not null && keeperLineup.EmergencyKeeperId == defendingKeeper.PlayerId)
            {
                keeperGoalkeeping = PenalizeEmergencyAttribute(keeperGoalkeeping, _parameters.MatchSimulation.EmergencyGoalkeeperSaveFactor);
                keeperAgility = PenalizeEmergencyAttribute(keeperAgility, _parameters.MatchSimulation.EmergencyGoalkeeperSaveFactor);
            }
            var scored = rng.NextDouble() < PenaltyProbability(shooter, keeperGoalkeeping, keeperAgility);
            tally.RecordKick(team.TeamId, scored, input.HomeTeam.TeamId, input.AwayTeam.TeamId);
            if (!scored) events.Add(new MatchEvent(120, MatchEventType.PenaltyMiss, team.TeamId, shooter.PlayerId));
        }
        match.CompletePenaltyShootout();
        return tally;
    }

    private double PenaltyProbability(MatchPlayerInput shooter, int goalkeeping, int agility)
    {
        // Penalty spot is 11 m from goal (Laws of the Game), at angle 0.
        var xg = SimulationFormulas.CalculateExpectedGoals(new ShotOpportunity(11, 0,
            ShotAssistType.None, 0, ShotSituation.Penalty), _parameters);
        return SimulationFormulas.CalculateGoalProbability(xg,
            shooter.EffectiveAttributes[PlayerAttribute.Finishing], shooter.EffectiveAttributes[PlayerAttribute.Composure],
            goalkeeping, agility, _parameters);
    }

    /// <summary>Emergency goalkeeper penalty (GDD 10.9): attribute x save factor, rounded half up, never below 1.</summary>
    internal static int PenalizeEmergencyAttribute(int value, double factor)
    {
        var penalized = (int)(value * factor + 0.5);
        return penalized < 1 ? 1 : penalized;
    }

    private static int ChooseOutfieldIndex(MatchTeamInput team, MatchState state, MatchLineupState? lineup, ref Pcg32 rng)
    {
        var expelled = state.Events.Where(matchEvent => matchEvent.TeamId == team.TeamId &&
                matchEvent.Type == MatchEventType.RedCard).Select(matchEvent => matchEvent.PlayerId)
            .ToHashSet(StringComparer.Ordinal);
        var indices = team.Starters.Select((player, index) => (player, index))
            .Where(item => item.player.Position != Position.Goalkeeper && !expelled.Contains(item.player.PlayerId) &&
                (lineup is null || !lineup.IsDeparted(item.player.PlayerId)))
            .Select(item => item.index).ToArray();
        if (indices.Length == 0) throw new InvalidOperationException("A team without an eligible outfield player cannot continue the match.");
        return indices[rng.NextInt(0, indices.Length)];
    }

    internal IReadOnlyList<MatchPlayerRating> RateTeam(MatchTeamInput team, IReadOnlyList<MatchScorer> goals,
        IReadOnlyList<MatchEvent> events, MatchScore score, bool home, MatchAppearanceTracker appearances)
    {
        var difference = home ? score.HomeGoals - score.AwayGoals : score.AwayGoals - score.HomeGoals;
        var result = difference > 0 ? 1 : difference < 0 ? -1 : 0;
        var players = team.Starters.Concat(team.Substitutes).ToDictionary(player => player.PlayerId, StringComparer.Ordinal);
        var resultRatings = new List<MatchPlayerRating>();
        foreach (var playerId in appearances.Appeared.Where(players.ContainsKey))
        {
            var player = players[playerId];
            var minutes = appearances.Minutes[playerId];
            var playerGoals = goals.Count(goal => !goal.IsOwnGoal && goal.TeamId == team.TeamId && goal.PlayerId == playerId);
            var assists = goals.Count(goal => goal.TeamId == team.TeamId && goal.AssisterId == playerId);
            var cardsYellow = events.Count(e => e.TeamId == team.TeamId && e.PlayerId == playerId && e.Type == MatchEventType.YellowCard);
            var cardsRed = events.Count(e => e.TeamId == team.TeamId && e.PlayerId == playerId && e.Type == MatchEventType.RedCard);
            var ownShots = events.Count(e => e.TeamId == team.TeamId && e.PlayerId == playerId && e.Type == MatchEventType.Shot);
            var ownOnTarget = events.Count(e => e.TeamId == team.TeamId && e.PlayerId == playerId && e.Type == MatchEventType.ShotOnTarget);
            var passesAttempted = events.Count(e => e.TeamId == team.TeamId && e.PlayerId == playerId && e.Type == MatchEventType.PassAttempt);
            var passesCompleted = events.Count(e => e.TeamId == team.TeamId && e.PlayerId == playerId && e.Type == MatchEventType.PassCompleted);
            var tackles = events.Count(e => e.TeamId == team.TeamId && e.PlayerId == playerId && e.Type == MatchEventType.TackleWon);
            var interceptions = events.Count(e => e.TeamId == team.TeamId && e.PlayerId == playerId && e.Type == MatchEventType.InterceptionWon);
            var defensiveActions = events.Count(e => e.TeamId == team.TeamId && e.PlayerId == playerId && e.Type == MatchEventType.DefensiveActionWon) + tackles + interceptions;
            var saves = events.Count(e => e.TeamId == team.TeamId && e.PlayerId == playerId && e.Type == MatchEventType.Save);
            var passAccuracy = passesAttempted == 0 ? _parameters.PlayerRating.PassAccuracyTarget : (double)passesCompleted / passesAttempted;
            var rating = SimulationFormulas.CalculatePlayerRating(minutes, playerGoals, assists, ownOnTarget, passAccuracy, defensiveActions, saves,
                home ? score.AwayGoals == 0 : score.HomeGoals == 0, home ? score.AwayGoals : score.HomeGoals,
                0, 0, cardsYellow, cardsRed, 0, 0, result, player.Position, _parameters.PlayerRating);
            resultRatings.Add(new MatchPlayerRating(playerId, rating, minutes, appearances.Starters.Contains(playerId),
                playerGoals, assists, ownShots, ownOnTarget, passesCompleted, passesAttempted,
                defensiveActions, saves,
                cardsYellow, cardsRed,
                events.Count(e => e.TeamId == team.TeamId && e.PlayerId == playerId && e.Type == MatchEventType.ClearChance),
                events.Count(e => e.TeamId == team.TeamId && e.PlayerId == playerId && e.Type == MatchEventType.Foul),
                tackles, interceptions));
        }
        return resultRatings;
    }
}
