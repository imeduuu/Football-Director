using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BT.Core.Domain;
using BT.Core.Sim;
using Xunit;
using PlayerAttribute = BT.Core.Domain.Attribute;

namespace BT.Core.Tests;

// E06-03 — GDD §6.1 (convocatoria) and §25 (incomplete selection fallback, quota scope).
public sealed class MatchSelectionValidatorTests
{
    private const string StarterCountIssue = "A match selection must contain exactly eleven starters.";
    private const string SubstituteCountIssue = "A match selection can contain at most seven substitutes.";
    private const string StarterGoalkeeperIssue = "Starting lineup must include exactly one goalkeeper.";
    private const string SubstituteGoalkeeperIssue = "A full seven-player selection must include a substitute goalkeeper.";
    private const string ShirtRangeIssue = "Every registered player must have a shirt number from 1 to 99.";
    private const string ShirtUniqueIssue = "Shirt numbers must be unique within the registered roster.";
    private const string RegisteredQuotaIssue = "Registered roster exceeds the configured extra-community player quota.";
    private const string StarterQuotaIssue = "Starting lineup exceeds the configured extra-community player quota.";
    private const string MatchdayQuotaIssue = "Match selection exceeds the configured extra-community player quota.";
    private const string UnavailableIssue = "Injured or suspended players cannot be selected.";

    private static readonly IReadOnlyDictionary<PlayerAttribute, int> Attributes =
        Enum.GetValues(typeof(PlayerAttribute)).Cast<PlayerAttribute>().ToDictionary(attribute => attribute, _ => 60);

    // Rule: 18 players (11 starters + 7 substitutes).
    [Fact]
    public void StandardEighteenPlayerSelectionIsValid()
    {
        var squad = Squad.Create();
        Assert.Empty(squad.Validate());
    }

    [Fact]
    public void SelectionWithoutElevenStartersOrWithMoreThanSevenSubstitutesIsInvalid()
    {
        var tenStarters = Squad.Create();
        tenStarters.Starters.RemoveAt(10);
        Assert.Equal(new[] { StarterCountIssue }, tenStarters.Validate());

        var eightSubstitutes = Squad.Create(extraRegistered: 1);
        eightSubstitutes.Substitutes.Add("extra-0");
        Assert.Equal(new[] { SubstituteCountIssue }, eightSubstitutes.Validate());
    }

    [Fact]
    public void IncompleteBenchIsAcceptedWithoutInventingPlayers()
    {
        // GDD §25: a selection below the maximum is allowed; the validator never fills the bench.
        var squad = Squad.Create();
        squad.Substitutes.RemoveRange(3, 4);
        Assert.Empty(squad.Validate());
        Assert.Equal(3, squad.Substitutes.Count);
    }

    // Rule: at least one starting goalkeeper.
    [Fact]
    public void SelectionWithStartingGoalkeeperIsValidAndWithoutOneIsInvalid()
    {
        Assert.Empty(Squad.Create().Validate());

        var noGoalkeeper = Squad.Create(starterGoalkeeper: false);
        Assert.Equal(new[] { StarterGoalkeeperIssue }, noGoalkeeper.Validate());
    }

    // Rule: at least one substitute goalkeeper in a full selection.
    [Fact]
    public void FullSelectionRequiresSubstituteGoalkeeper()
    {
        Assert.Empty(Squad.Create().Validate());

        var noBenchGoalkeeper = Squad.Create(substituteGoalkeeper: false);
        Assert.Equal(new[] { SubstituteGoalkeeperIssue }, noBenchGoalkeeper.Validate());
    }

