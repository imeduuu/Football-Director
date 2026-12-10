using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BT.Core.Domain;
using BT.Core.Rng;
using BT.Core.Sim;
using Xunit;
using PlayerAttribute = BT.Core.Domain.Attribute;

namespace BT.Core.Tests;

// E06-05 acceptance (GDD sections 21, 25 and 18): the AI always presents a valid eleven, without
// duplicated players, with an outfield player in goal only through an explicit, flagged fallback,
// and reports an insufficient squad as a status instead of throwing.
public sealed class LineupSelectorTests
{
    private const int FuzzSituations = 10_000;
    private const ulong FuzzSeed = 0xE0605UL;
    private const double Tolerance = 1e-9;

    // 4-4-2 with one goalkeeper slot, matching the section 21 formation constraint.
    private static readonly LineupSlot[] FourFourTwo =
    {
        new(Position.Goalkeeper, Role.Goalkeeper),
        new(Position.RightBack, Role.DefensiveFullBack),
        new(Position.CentreBack, Role.CentreBackMarker),
        new(Position.CentreBack, Role.BallPlayingCentreBack),
        new(Position.LeftBack, Role.WingBack),
        new(Position.RightWinger, Role.Winger),
        new(Position.CentralMidfielder, Role.BoxToBoxMidfielder),
        new(Position.CentralMidfielder, Role.BoxToBoxMidfielder),
        new(Position.LeftWinger, Role.InvertedWinger),
        new(Position.Striker, Role.AdvancedForward),
        new(Position.Striker, Role.TargetForward)
    };

    private static readonly Position[] OutfieldPositions =
        Enum.GetValues<Position>().Where(position => position != Position.Goalkeeper).ToArray();

    private static readonly LineupSlot GoalkeeperSlot = new(Position.Goalkeeper, Role.Goalkeeper);
    private static readonly LineupSlot CentralMidfielderSlot = new(Position.CentralMidfielder, Role.BoxToBoxMidfielder);
    private static readonly LineupSlot StrikerSlot = new(Position.Striker, Role.AdvancedForward);

    private readonly LineupSelector _selector;
    private readonly LineupSelectionWeights _weights;

    public LineupSelectorTests()
    {
        var profiles = RoleProfiles.Load(Path.Combine(AppContext.BaseDirectory, "config", "roles.json"));
        var parameters = ParamsConfig.Load(Path.Combine(AppContext.BaseDirectory, "config", "params.json"));
        _weights = parameters.LineupSelection;
        _selector = new LineupSelector(new OvrCalculator(profiles, parameters.PositionalFamiliarity),
            parameters.LineupSelection, parameters.PositionalFamiliarity);
    }

    // ---------------------------------------------------------------- fuzz / determinism / ties

    [Fact]
    public void FuzzOfTenThousandRandomAvailabilitySituationsAlwaysYieldsAValidOutcome()
    {
        var failures = new List<string>();
        var adaptedSeen = 0;
        var emergencySeen = 0;
        var insufficientSeen = 0;
        for (var situation = 0; situation < FuzzSituations; situation++)
        {
            var candidates = GenerateSquad(new Pcg32(FuzzSeed, (ulong)situation));
            LineupSelection selection;
            try
            {
                selection = _selector.Select(candidates, FourFourTwo);
            }
            catch (Exception exception)
            {
                failures.Add($"situation {situation}: {Describe(candidates)} -> unexpected {exception.GetType().Name}: {exception.Message}");
                continue;
            }

            var problem = ValidateOutcome(selection, candidates);
            if (problem is not null) failures.Add($"situation {situation}: {Describe(candidates)} -> {problem}");
            if (selection.Status == LineupSelectionStatus.InsufficientPlayers) insufficientSeen++;
            if (selection.Decisions.Any(decision => decision.Kind == LineupAssignmentKind.Adapted)) adaptedSeen++;
            if (selection.Decisions.Any(decision => decision.Kind == LineupAssignmentKind.EmergencyGoalkeeper)) emergencySeen++;
        }

        Assert.True(failures.Count == 0,
            $"{failures.Count}/{FuzzSituations} invalid outcomes. First: " + string.Join(" | ", failures.Take(3)));
        Assert.True(adaptedSeen > 0, "The fuzz never produced an Adapted player; that path was not exercised.");
        Assert.True(emergencySeen > 0, "The fuzz never produced an EmergencyGoalkeeper; that path was not exercised.");
        Assert.True(insufficientSeen > 0, "The fuzz never produced InsufficientPlayers; that path was not exercised.");
    }

    [Fact]
    public void SameInputProducesTheSameEleven()
    {
        var selected = 0;
        for (var situation = 0; situation < 200; situation++)
        {
            var first = GenerateSquad(new Pcg32(FuzzSeed, (ulong)situation));
            var rebuilt = GenerateSquad(new Pcg32(FuzzSeed, (ulong)situation));

            var a = Outcome(first);
            Assert.Equal(a, Outcome(rebuilt));
            Assert.Equal(a, Outcome(first.Reverse().ToArray()));
            if (a.StartsWith(nameof(LineupSelectionStatus.Complete), StringComparison.Ordinal)) selected++;
        }
        Assert.True(selected > 0, "No situation produced an eleven; determinism of the selection itself was not exercised.");
    }

