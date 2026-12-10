using System;
using System.Collections.Generic;
using System.Linq;
using BT.Core.Domain;

namespace BT.Core.Sim;

/// <summary>
/// Deterministic section 21 tactical choices for one manager profile. The score is evaluated only at the two
/// configured minutes (60 and 75 by default), not continuously. Reasons are localization keys with variables.
/// </summary>
public sealed class TacticalDecisionPlanner
{
    /// <summary>Selected formation has the strictly highest suitability. Variables: formation, suitability.</summary>
    public const string FormationBestSuitabilityKey = "tactics.ai.formation.best_suitability";
    /// <summary>Suitability tie broken by manager preference. Variables: formation, suitability.</summary>
    public const string FormationTieManagerPreferenceKey = "tactics.ai.formation.tie_manager_preference";
    /// <summary>Suitability tie broken by ordinal formation id. Variables: formation, suitability.</summary>
    public const string FormationTieFormationCodeKey = "tactics.ai.formation.tie_formation_code";
    /// <summary>Losing reaction. Variables: minute, aggression.</summary>
    public const string ReactionLosingKey = "tactics.ai.reaction.losing";
    /// <summary>Winning reaction. Variables: minute, aggression.</summary>
    public const string ReactionWinningKey = "tactics.ai.reaction.winning";
    /// <summary>Initial tactics of a home team. Variables: aggression, directness, ovrDifference.</summary>
    public const string InitialTacticsHomeKey = "tactics.ai.initial.home";
    /// <summary>Initial tactics of an away team. Variables: aggression, directness, ovrDifference.</summary>
    public const string InitialTacticsAwayKey = "tactics.ai.initial.away";

    private readonly TacticalAiParams _parameters;

    public TacticalDecisionPlanner(TacticalAiParams parameters) =>
        _parameters = parameters ?? throw new ArgumentNullException(nameof(parameters));

    public FormationDecision ChooseFormation(IReadOnlyList<FormationDefinition> unlockedFormations,
        IReadOnlyDictionary<string, double> squadSuitability, IReadOnlyList<string> managerPreferences)
    {
        if (unlockedFormations is null) throw new ArgumentNullException(nameof(unlockedFormations));
        if (squadSuitability is null) throw new ArgumentNullException(nameof(squadSuitability));
        if (managerPreferences is null) throw new ArgumentNullException(nameof(managerPreferences));
        if (unlockedFormations.Count == 0 || unlockedFormations.Any(f => f is null))
            throw new ArgumentException("At least one unlocked formation is required.", nameof(unlockedFormations));
        if (unlockedFormations.Select(f => f.Id).Distinct(StringComparer.Ordinal).Count() != unlockedFormations.Count)
            throw new ArgumentException("Unlocked formation ids must be unique.", nameof(unlockedFormations));

        var preferenceRank = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < managerPreferences.Count; index++)
        {
            var id = managerPreferences[index];
            if (id is null) throw new ArgumentException("Manager preferences cannot contain null ids.", nameof(managerPreferences));
            if (preferenceRank.ContainsKey(id))
                throw new ArgumentException($"Manager preference '{id}' is repeated.", nameof(managerPreferences));
            preferenceRank.Add(id, index);
        }

        double Suitability(FormationDefinition f) =>
            squadSuitability.TryGetValue(f.Id, out var score) ? score : _parameters.DefaultFormationSuitability;
        int Rank(FormationDefinition f) => preferenceRank.TryGetValue(f.Id, out var rank) ? rank : int.MaxValue;