    // Rule: shirt numbers 1–99.
    [Fact]
    public void ShirtNumbersOneAndNinetyNineAreValidAndMissingNumberIsInvalid()
    {
        var boundaries = Squad.Create();
        boundaries.Replace("sub-6", shirtNumber: 99);
        boundaries.Replace("start-0", shirtNumber: 1);
        Assert.Empty(boundaries.Validate());

        var missing = Squad.Create();
        missing.Replace("start-5", shirtNumber: null);
        Assert.Equal(new[] { ShirtRangeIssue }, missing.Validate());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void ShirtNumberOutsideOneToNinetyNineCannotBeRepresented(int shirtNumber)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new MatchPlayerInput("p", Position.Striker, Attributes, 80, 60, shirtNumber));
    }

    // Rule: shirt numbers are unique.
    [Fact]
    public void UniqueShirtNumbersAreValidAndDuplicatesAreInvalid()
    {
        Assert.Empty(Squad.Create().Validate());

        var duplicate = Squad.Create();
        duplicate.Replace("sub-3", shirtNumber: 7);
        Assert.Equal(new[] { ShirtUniqueIssue }, duplicate.Validate());
    }

    [Fact]
    public void DuplicateShirtNumberAmongUnselectedRegisteredPlayersIsInvalid()
    {
        var squad = Squad.Create(extraRegistered: 1);
        squad.Replace("extra-0", shirtNumber: 1);
        Assert.Equal(new[] { ShirtUniqueIssue }, squad.Validate());
    }

    // Rule: configurable extra-community quota (default 5 registered, 3 starters).
    [Fact]
    public void DefaultExtraCommunityQuotaAllowsFiveRegisteredAndThreeStarters()
    {
        var squad = Squad.Create();
        foreach (var id in new[] { "start-1", "start-2", "start-3", "sub-1", "sub-2" })
            squad.Replace(id, isExtraCommunity: true);
        Assert.Empty(squad.Validate());
    }

    [Fact]
    public void DefaultExtraCommunityQuotaRejectsSixRegistered()
    {
        var squad = Squad.Create(extraRegistered: 1);
        foreach (var id in new[] { "start-1", "start-2", "sub-1", "sub-2", "sub-3", "extra-0" })
            squad.Replace(id, isExtraCommunity: true);
        Assert.Equal(new[] { RegisteredQuotaIssue }, squad.Validate());
    }

    [Fact]
    public void DefaultExtraCommunityQuotaRejectsFourStarters()
    {
        var squad = Squad.Create();
        foreach (var id in new[] { "start-1", "start-2", "start-3", "start-4" })
            squad.Replace(id, isExtraCommunity: true);
        Assert.Equal(new[] { StarterQuotaIssue }, squad.Validate());
    }

    [Fact]
    public void ExtraCommunityQuotaIsConfigurable()
    {
        var squad = Squad.Create();
        foreach (var id in new[] { "start-1", "sub-1" })
            squad.Replace(id, isExtraCommunity: true);

        Assert.Empty(squad.Validate(maximumRegistered: 2, maximumStarters: 1));
        Assert.Equal(new[] { RegisteredQuotaIssue }, squad.Validate(maximumRegistered: 1, maximumStarters: 1));
        Assert.Equal(new[] { StarterQuotaIssue }, squad.Validate(maximumRegistered: 2, maximumStarters: 0));
    }

    [Fact]
    public void ExtraCommunityQuotaIsReadFromCompetitionRules()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "config", "competitions", "slice-league.v1.json"));
        var defaultRules = CompetitionRulesConfig.LoadJson(json);
        var strictRules = CompetitionRulesConfig.LoadJson(json
            .Replace("\"maximumExtraCommunityRegistered\": 5", "\"maximumExtraCommunityRegistered\": 1")
            .Replace("\"maximumExtraCommunityStarters\": 3", "\"maximumExtraCommunityStarters\": 1"));
        var squad = Squad.Create();
        foreach (var id in new[] { "start-1", "start-2" })
            squad.Replace(id, isExtraCommunity: true);

        Assert.Empty(MatchSelectionValidator.Validate(squad.Roster, squad.Starters, squad.Substitutes, defaultRules));
        Assert.Equal(new[] { RegisteredQuotaIssue, StarterQuotaIssue },
            MatchSelectionValidator.Validate(squad.Roster, squad.Starters, squad.Substitutes, strictRules));
    }

    // Rule: Quotas.AppliesTo scopes the extra-community quota (GDD §25; DECISIONES E06-03).
    [Theory]
    [InlineData("slice-league.v1.json")]
    [InlineData("test-division-one.v1.json")]
    [InlineData("test-division-two.v1.json")]
    public void RealCompetitionPackagesApplyTheQuotaToTheRegisteredSquad(string file)
    {
        var rules = LoadRules(file);
        Assert.Equal(RegistrationQuotas.RegisteredSquadScope, rules.Quotas.AppliesTo);

        var withinQuota = Squad.Create(extraRegistered: 3);
        foreach (var id in new[] { "start-1", "sub-1", "extra-0", "extra-1", "extra-2" })
            withinQuota.Replace(id, isExtraCommunity: true);
        Assert.Empty(withinQuota.Validate(rules));

        var unselectedExtras = SixExtraCommunityRegisteredTwoSelected();
        Assert.Equal(new[] { RegisteredQuotaIssue }, unselectedExtras.Validate(rules));
    }

    [Theory]
    [InlineData(RegistrationQuotas.RegisteredSquadScope, new[] { RegisteredQuotaIssue })]
    [InlineData(RegistrationQuotas.MatchdaySquadScope, new string[0])]
    [InlineData(RegistrationQuotas.RegisteredAndMatchdaySquadScope, new[] { RegisteredQuotaIssue })]
    public void ExtraCommunityRegisteredOutsideTheSelectionCountOnlyForRegisteredScopes(string scope, string[] expected)
    {
        var squad = SixExtraCommunityRegisteredTwoSelected();
        Assert.Equal(expected, squad.Validate(LoadRules("slice-league.v1.json", scope)));
    }

    [Theory]
    [InlineData(RegistrationQuotas.RegisteredSquadScope, new[] { RegisteredQuotaIssue })]
    [InlineData(RegistrationQuotas.MatchdaySquadScope, new[] { MatchdayQuotaIssue })]
    [InlineData(RegistrationQuotas.RegisteredAndMatchdaySquadScope, new[] { RegisteredQuotaIssue, MatchdayQuotaIssue })]
    public void ExtraCommunitySelectedAboveTheQuotaIsReportedForEachScope(string scope, string[] expected)
    {
        var squad = Squad.Create();
        foreach (var id in new[] { "start-1", "start-2", "start-3", "sub-1", "sub-2", "sub-3" })
            squad.Replace(id, isExtraCommunity: true);
        Assert.Equal(expected, squad.Validate(LoadRules("slice-league.v1.json", scope)));
    }

    [Theory]
    [InlineData(RegistrationQuotas.RegisteredSquadScope)]
    [InlineData(RegistrationQuotas.MatchdaySquadScope)]
    [InlineData(RegistrationQuotas.RegisteredAndMatchdaySquadScope)]
    public void StartingElevenQuotaAppliesInEveryScope(string scope)
    {
        var squad = Squad.Create();
        foreach (var id in new[] { "start-1", "start-2", "start-3", "start-4" })
            squad.Replace(id, isExtraCommunity: true);
        Assert.Equal(new[] { StarterQuotaIssue }, squad.Validate(LoadRules("slice-league.v1.json", scope)));
    }

    [Fact]
    public void UnknownQuotaScopeIsRejected()
    {
        Assert.Throws<InvalidDataException>(() => LoadRules("slice-league.v1.json", "starters"));
    }

    // Rule: exactly one player occupies the goalkeeper slot; a natural goalkeeper in an outfield slot is valid (E06-05).
    [Fact]
    public void LineupSelectorElevenWithAGoalkeeperInAnOutfieldSlotIsAccepted()
    {
        var profiles = RoleProfiles.Load(Path.Combine(AppContext.BaseDirectory, "config", "roles.json"));
        var parameters = ParamsConfig.Load(Path.Combine(AppContext.BaseDirectory, "config", "params.json"));
        var selector = new LineupSelector(new OvrCalculator(profiles, parameters.PositionalFamiliarity),
            parameters.LineupSelection, parameters.PositionalFamiliarity);
        var slots = new LineupSlot[]
        {
            new(Position.Goalkeeper, Role.Goalkeeper), new(Position.RightBack, Role.DefensiveFullBack),
            new(Position.CentreBack, Role.CentreBackMarker), new(Position.CentreBack, Role.BallPlayingCentreBack),
            new(Position.LeftBack, Role.WingBack), new(Position.RightWinger, Role.Winger),
            new(Position.CentralMidfielder, Role.BoxToBoxMidfielder), new(Position.CentralMidfielder, Role.BoxToBoxMidfielder),
            new(Position.LeftWinger, Role.InvertedWinger), new(Position.Striker, Role.AdvancedForward),
            new(Position.Striker, Role.TargetForward)
        };
        // Two goalkeepers and only nine outfielders: the selector must play one keeper in an outfield slot.
        var candidates = slots.Select((slot, index) => Candidate($"s{index:D2}", slot.Position)).ToList();
        candidates.RemoveAt(2);
        candidates.Add(Candidate("spare-gk", Position.Goalkeeper));
        var selection = selector.Select(candidates, slots);
        Assert.Equal(LineupSelectionStatus.Complete, selection.Status);
        var outfieldKeeper = Assert.Single(selection.Decisions, decision => decision.Kind == LineupAssignmentKind.AdaptedGoalkeeper);
        Assert.NotEqual(Position.Goalkeeper, outfieldKeeper.Slot.Position);

        // Match snapshot: each starter takes the position of the slot it occupies.
        var starters = selection.Decisions.OrderBy(decision => decision.SlotIndex)
            .Select((decision, index) => new MatchPlayerInput(decision.PlayerId, decision.Slot.Position, Attributes, 90, 50, index + 1))
            .ToArray();
        var starterIds = starters.Select(player => player.PlayerId).ToArray();
        Assert.Contains(outfieldKeeper.PlayerId, starterIds);

        Assert.Empty(MatchSelectionValidator.Validate(starters, starterIds, Array.Empty<string>()));
        var team = new MatchTeamInput("home", starters, Array.Empty<MatchPlayerInput>(),
            new MatchTactics("4-4-2", TacticalMentality.Balanced, PassingStyle.Mixed, PressingStyle.Medium, DefensiveLine.Normal, TeamWidth.Normal));
        Assert.Single(team.Starters, player => player.Position == Position.Goalkeeper);

        // Contrast: a snapshot built from natural positions would wrongly show two starting goalkeepers.
        var natural = starters.Select(player => player.PlayerId == outfieldKeeper.PlayerId
            ? new MatchPlayerInput(player.PlayerId, Position.Goalkeeper, Attributes, 90, 50, player.ShirtNumber) : player).ToArray();
        Assert.Equal(new[] { StarterGoalkeeperIssue }, MatchSelectionValidator.Validate(natural, starterIds, Array.Empty<string>()));
    }

    private static LineupCandidate Candidate(string id, Position position)
    {
        var hidden = Enum.GetValues(typeof(HiddenAttribute)).Cast<HiddenAttribute>().ToDictionary(item => item, _ => 50);
        return new LineupCandidate(new Player(id, Attributes, hidden, 24, "Lumenian", new[] { position }, null),
            90, 50, 10, new Dictionary<Position, int> { [position] = 100 });
    }

    private static CompetitionRulesConfig LoadRules(string file, string? scope = null)
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "config", "competitions", file));
        if (scope is not null)
        {
            const string registered = "\"appliesTo\": \"registeredSquad\"";
            Assert.Contains(registered, json);
            json = json.Replace(registered, $"\"appliesTo\": \"{scope}\"");
        }
        return CompetitionRulesConfig.LoadJson(json);
    }

    // Six extra-community players registered (above the default quota of 5), only two of them selected.
    private static Squad SixExtraCommunityRegisteredTwoSelected()
    {
        var squad = Squad.Create(extraRegistered: 4);
        foreach (var id in new[] { "start-1", "sub-1", "extra-0", "extra-1", "extra-2", "extra-3" })
            squad.Replace(id, isExtraCommunity: true);
        return squad;
    }

    // Rule: injured and suspended players are never selected.
    [Fact]
    public void UnavailablePlayersOutsideTheSelectionDoNotInvalidateIt()
    {
        var squad = Squad.Create(extraRegistered: 2);
        squad.Replace("extra-0", isInjured: true);
        squad.Replace("extra-1", isSuspended: true);
        Assert.Empty(squad.Validate());
    }

    [Fact]
    public void InjuredSelectedPlayerIsInvalid()
    {
        var squad = Squad.Create();
        squad.Replace("start-4", isInjured: true);
        Assert.Equal(new[] { UnavailableIssue }, squad.Validate());
    }

    public static IEnumerable<object[]> EverySelectionSlot() =>
        Enumerable.Range(0, 11).Select(index => new object[] { "start-" + index })
            .Concat(Enumerable.Range(0, 7).Select(index => new object[] { "sub-" + index }));

    [Theory]
    [MemberData(nameof(EverySelectionSlot))]
    public void SelectionNeverIncludesASuspendedPlayer(string suspendedId)
    {
        var squad = Squad.Create();
        squad.Replace(suspendedId, isSuspended: true);
        Assert.Contains(UnavailableIssue, squad.Validate());
    }

    private sealed class Squad
    {
        public List<MatchPlayerInput> Roster { get; } = new();
        public List<string> Starters { get; } = new();
        public List<string> Substitutes { get; } = new();

        // start-0 is the goalkeeper and sub-0 the substitute goalkeeper; shirts 1..N in roster order.
        public static Squad Create(bool starterGoalkeeper = true, bool substituteGoalkeeper = true, int extraRegistered = 0)
        {
            var squad = new Squad();
            for (var index = 0; index < 11; index++)
                squad.Add("start-" + index, index == 0 && starterGoalkeeper ? Position.Goalkeeper : Position.CentralMidfielder, squad.Starters);
            for (var index = 0; index < 7; index++)
                squad.Add("sub-" + index, index == 0 && substituteGoalkeeper ? Position.Goalkeeper : Position.Striker, squad.Substitutes);
            for (var index = 0; index < extraRegistered; index++)
                squad.Add("extra-" + index, Position.CentreBack, null);
            return squad;
        }

        public IReadOnlyList<string> Validate(int maximumRegistered = 5, int maximumStarters = 3) =>
            MatchSelectionValidator.Validate(Roster, Starters, Substitutes, maximumRegistered, maximumStarters);

        public IReadOnlyList<string> Validate(CompetitionRulesConfig rules) =>
            MatchSelectionValidator.Validate(Roster, Starters, Substitutes, rules);

        public void Replace(string playerId, Optional<int?> shirtNumber = default, bool? isExtraCommunity = null,
            bool? isInjured = null, bool? isSuspended = null)
        {
            var index = Roster.FindIndex(player => player.PlayerId == playerId);
            var current = Roster[index];
            Roster[index] = new MatchPlayerInput(current.PlayerId, current.Position, Attributes, 80, 60,
                shirtNumber.HasValue ? shirtNumber.Value : current.ShirtNumber,
                isExtraCommunity ?? current.IsExtraCommunity,
                isInjured ?? current.IsInjured,
                isSuspended ?? current.IsSuspended);
        }

        private void Add(string playerId, Position position, List<string>? slot)
        {
            Roster.Add(new MatchPlayerInput(playerId, position, Attributes, 80, 60, Roster.Count + 1));
            slot?.Add(playerId);
        }
    }

    private readonly struct Optional<T>
    {
        private Optional(T value) { Value = value; HasValue = true; }
        public T Value { get; }
        public bool HasValue { get; }
        public static implicit operator Optional<T>(T value) => new(value);
    }
}