    [Fact]
    public void EqualScoresAreBrokenByOrdinalPlayerIdRegardlessOfCandidateOrder()
    {
        // Identical players produce identical edge scores; ordinal id order decides ("gk-A" < "gk-a").
        var candidates = new[]
        {
            Candidate("gk-b", new[] { Position.Goalkeeper }),
            Candidate("gk-a", new[] { Position.Goalkeeper }),
            Candidate("gk-A", new[] { Position.Goalkeeper }),
            Candidate("st-10", new[] { Position.Striker }),
            Candidate("st-2", new[] { Position.Striker })
        };
        var slots = new[] { new LineupSlot(Position.Goalkeeper, Role.Goalkeeper), new LineupSlot(Position.Striker, Role.AdvancedForward) };

        foreach (var order in new[] { candidates, candidates.Reverse().ToArray() })
        {
            var selection = _selector.Select(order, slots);
            Assert.Equal("gk-A", selection.Decisions[0].PlayerId);
            Assert.Equal("st-10", selection.Decisions[1].PlayerId);
        }

        // Precondition of the tie: the losing keeper scores exactly the same as the winner.
        var onlyB = _selector.Select(new[] { candidates[0], candidates[3] }, slots);
        Assert.Equal("gk-b", onlyB.Decisions[0].PlayerId);
        Assert.Equal(_selector.Select(candidates, slots).Decisions[0].TotalScore, onlyB.Decisions[0].TotalScore);
    }

    [Fact]
    public void SelectsAValidLineupWhenOneExistsEvenIfTheBestSingleEdgeBlocksIt()
    {
        // Minimal case extracted from the fuzz: "versatile" is best at ST (familiarity 100) and is the
        // only CM; "pure-st" can only play ST. Valid lineup: gk, versatile->CM, pure-st->ST.
        var candidates = new[]
        {
            Candidate("gk", new[] { Position.Goalkeeper }),
            Candidate("versatile", new[] { Position.Striker, Position.CentralMidfielder }, attribute: 80,
                familiarity: new Dictionary<Position, int> { [Position.Striker] = 100, [Position.CentralMidfielder] = 70 }),
            Candidate("pure-st", new[] { Position.Striker }, attribute: 60)
        };
        var slots = new[]
        {
            new LineupSlot(Position.Goalkeeper, Role.Goalkeeper),
            new LineupSlot(Position.CentralMidfielder, Role.BoxToBoxMidfielder),
            new LineupSlot(Position.Striker, Role.AdvancedForward)
        };
        Assert.True(HasValidAssignment(candidates, slots));

        var selection = _selector.Select(candidates, slots);

        Assert.Equal(new[] { "gk", "versatile", "pure-st" }, selection.Decisions.Select(decision => decision.PlayerId));
        Assert.All(selection.Decisions, decision => Assert.Equal(LineupAssignmentKind.Natural, decision.Kind));
    }

    // ---------------------------------------------------------------- numeric score tests

    [Fact]
    public void NaturalPlayerScoreMatchesTheSection21Formula()
    {
        // OVR 60, fam 100: 60 + 5 (fam 100 x 0.05) + 0 (FIT 90 >= 80) + 0 (MOR 50 -> factor 1.0) - 0.3 (load 10 x 0.03).
        var selection = _selector.Select(new[] { Candidate("gk", new[] { Position.Goalkeeper }), Candidate("st", new[] { Position.Striker }) },
            new[] { GoalkeeperSlot, StrikerSlot });

        var decision = selection.Decisions[1];
        Assert.Equal(LineupAssignmentKind.Natural, decision.Kind);
        Assert.Equal(100, decision.Familiarity);
        Assert.Equal(60, decision.Ovr);
        Assert.Equal(60, decision.SelectionRating);
        Assert.Equal(0, decision.RatingPenalty);
        Assert.Equal(64.7, decision.TotalScore, Tolerance);
        Assert.Null(decision.AlertKey);
        Assert.False(decision.IsAdapted);
        Assert.False(decision.IsEmergencyGoalkeeper);
    }

    [Fact]
    public void AdaptedPlayerWithoutTrainedFamiliarityUsesTheMinimum()
    {
        var striker = Candidate("st", new[] { Position.Striker });
        var selection = _selector.Select(new[] { Candidate("gk", new[] { Position.Goalkeeper }), striker },
            new[] { GoalkeeperSlot, CentralMidfielderSlot });

        var decision = selection.Decisions[1];
        Assert.Equal("st", decision.PlayerId);
        Assert.Equal(LineupAssignmentKind.Adapted, decision.Kind);
        Assert.True(decision.IsAdapted);
        Assert.False(decision.IsEmergencyGoalkeeper);
        Assert.Equal(LineupAlerts.AdaptedPositionKey, decision.AlertKey);
        Assert.Equal(70, decision.Familiarity);
        Assert.Equal(42, decision.Ovr); // 60 x 70 / 100.
        Assert.Equal(45.2, decision.TotalScore, Tolerance); // 42 + 3.5 - 0.3.
    }