        var selected = unlockedFormations
            .OrderByDescending(Suitability)
            .ThenBy(Rank)
            .ThenBy(f => f.Id, StringComparer.Ordinal).First();
        var suitability = Suitability(selected);
        var tiedRivals = unlockedFormations.Where(f => !ReferenceEquals(f, selected) && Suitability(f) == suitability).ToArray();
        var key = tiedRivals.Length == 0 ? FormationBestSuitabilityKey
            : tiedRivals.All(f => Rank(selected) < Rank(f)) ? FormationTieManagerPreferenceKey
            : FormationTieFormationCodeKey;
        return new FormationDecision(selected.Id, new MatchExplanatoryFactor(key,
            new Dictionary<string, object?> { ["formation"] = selected.Id, ["suitability"] = suitability }));
    }

    /// <summary>
    /// Chooses the starting tactics of a manager profile (GDD 21, "Initial tactics"). Pure and deterministic: no randomness.
    /// </summary>
    /// <param name="formationId">Already chosen formation id; validated by <see cref="MatchTactics"/>.</param>
    /// <param name="managerAggression">Manager aggression in [0,100].</param>
    /// <param name="managerDirectness">Manager directness in [0,100].</param>
    /// <param name="isHomeTeam">Whether the team plays at home.</param>
    /// <param name="ovrDifference">
    /// Supplied by the caller; the standard is the mean in-role OVR of the probable XI chosen by LineupSelector,
    /// own team minus rival. Must be finite.
    /// </param>
    /// <remarks>
    /// The initial mentality is never VeryDefensive or Overload. The defensive line is derived from the pressing
    /// (LowBlock: Deep; Medium and High: Normal; Gegenpressing: High), which structurally prevents tension I1
    /// (Gegenpressing with Deep line) and I2 (High line with LowBlock).
    /// </remarks>
    public InitialTacticsDecision ChooseInitialTactics(string formationId, int managerAggression, int managerDirectness,
        bool isHomeTeam, double ovrDifference)
    {
        if (managerAggression is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(managerAggression));
        if (managerDirectness is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(managerDirectness));
        if (!double.IsFinite(ovrDifference)) throw new ArgumentOutOfRangeException(nameof(ovrDifference));
        var p = _parameters.InitialTactics;
        var attackingIndex = managerAggression + (isHomeTeam ? p.HomeIndexBonus : p.AwayIndexBonus) +
            Clamp(p.IndexPerOvrPoint * ovrDifference, -p.IndexOvrTermCap, p.IndexOvrTermCap);
        var directnessIndex = managerDirectness -
            Clamp(p.DirectnessPerOvrPoint * ovrDifference, -p.DirectnessOvrTermCap, p.DirectnessOvrTermCap);

        var mentality = attackingIndex < p.MentalityDefensiveBelow ? TacticalMentality.Defensive
            : attackingIndex >= p.MentalityAttackingFrom ? TacticalMentality.Attacking
            : TacticalMentality.Balanced;
        var pressing = attackingIndex < p.PressingMediumFrom ? PressingStyle.LowBlock
            : attackingIndex < p.PressingHighFrom ? PressingStyle.Medium
            : attackingIndex < p.PressingGegenpressingFrom ? PressingStyle.High
            : PressingStyle.Gegenpressing;
        var line = pressing switch
        {
            PressingStyle.LowBlock => DefensiveLine.Deep,
            PressingStyle.Gegenpressing => DefensiveLine.High,
            _ => DefensiveLine.Normal
        };
        var passing = directnessIndex < p.PassingShortFrom ? PassingStyle.VeryShort
            : directnessIndex < p.PassingMixedFrom ? PassingStyle.Short
            : directnessIndex < p.PassingDirectFrom ? PassingStyle.Mixed
            : directnessIndex < p.PassingLongFrom ? PassingStyle.Direct
            : PassingStyle.Long;
        var width = ovrDifference >= p.WidthWideFromOvrDifference ? TeamWidth.Wide
            : ovrDifference <= p.WidthNarrowAtOrBelowOvrDifference ? TeamWidth.Narrow
            : TeamWidth.Normal;

        var tactics = new MatchTactics(formationId, mentality, passing, pressing, line, width);
        return new InitialTacticsDecision(tactics, new MatchExplanatoryFactor(
            isHomeTeam ? InitialTacticsHomeKey : InitialTacticsAwayKey,
            new Dictionary<string, object?>
            {
                ["aggression"] = managerAggression,
                ["directness"] = managerDirectness,
                ["ovrDifference"] = ovrDifference
            }));
    }

    public IReadOnlyList<TacticalChange> PlanReactions(MatchTactics initial, int managerAggression,
        MatchScore scoreAt60, MatchScore scoreAt75, bool isHomeTeam)
    {
        if (initial is null) throw new ArgumentNullException(nameof(initial));
        if (managerAggression is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(managerAggression));
        if (scoreAt60 is null) throw new ArgumentNullException(nameof(scoreAt60));
        if (scoreAt75 is null) throw new ArgumentNullException(nameof(scoreAt75));
        var p = _parameters;
        var changes = new List<TacticalChange>(2);
        var tactics = initial;
        foreach (var checkpoint in new[]
                 {
                     (Minute: p.FirstReactionMinute, Score: scoreAt60, MentalityStep: p.LosingMentalityStepFirst),
                     (Minute: p.SecondReactionMinute, Score: scoreAt75, MentalityStep: p.LosingMentalityStepSecond)
                 })
        {
            var goalsFor = isHomeTeam ? checkpoint.Score.HomeGoals : checkpoint.Score.AwayGoals;
            var goalsAgainst = isHomeTeam ? checkpoint.Score.AwayGoals : checkpoint.Score.HomeGoals;
            var minute = checkpoint.Minute;
            if (goalsFor < goalsAgainst)
            {
                if (managerAggression >= p.RaiseWhenLosingMinimumAggression)
                {
                    var mentality = Raise(tactics.Mentality, checkpoint.MentalityStep);
                    var pressing = Raise(tactics.Pressing, managerAggression >= p.DoublePressingMinimumAggression
                        ? p.LosingPressingStepAggressive : p.LosingPressingStep);
                    var next = new MatchTactics(tactics.FormationId, mentality, tactics.Passing, pressing,
                        tactics.DefensiveLine == DefensiveLine.Deep ? DefensiveLine.Normal : DefensiveLine.High, tactics.Width);
                    changes.Add(new TacticalChange(minute, next, Reason(ReactionLosingKey, minute, managerAggression)));
                    tactics = next;
                }
            }
            else if (goalsFor > goalsAgainst && managerAggression <= p.LowerWhenWinningMaximumAggression)
            {
                var mentality = Lower(tactics.Mentality, p.WinningMentalityStep);
                var pressing = Lower(tactics.Pressing, p.WinningPressingStep);
                var line = tactics.DefensiveLine == DefensiveLine.High ? DefensiveLine.Normal : DefensiveLine.Deep;
                var next = new MatchTactics(tactics.FormationId, mentality, tactics.Passing, pressing, line, tactics.Width);
                changes.Add(new TacticalChange(minute, next, Reason(ReactionWinningKey, minute, managerAggression)));
                tactics = next;
            }
        }
        return changes.AsReadOnly();
    }

    private static MatchExplanatoryFactor Reason(string key, int minute, int aggression) =>
        new(key, new Dictionary<string, object?> { ["minute"] = minute, ["aggression"] = aggression });

    private static TacticalMentality Raise(TacticalMentality value, int steps) =>
        (TacticalMentality)Clamp((int)value + steps, (int)TacticalMentality.VeryDefensive, (int)TacticalMentality.Overload);
    private static TacticalMentality Lower(TacticalMentality value, int steps) =>
        (TacticalMentality)Clamp((int)value - steps, (int)TacticalMentality.VeryDefensive, (int)TacticalMentality.Overload);
    private static PressingStyle Raise(PressingStyle value, int steps) =>
        (PressingStyle)Clamp((int)value + steps, (int)PressingStyle.LowBlock, (int)PressingStyle.Gegenpressing);
    private static PressingStyle Lower(PressingStyle value, int steps) =>
        (PressingStyle)Clamp((int)value - steps, (int)PressingStyle.LowBlock, (int)PressingStyle.Gegenpressing);
    private static int Clamp(int value, int minimum, int maximum) =>
        value < minimum ? minimum : value > maximum ? maximum : value;
    private static double Clamp(double value, double minimum, double maximum) =>
        value < minimum ? minimum : value > maximum ? maximum : value;
}

public sealed class FormationDecision
{
    internal FormationDecision(string formationId, MatchExplanatoryFactor reason) { FormationId = formationId; Reason = reason; }
    public string FormationId { get; }
    /// <summary>Localization key and variables explaining the choice; the UI resolves the text.</summary>
    public MatchExplanatoryFactor Reason { get; }
}

public sealed class InitialTacticsDecision
{
    internal InitialTacticsDecision(MatchTactics tactics, MatchExplanatoryFactor reason) { Tactics = tactics; Reason = reason; }
    public MatchTactics Tactics { get; }
    /// <summary>Localization key and variables explaining the choice; the UI resolves the text.</summary>
    public MatchExplanatoryFactor Reason { get; }
}

public sealed class TacticalChange
{
    internal TacticalChange(int minute, MatchTactics tactics, MatchExplanatoryFactor reason) { Minute = minute; Tactics = tactics; Reason = reason; }
    public int Minute { get; }
    public MatchTactics Tactics { get; }
    /// <summary>Localization key and variables explaining the change; the UI resolves the text.</summary>
    public MatchExplanatoryFactor Reason { get; }
}