    [Fact]
    public void AdaptedPlayerUsesTheTrainedFamiliarityWhenPresent()
    {
        var trained = Candidate("st", new[] { Position.Striker }, familiarity:
            new Dictionary<Position, int> { [Position.Striker] = 100, [Position.CentralMidfielder] = 80 });
        var selection = _selector.Select(new[] { Candidate("gk", new[] { Position.Goalkeeper }), trained },
            new[] { GoalkeeperSlot, CentralMidfielderSlot });

        var decision = selection.Decisions[1];
        Assert.Equal(LineupAssignmentKind.Adapted, decision.Kind);
        Assert.Equal(80, decision.Familiarity);
        Assert.Equal(48, decision.Ovr); // 60 x 80 / 100.
        Assert.Equal(51.7, decision.TotalScore, Tolerance); // 48 + 4 - 0.3.
    }

    [Fact]
    public void TrainedFamiliarityBelowTheMinimumIsClampedToTheMinimum()
    {
        var trained = Candidate("st", new[] { Position.Striker }, familiarity:
            new Dictionary<Position, int> { [Position.Striker] = 100, [Position.CentralMidfielder] = 40 });
        var selection = _selector.Select(new[] { Candidate("gk", new[] { Position.Goalkeeper }), trained },
            new[] { GoalkeeperSlot, CentralMidfielderSlot });

        Assert.Equal(70, selection.Decisions[1].Familiarity);
        Assert.Equal(42, selection.Decisions[1].Ovr);
    }

    [Fact]
    public void WeakNaturalPlayerBeatsAnAdaptedStar()
    {
        var gk = Candidate("gk", new[] { Position.Goalkeeper });
        var weakNatural = Candidate("a-weak-cm", new[] { Position.CentralMidfielder }, attribute: 30);
        var adaptedStar = Candidate("b-star-st", new[] { Position.Striker }, attribute: 90);
        var slots = new[] { GoalkeeperSlot, CentralMidfielderSlot };

        var selection = _selector.Select(new[] { gk, adaptedStar, weakNatural }, slots);

        Assert.Equal("a-weak-cm", selection.Decisions[1].PlayerId);
        Assert.Equal(LineupAssignmentKind.Natural, selection.Decisions[1].Kind);
        Assert.Equal(34.7, selection.Decisions[1].TotalScore, Tolerance); // 30 + 5 - 0.3.

        // Precondition: the adapted star would have scored far more, so only the lexicographic order explains the result.
        var starOnly = _selector.Select(new[] { gk, adaptedStar }, slots);
        Assert.Equal(LineupAssignmentKind.Adapted, starOnly.Decisions[1].Kind);
        Assert.Equal(66.2, starOnly.Decisions[1].TotalScore, Tolerance); // 63 + 3.5 - 0.3.
    }

    [Fact]
    public void EmergencyGoalkeeperFollowsTheSection25RatingFormula()
    {
        // POR 40, POS 70, others 60, familiarity 70 (unknown -> minimum).
        // EGR0 = round((0.6x40 + 0.4x70) x 0.70) = round(36.4) = 36; EGR = round(36.4 x 0.8) = round(29.12) = 29.
        // OVR in the GK role = 0.45x40 + 0.20x60 + 0.20x70 + 0.15x60 = 53, x 0.70 = 37.1 -> 37.
        var fielder = Make("fielder", new[] { Position.CentralMidfielder },
            overrides: new() { [PlayerAttribute.Goalkeeping] = 40, [PlayerAttribute.Positioning] = 70 });
        var striker = Candidate("st", new[] { Position.Striker });

        var selection = _selector.Select(new[] { striker, fielder }, new[] { GoalkeeperSlot, StrikerSlot });

        var goal = selection.Decisions[0];
        Assert.Equal("fielder", goal.PlayerId);
        Assert.Equal(LineupAssignmentKind.EmergencyGoalkeeper, goal.Kind);
        Assert.True(goal.IsEmergencyGoalkeeper);
        Assert.False(goal.IsAdapted);
        Assert.Equal(LineupAlerts.EmergencyGoalkeeperKey, goal.AlertKey);
        Assert.Equal(70, goal.Familiarity);
        Assert.Equal(37, goal.Ovr);
        Assert.Equal(29, goal.SelectionRating);
        Assert.Equal(7, goal.RatingPenalty);
        Assert.Equal(29 * _weights.OvrWeight, goal.OvrPoints, Tolerance);
        Assert.Equal(32.2, goal.TotalScore, Tolerance); // 29 + 3.5 - 0.3.
        Assert.Equal(LineupAssignmentKind.Natural, selection.Decisions[1].Kind);
        Assert.Equal("st", selection.Decisions[1].PlayerId);
    }

    [Fact]
    public void BetweenTwoOutfieldersTheHigherEmergencyRatingGoesInGoalEvenIfTotalScoreFavoursTheOtherWay()
    {
        // "hi": POR 50, POS 50 (EGR 28) but an excellent striker (others 90). "lo": POR 45, POS 45 (EGR 25), weak striker (others 30).
        // Swapping them would give a higher total (25 + ~82 vs 28 + ~33), so only the EGR-before-total order keeps "hi" in goal.
        var hi = Make("hi", new[] { Position.Striker }, attribute: 90,
            overrides: new() { [PlayerAttribute.Goalkeeping] = 50, [PlayerAttribute.Positioning] = 50 });
        var lo = Make("lo", new[] { Position.Striker }, attribute: 30,
            overrides: new() { [PlayerAttribute.Goalkeeping] = 45, [PlayerAttribute.Positioning] = 45 });
        Assert.Equal(28, LineupSelector.EmergencyGoalkeeperRating(hi.Player, 70, _weights.EmergencyGoalkeeper, out _));
        Assert.Equal(25, LineupSelector.EmergencyGoalkeeperRating(lo.Player, 70, _weights.EmergencyGoalkeeper, out _));

        foreach (var order in new[] { new[] { hi, lo }, new[] { lo, hi } })
        {
            var selection = _selector.Select(order, new[] { GoalkeeperSlot, StrikerSlot });

            Assert.Equal("hi", selection.Decisions[0].PlayerId);
            Assert.Equal(LineupAssignmentKind.EmergencyGoalkeeper, selection.Decisions[0].Kind);
            Assert.Equal("lo", selection.Decisions[1].PlayerId);
            Assert.Equal(LineupAssignmentKind.Natural, selection.Decisions[1].Kind);
        }
    }

    [Fact]
    public void WeakAvailableGoalkeeperPlaysAheadOfAnOutfielderWithExcellentGoalkeepingAttributes()
    {
        var weakKeeper = Candidate("gk", new[] { Position.Goalkeeper }, attribute: 30);
        var keeperish = Make("keeperish", new[] { Position.Striker }, attribute: 60,
            overrides: new() { [PlayerAttribute.Goalkeeping] = 90 });
        var striker = Candidate("st", new[] { Position.Striker }, attribute: 40);

        var selection = _selector.Select(new[] { keeperish, striker, weakKeeper }, new[] { GoalkeeperSlot, StrikerSlot });

        Assert.Equal("gk", selection.Decisions[0].PlayerId);
        Assert.Equal(LineupAssignmentKind.Natural, selection.Decisions[0].Kind);
        Assert.DoesNotContain(selection.Decisions, decision => decision.IsEmergencyGoalkeeper);
    }

    // ---------------------------------------------------------------- insufficient squads

    [Fact]
    public void TenAvailablePlayersForElevenSlotsReportInsufficientPlayersWithoutThrowing()
    {
        var squad = NaturalEleven();
        squad[10] = Make("s10", new[] { Position.Striker }, injured: true);

        var selection = _selector.Select(squad, FourFourTwo);

        AssertInsufficient(selection, available: 10);
    }

    [Fact]
    public void NoAvailablePlayersReportInsufficientPlayersWithoutThrowing()
    {
        AssertInsufficient(_selector.Select(Array.Empty<LineupCandidate>(), FourFourTwo), available: 0);

        var allUnavailable = NaturalEleven().Select((candidate, index) =>
            Make(candidate.Player.Id, candidate.Player.Positions.ToArray(), injured: index % 2 == 0, suspended: index % 2 == 1)).ToArray();
        AssertInsufficient(_selector.Select(allUnavailable, FourFourTwo), available: 0);
    }

    [Fact]
    public void ExactlyElevenAvailablePlayersFormAnEleven()
    {
        var selection = _selector.Select(NaturalEleven(), FourFourTwo);

        Assert.Equal(LineupSelectionStatus.Complete, selection.Status);
        Assert.Null(selection.ReasonKey);
        Assert.Equal(11, selection.Decisions.Count);
        Assert.All(selection.Decisions, decision => Assert.Equal(LineupAssignmentKind.Natural, decision.Kind));
    }

    // ---------------------------------------------------------------- goalkeepers in outfield slots

    [Fact]
    public void GoalkeeperPlaysOutfieldOnlyWhenOutfieldersAreLacking()
    {
        // Twelve available: ten natural outfielders and two keepers -> the spare keeper stays out.
        var squad = NaturalEleven();
        squad.Add(Make("spare-gk", new[] { Position.Goalkeeper }, attribute: 95));
        var selection = _selector.Select(squad, FourFourTwo);
        Assert.DoesNotContain(selection.Decisions, decision => decision.Kind == LineupAssignmentKind.AdaptedGoalkeeper);
        Assert.All(selection.Decisions, decision => Assert.Equal(LineupAssignmentKind.Natural, decision.Kind));
        Assert.DoesNotContain(selection.Decisions.Skip(1), decision => decision.PlayerId == "spare-gk");

        // An outfielder (out of position, adapted) is preferred over the strong spare keeper.
        var withBench = NaturalEleven();
        withBench[2] = Make("s02", new[] { Position.CentreBack }, injured: true);
        withBench.Add(Make("spare-gk", new[] { Position.Goalkeeper }, attribute: 95));
        withBench.Add(Make("bench-st", new[] { Position.Striker }, attribute: 30));
        var preferred = _selector.Select(withBench, FourFourTwo);
        Assert.DoesNotContain(preferred.Decisions, decision => decision.Kind == LineupAssignmentKind.AdaptedGoalkeeper);
        Assert.Equal("bench-st", preferred.Decisions[2].PlayerId);
        Assert.Equal(LineupAssignmentKind.Adapted, preferred.Decisions[2].Kind);

        // Only nine outfielders available: exactly one keeper is forced out of goal, flagged as adapted.
        var lacking = NaturalEleven();
        lacking[2] = Make("s02", new[] { Position.CentreBack }, injured: true);
        lacking.Add(Make("spare-gk", new[] { Position.Goalkeeper }, attribute: 95));
        var forced = _selector.Select(lacking, FourFourTwo);
        var outfieldKeepers = forced.Decisions.Where(decision => decision.Kind == LineupAssignmentKind.AdaptedGoalkeeper).ToArray();
        var keeper = Assert.Single(outfieldKeepers);
        Assert.Equal(Position.CentreBack, keeper.Slot.Position);
        Assert.Equal(LineupAlerts.AdaptedPositionKey, keeper.AlertKey);
        Assert.True(keeper.IsAdapted);
        Assert.Equal(LineupAssignmentKind.Natural, forced.Decisions[0].Kind);
        Assert.Equal(10, forced.Decisions.Count(decision => decision.Kind == LineupAssignmentKind.Natural));
    }

    // ---------------------------------------------------------------- argument validation

    [Fact]
    public void RejectsInvalidArguments()
    {
        var gk = Candidate("gk", new[] { Position.Goalkeeper });
        var st = Candidate("st", new[] { Position.Striker });
        var slots = new[] { GoalkeeperSlot, StrikerSlot };

        Assert.Throws<ArgumentNullException>(() => _selector.Select(null!, slots));
        Assert.Throws<ArgumentNullException>(() => _selector.Select(new[] { gk, st }, null!));
        Assert.Throws<ArgumentException>(() => _selector.Select(new[] { gk, st }, Array.Empty<LineupSlot>()));
        Assert.Throws<ArgumentException>(() => _selector.Select(new[] { gk, st }, new[] { GoalkeeperSlot, null! }));
        Assert.Throws<ArgumentException>(() => _selector.Select(new[] { gk, st, null! }, slots));
        Assert.Throws<ArgumentException>(() => _selector.Select(new[] { gk, Candidate("gk", new[] { Position.Striker }) }, slots));
        Assert.Throws<ArgumentException>(() => _selector.Select(new[] { gk, st },
            new[] { GoalkeeperSlot, new LineupSlot(Position.Goalkeeper, Role.SweeperKeeper) }));
        Assert.Throws<ArgumentException>(() => _selector.Select(new[] { gk, st }, new[] { StrikerSlot, CentralMidfielderSlot }));
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        var profiles = RoleProfiles.Load(Path.Combine(AppContext.BaseDirectory, "config", "roles.json"));
        var parameters = ParamsConfig.Load(Path.Combine(AppContext.BaseDirectory, "config", "params.json"));
        var ovr = new OvrCalculator(profiles, parameters.PositionalFamiliarity);

        Assert.Throws<ArgumentNullException>(() => new LineupSelector(null!, parameters.LineupSelection, parameters.PositionalFamiliarity));
        Assert.Throws<ArgumentNullException>(() => new LineupSelector(ovr, null!, parameters.PositionalFamiliarity));
        Assert.Throws<ArgumentNullException>(() => new LineupSelector(ovr, parameters.LineupSelection, null!));
    }

    // ---------------------------------------------------------------- emergency goalkeeper rating (internal)

    [Fact]
    public void EmergencyGoalkeeperRatingAppliesWeightsFamiliarityAndFactor()
    {
        var weights = new EmergencyGoalkeeperWeights(0.60, 0.40, 0.80);
        var player = Make("p", new[] { Position.CentralMidfielder },
            overrides: new() { [PlayerAttribute.Goalkeeping] = 40, [PlayerAttribute.Positioning] = 70 }).Player;

        Assert.Equal(29, LineupSelector.EmergencyGoalkeeperRating(player, 70, weights, out var unpenalized));
        Assert.Equal(36, unpenalized);
        Assert.Equal(42, LineupSelector.EmergencyGoalkeeperRating(player, 100, weights, out unpenalized)); // 52 x 0.8 = 41.6
        Assert.Equal(52, unpenalized);

        // Midpoints round up: 0.5x41 + 0.5x40 = 40.5 -> 41.
        var half = Make("h", new[] { Position.CentralMidfielder },
            overrides: new() { [PlayerAttribute.Goalkeeping] = 41, [PlayerAttribute.Positioning] = 40 }).Player;
        Assert.Equal(41, LineupSelector.EmergencyGoalkeeperRating(half, 100, new EmergencyGoalkeeperWeights(0.5, 0.5, 1.0), out unpenalized));
        Assert.Equal(41, unpenalized);

        Assert.Throws<ArgumentNullException>(() => LineupSelector.EmergencyGoalkeeperRating(null!, 70, weights, out _));
        Assert.Throws<ArgumentNullException>(() => LineupSelector.EmergencyGoalkeeperRating(player, 70, null!, out _));
    }

    [Fact]
    public void AttributeOverloadOfEmergencyGoalkeeperRatingMatchesThePlayerOverload()
    {
        // E05-09: the in-match selection reuses the E06-05 formula on effective attributes (same GDD 25 example values).
        var weights = new EmergencyGoalkeeperWeights(0.60, 0.40, 0.80);
        var player = Make("p", new[] { Position.CentralMidfielder },
            overrides: new() { [PlayerAttribute.Goalkeeping] = 40, [PlayerAttribute.Positioning] = 70 }).Player;

        Assert.Equal(29, LineupSelector.EmergencyGoalkeeperRating(40, 70, 70, weights, out var unpenalized));
        Assert.Equal(36, unpenalized);
        Assert.Equal(42, LineupSelector.EmergencyGoalkeeperRating(40, 70, 100, weights, out unpenalized));
        Assert.Equal(52, unpenalized);
        foreach (var familiarity in new[] { 70, 85, 100 })
        {
            Assert.Equal(LineupSelector.EmergencyGoalkeeperRating(player, familiarity, weights, out var expectedUnpenalized),
                LineupSelector.EmergencyGoalkeeperRating(40, 70, familiarity, weights, out var actualUnpenalized));
            Assert.Equal(expectedUnpenalized, actualUnpenalized);
        }
        Assert.Throws<ArgumentNullException>(() => LineupSelector.EmergencyGoalkeeperRating(40, 70, 70, null!, out _));
    }

    [Theory]
    [InlineData(-0.1, 1.1, 0.8)]
    [InlineData(1.1, -0.1, 0.8)]
    [InlineData(0.7, 0.4, 0.8)]
    [InlineData(0.5, 0.4, 0.8)]
    [InlineData(0.6, 0.4, 0.0)]
    [InlineData(0.6, 0.4, -0.5)]
    [InlineData(0.6, 0.4, 1.1)]
    [InlineData(double.NaN, 0.4, 0.8)]
    [InlineData(0.6, double.PositiveInfinity, 0.8)]
    [InlineData(0.6, 0.4, double.NaN)]
    public void EmergencyGoalkeeperWeightsRejectInvalidValues(double goalkeeping, double positioning, double ratingFactor)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new EmergencyGoalkeeperWeights(goalkeeping, positioning, ratingFactor));
    }

    [Fact]
    public void EmergencyGoalkeeperWeightsAcceptBoundaryValues()
    {
        var weights = new EmergencyGoalkeeperWeights(1.0, 0.0, 1.0);
        Assert.Equal(1.0, weights.GoalkeepingWeight);
        Assert.Equal(0.0, weights.PositioningWeight);
        Assert.Equal(1.0, weights.RatingFactor);
    }

    // ---------------------------------------------------------------- solver vs brute force

    [Fact]
    public void LexicographicSolverMatchesBruteForceOnRandomMatrices()
    {
        for (var iteration = 0; iteration < 500; iteration++)
        {
            var rng = new Pcg32(0xA55161UL, (ulong)iteration);
            var rows = rng.NextInt(1, 6);
            var columns = rng.NextInt(rows, 8);
            var leading = rng.NextInt(1, 4);
            var cost = new LexCost[rows, columns];
            for (var row = 0; row < rows; row++)
                for (var column = 0; column < columns; column++)
                {
                    // Random leading components (negative values included) followed by one rank component per row:
                    // the rank components make every assignment's total vector different, so the optimum is unique.
                    var components = new long[leading + rows];
                    for (var k = 0; k < leading; k++) components[k] = rng.NextInt(-3, 4);
                    components[leading + row] = column;
                    cost[row, column] = new LexCost(components);
                }

            var solved = LexicographicAssignment.Solve(cost);
            var (bestCost, bestAssignment) = BruteForce(cost, rows, columns, leading + rows);

            Assert.True(bestAssignment.SequenceEqual(solved),
                $"iteration {iteration} ({rows}x{columns}): expected [{string.Join(",", bestAssignment)}] got [{string.Join(",", solved)}]");
            var solvedCost = new long[leading + rows];
            for (var row = 0; row < rows; row++)
                for (var k = 0; k < solvedCost.Length; k++) solvedCost[k] += cost[row, solved[row]].Components[k];
            Assert.Equal(bestCost, solvedCost);
        }
    }

    [Fact]
    public void LexicographicSolverRejectsInvalidShapes()
    {
        Assert.Throws<ArgumentNullException>(() => LexicographicAssignment.Solve(null!));
        Assert.Throws<ArgumentException>(() => LexicographicAssignment.Solve(new LexCost[0, 0]));
        var tooManyRows = new LexCost[2, 1];
        tooManyRows[0, 0] = new LexCost(new long[1]);
        tooManyRows[1, 0] = new LexCost(new long[1]);
        Assert.Throws<ArgumentException>(() => LexicographicAssignment.Solve(tooManyRows));
    }

    private static (long[] Cost, int[] Assignment) BruteForce(LexCost[,] cost, int rows, int columns, int length)
    {
        long[]? bestCost = null;
        int[]? bestAssignment = null;
        var current = new int[rows];
        var used = new bool[columns];

        void Recurse(int row)
        {
            if (row == rows)
            {
                var total = new long[length];
                for (var r = 0; r < rows; r++)
                    for (var k = 0; k < length; k++) total[k] += cost[r, current[r]].Components[k];
                if (bestCost is null || LexCost.Compare(total, bestCost) < 0)
                {
                    bestCost = total;
                    bestAssignment = (int[])current.Clone();
                }
                return;
            }
            for (var column = 0; column < columns; column++)
            {
                if (used[column]) continue;
                used[column] = true;
                current[row] = column;
                Recurse(row + 1);
                used[column] = false;
            }
        }

        Recurse(0);
        return (bestCost!, bestAssignment!);
    }

    // ---------------------------------------------------------------- helpers

    private static void AssertInsufficient(LineupSelection selection, int available)
    {
        Assert.Equal(LineupSelectionStatus.InsufficientPlayers, selection.Status);
        Assert.Empty(selection.Decisions);
        Assert.Equal(LineupAlerts.InsufficientPlayersKey, selection.ReasonKey);
        Assert.Equal(available, selection.AvailablePlayerCount);
        Assert.Equal(11, selection.RequiredPlayerCount);
        Assert.Equal(0.0, selection.TotalScore);
    }

    // One natural player per 4-4-2 slot (ids s00..s10, slot order).
    private static List<LineupCandidate> NaturalEleven() =>
        FourFourTwo.Select((slot, index) => Make($"s{index:D2}", new[] { slot.Position })).ToList();

    private static string? ValidateOutcome(LineupSelection selection, IReadOnlyList<LineupCandidate> candidates)
    {
        var available = candidates.Where(candidate => !candidate.IsInjured && !candidate.IsSuspended).ToArray();
        if (selection.AvailablePlayerCount != available.Length || selection.RequiredPlayerCount != 11)
            return $"counts {selection.AvailablePlayerCount}/{selection.RequiredPlayerCount} (expected {available.Length}/11)";

        if (available.Length < 11)
        {
            if (selection.Status != LineupSelectionStatus.InsufficientPlayers) return $"status {selection.Status} with {available.Length} available";
            if (selection.Decisions.Count != 0) return "decisions present with insufficient players";
            if (selection.ReasonKey != LineupAlerts.InsufficientPlayersKey) return $"reason key {selection.ReasonKey}";
            return selection.TotalScore == 0.0 ? null : "non-zero total with insufficient players";
        }

        if (selection.Status != LineupSelectionStatus.Complete) return $"status {selection.Status} with {available.Length} available";
        if (selection.ReasonKey is not null) return $"unexpected reason key {selection.ReasonKey}";
        if (selection.Decisions.Count != 11) return $"expected 11 decisions, got {selection.Decisions.Count}";
        var ids = selection.Decisions.Select(decision => decision.PlayerId).ToArray();
        if (ids.Distinct(StringComparer.Ordinal).Count() != 11) return "duplicated player: " + string.Join(",", ids);
        var byId = candidates.ToDictionary(candidate => candidate.Player.Id, StringComparer.Ordinal);
        var nonNatural = 0;
        for (var index = 0; index < selection.Decisions.Count; index++)
        {
            var decision = selection.Decisions[index];
            if (decision.SlotIndex != index || decision.Slot != FourFourTwo[index]) return $"slot {index} out of order";
            if (!byId.TryGetValue(decision.PlayerId, out var candidate)) return $"unknown player {decision.PlayerId}";
            if (candidate.IsInjured || candidate.IsSuspended) return $"unavailable player {decision.PlayerId} selected";
            var natural = candidate.Player.Positions.Contains(decision.Slot.Position);
            if (natural != (decision.Kind == LineupAssignmentKind.Natural))
                return $"slot {index}: natural={natural} but kind={decision.Kind}";
            if (natural)
            {
                if (decision.IsAdapted || decision.IsEmergencyGoalkeeper || decision.AlertKey is not null)
                    return $"slot {index}: natural decision flagged or alerted";
            }
            else
            {
                nonNatural++;
                if (!(decision.IsAdapted || decision.IsEmergencyGoalkeeper)) return $"slot {index}: non-natural decision not flagged";
                var expectedKey = decision.IsEmergencyGoalkeeper ? LineupAlerts.EmergencyGoalkeeperKey : LineupAlerts.AdaptedPositionKey;
                if (decision.AlertKey != expectedKey) return $"slot {index}: alert key {decision.AlertKey ?? "null"}, expected {expectedKey}";
                if (decision.Familiarity is < 70 or > 100) return $"slot {index}: familiarity {decision.Familiarity} outside [70,100]";
            }
            if (decision.Slot.Position == Position.Goalkeeper &&
                !candidate.Player.Positions.Contains(Position.Goalkeeper) && !decision.IsEmergencyGoalkeeper)
                return $"outfield player {candidate.Player.Id} in goal without the emergency flag";
            if (decision.Slot.Position != Position.Goalkeeper && decision.IsEmergencyGoalkeeper)
                return $"slot {index}: emergency goalkeeper outside the goalkeeper slot";
        }

        var availableKeepers = available.Count(candidate => candidate.Player.Positions.Contains(Position.Goalkeeper));
        var emergencies = selection.Decisions.Count(decision => decision.IsEmergencyGoalkeeper);
        if (emergencies != (availableKeepers == 0 ? 1 : 0)) return $"emergency goalkeepers={emergencies} with availableGK={availableKeepers}";

        var expectedNonNatural = 11 - MaxNaturalMatching(candidates, FourFourTwo);
        if (nonNatural != expectedNonNatural) return $"non-natural={nonNatural}, minimum possible={expectedNonNatural}";

        var outfielders = available.Length - availableKeepers;
        var keepersInOutfield = selection.Decisions.Count(decision => decision.Kind == LineupAssignmentKind.AdaptedGoalkeeper);
        var expectedKeepersInOutfield = Math.Max(0, 10 - outfielders);
        if (keepersInOutfield != expectedKeepersInOutfield)
            return $"goalkeepers in outfield={keepersInOutfield}, expected {expectedKeepersInOutfield}";
        return null;
    }

    // Squad of 22-25 with 2-3 goalkeepers; each player draws injury/suspension independently
    // from situation-level rates, so some situations leave no eligible player for a slot.
    private static LineupCandidate[] GenerateSquad(Pcg32 rng)
    {
        var size = rng.NextInt(22, 26);
        var keepers = rng.NextInt(2, 4);
        var injuryRate = rng.NextDouble() * 0.35;
        var suspensionRate = rng.NextDouble() * 0.10;
        var squad = new LineupCandidate[size];
        for (var index = 0; index < size; index++)
        {
            Position[] positions;
            if (index < keepers) positions = new[] { Position.Goalkeeper };
            else
            {
                var primary = OutfieldPositions[(index - keepers) % OutfieldPositions.Length];
                var secondary = OutfieldPositions[rng.NextInt(0, OutfieldPositions.Length)];
                positions = rng.NextDouble() < 0.5 ? new[] { primary, secondary } : new[] { primary };
            }
            var familiarity = positions.Distinct().ToDictionary(position => position, _ => rng.NextInt(70, 101));
            var player = CreatePlayer($"p{index:D2}", positions, rng);
            var injured = rng.NextDouble() < injuryRate;
            var suspended = rng.NextDouble() < suspensionRate;
            squad[index] = new LineupCandidate(player, rng.NextInt(0, 101), rng.NextInt(0, 101), rng.NextInt(0, 101),
                familiarity, suspended, injured);
        }
        return squad;
    }

    private static Player CreatePlayer(string id, IReadOnlyList<Position> positions, Pcg32 rng)
    {
        var attributes = Enum.GetValues<PlayerAttribute>().ToDictionary(attribute => attribute, _ => rng.NextInt(30, 91));
        var hidden = Enum.GetValues<HiddenAttribute>().ToDictionary(attribute => attribute, _ => 50);
        return new Player(id, attributes, hidden, 24, "Lumenian", positions, null);
    }

    private static LineupCandidate Candidate(string id, Position[] positions, int attribute = 60,
        IReadOnlyDictionary<Position, int>? familiarity = null) =>
        Make(id, positions, attribute, familiarity: familiarity);

    // FIT 90, MOR 50, load 10 unless stated; every attribute equals "attribute" except the given overrides.
    private static LineupCandidate Make(string id, Position[] positions, int attribute = 60,
        Dictionary<PlayerAttribute, int>? overrides = null, IReadOnlyDictionary<Position, int>? familiarity = null,
        bool injured = false, bool suspended = false)
    {
        var attributes = Enum.GetValues<PlayerAttribute>().ToDictionary(item => item,
            item => overrides is not null && overrides.TryGetValue(item, out var value) ? value : attribute);
        var hidden = Enum.GetValues<HiddenAttribute>().ToDictionary(item => item, _ => 50);
        return new LineupCandidate(new Player(id, attributes, hidden, 24, "Lumenian", positions, null),
            90, 50, 10, familiarity ?? positions.Distinct().ToDictionary(position => position, _ => 100), suspended, injured);
    }

    private string Outcome(IReadOnlyList<LineupCandidate> candidates) => Signature(_selector.Select(candidates, FourFourTwo));

    // Test oracle (Kuhn augmenting paths): size of the maximum matching of available players to slots they naturally play.
    private static int MaxNaturalMatching(IReadOnlyList<LineupCandidate> candidates, IReadOnlyList<LineupSlot> slots)
    {
        var available = candidates.Where(candidate => !candidate.IsInjured && !candidate.IsSuspended).ToArray();
        var owner = new int[available.Length];
        Array.Fill(owner, -1);
        bool TryAssign(int slot, bool[] visited)
        {
            for (var player = 0; player < available.Length; player++)
            {
                if (visited[player] || !available[player].Player.Positions.Contains(slots[slot].Position)) continue;
                visited[player] = true;
                if (owner[player] < 0 || TryAssign(owner[player], visited)) { owner[player] = slot; return true; }
            }
            return false;
        }
        return Enumerable.Range(0, slots.Count).Count(slot => TryAssign(slot, new bool[available.Length]));
    }

    private static bool HasValidAssignment(IReadOnlyList<LineupCandidate> candidates, IReadOnlyList<LineupSlot> slots) =>
        MaxNaturalMatching(candidates, slots) == slots.Count;

    private static string Signature(LineupSelection selection) =>
        $"{selection.Status}|" + string.Join(";", selection.Decisions.Select(decision =>
            $"{decision.SlotIndex}:{decision.PlayerId}:{decision.Kind}:{decision.TotalScore:R}"));

    private static string Describe(IReadOnlyList<LineupCandidate> candidates)
    {
        var available = candidates.Where(candidate => !candidate.IsInjured && !candidate.IsSuspended).ToArray();
        return $"squad={candidates.Count}, available={available.Length}, availableGK=" +
               available.Count(candidate => candidate.Player.Positions.Contains(Position.Goalkeeper));
    }
}
