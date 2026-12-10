using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using BT.Core;
using Xunit;

namespace BT.Core.Tests;

public sealed class LocalizationTests
{
    [Fact]
    public void SpanishCatalogSupportsKeysVariablesPluralAndCultureFormatting()
    {
        var catalogPath = Path.Combine(FindRepositoryRoot(), "data", "i18n");
        var localizer = JsonLocalizer.Load("es-CL", catalogPath, "es");

        Assert.Equal("Presión alta", localizer.Get("ui.tactics.pressure.high"));
        Assert.Equal("Hola, Ana", localizer.Get("ui.welcome", new Dictionary<string, object?> { ["name"] = "Ana" }));
        Assert.Equal("2 jugadores", localizer.Plural("ui.players", 2));
        Assert.Contains("1.234", localizer.FormatNumber(1234));
        Assert.Contains("CLP", localizer.FormatCurrency(1234, "CLP"));
        Assert.Equal(new DateTime(2026, 11, 23).ToString("d", localizer.Culture), localizer.FormatDate(new DateTime(2026, 11, 23)));
    }

    [Fact]
    public void TacticalTensionAlertKeysResolveInSpanishCatalog()
    {
        var localizer = JsonLocalizer.Load("es-CL", Path.Combine(FindRepositoryRoot(), "data", "i18n"), "es");

        Assert.Equal("Tensión táctica: I1 — gegenpressing con línea muy atrás.", localizer.Get(BT.Core.Sim.TacticalTension.I1AlertKey));
        Assert.Equal("Tensión táctica: I2 — línea adelantada con bloque bajo.", localizer.Get(BT.Core.Sim.TacticalTension.I2AlertKey));
    }

    [Fact]
    public void LineupAlertKeysResolveInSpanishCatalog()
    {
        var localizer = JsonLocalizer.Load("es-CL", Path.Combine(FindRepositoryRoot(), "data", "i18n"), "es");

        Assert.Equal("Jugador adaptado fuera de su posición natural: juega con menor familiaridad.", localizer.Get(BT.Core.Sim.LineupAlerts.AdaptedPositionKey));
        Assert.Equal("Portero de emergencia: un jugador de campo ocupa la portería con penalización.", localizer.Get(BT.Core.Sim.LineupAlerts.EmergencyGoalkeeperKey));
        Assert.Equal("No hay suficientes jugadores disponibles para formar el once.", localizer.Get(BT.Core.Sim.LineupAlerts.InsufficientPlayersKey));
    }

    [Fact]
    public void TacticalAiReasonKeysResolveInSpanishCatalogWithNumericVariables()
    {
        var localizer = JsonLocalizer.Load("es-CL", Path.Combine(FindRepositoryRoot(), "data", "i18n"), "es");
        string Resolve(BT.Core.Sim.MatchExplanatoryFactor reason) => localizer.Get(reason.Key, reason.Variables);
        var parameters = ParamsConfig.Load(Path.Combine(AppContext.BaseDirectory, "config", "params.json")).TacticalAi;
        var formations = BT.Core.Domain.FormationCatalog.Load(Path.Combine(AppContext.BaseDirectory, "config", "formations.json"));
        var planner = new BT.Core.Sim.TacticalDecisionPlanner(parameters);
        var unlocked = new[] { formations["4-4-2"], formations["4-3-3"] };

        var best = planner.ChooseFormation(unlocked, new Dictionary<string, double> { ["4-3-3"] = 72.5 }, Array.Empty<string>());
        Assert.Equal("Formación 4-3-3: mayor adecuación de plantilla (72,5) entre las desbloqueadas.", Resolve(best.Reason));
        var tie = new Dictionary<string, double> { ["4-4-2"] = 70, ["4-3-3"] = 70 };
        Assert.Equal("Formación 4-4-2: empatada en adecuación de plantilla (70); desempate por preferencia del entrenador.",
            Resolve(planner.ChooseFormation(unlocked, tie, new[] { "4-4-2" }).Reason));
        Assert.Equal("Formación 4-3-3: empatada en adecuación de plantilla (70); desempate estable por código de formación.",
            Resolve(planner.ChooseFormation(unlocked, tie, Array.Empty<string>()).Reason));

        var initial = new BT.Core.Sim.MatchTactics("4-4-2", BT.Core.Sim.TacticalMentality.Balanced, BT.Core.Sim.PassingStyle.Mixed,
            BT.Core.Sim.PressingStyle.Medium, BT.Core.Sim.DefensiveLine.Normal, BT.Core.Sim.TeamWidth.Normal);
        var losing = planner.PlanReactions(initial, 50, new BT.Core.Sim.MatchScore(0, 1), new BT.Core.Sim.MatchScore(0, 1), true);
        Assert.Equal("Minuto 60: va perdiendo; el perfil de agresividad 50/100 aumenta mentalidad y presión.", Resolve(losing[0].Reason));
        var winning = planner.PlanReactions(initial, 50, new BT.Core.Sim.MatchScore(1, 0), new BT.Core.Sim.MatchScore(1, 0), true);
        Assert.Equal("Minuto 75: va ganando; el perfil prudente (agresividad 50/100) reduce presión y protege espacios.", Resolve(winning[1].Reason));
    }

    [Fact]
    public void InitialTacticsReasonKeysResolveInSpanishCatalogWithNumericVariables()
    {
        var localizer = JsonLocalizer.Load("es-CL", Path.Combine(FindRepositoryRoot(), "data", "i18n"), "es");
        var parameters = ParamsConfig.Load(Path.Combine(AppContext.BaseDirectory, "config", "params.json")).TacticalAi;
        var planner = new BT.Core.Sim.TacticalDecisionPlanner(parameters);

        var home = planner.ChooseInitialTactics("4-4-2", 50, 40, true, 8.5).Reason;
        Assert.Equal("tactics.ai.initial.home", home.Key);
        Assert.Equal("Táctica inicial en casa: agresividad 50/100, directividad 40/100 y diferencia de OVR 8,5.",
            localizer.Get(home.Key, home.Variables));
        var away = planner.ChooseInitialTactics("4-4-2", 70, 30, false, -3.5).Reason;
        Assert.Equal("tactics.ai.initial.away", away.Key);
        Assert.Equal("Táctica inicial fuera de casa: agresividad 70/100, directividad 30/100 y diferencia de OVR -3,5.",
            localizer.Get(away.Key, away.Variables));
    }

    [Fact]
    public void UiCodeDoesNotContainVisibleHardCodedLiterals()
    {
        var sourceRoot = Path.Combine(FindRepositoryRoot(), "src");
        var violations = Directory.GetFiles(sourceRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .SelectMany(path => File.ReadLines(path).Select((line, index) => (path, line, lineNumber: index + 1)))
            .Where(item => ContainsUiLiteral(item.line))
            .Select(item => $"{item.path}:{item.lineNumber}: {item.line.Trim()}")
            .ToArray();

        Assert.True(violations.Length == 0, "Hard-coded UI literals found:\n" + string.Join("\n", violations));
    }

    [Fact]
    public void UiLiteralDetectorFindsCommonUiSinksButAllowsLocalizationKeys()
    {
        Assert.True(ContainsUiLiteral("button.Text = \"Play\";"));
        Assert.True(ContainsUiLiteral("view.SetLabel(\"Team\");"));
        Assert.False(ContainsUiLiteral("var key = \"ui.tactics.pressure.high\";"));
    }

    private static bool ContainsUiLiteral(string line) => Regex.IsMatch(line,
        @"\b(?:Text|Label|Caption|Title|Placeholder|Tooltip|ButtonText)\s*=\s*""[^""]+""|\.Set(?:Text|Label|Caption|Title)\s*\(\s*""[^""]+""|\b(?:Button|MenuItem|Dialog)\s*\(\s*""[^""]+""",
        RegexOptions.CultureInvariant);

    [Fact]
    public void PluralizationUsesLocaleRulesAndAllowsExplicitZeroForm()
    {
        const string catalog = "{\"items\":{\"one\":\"one {count}\",\"few\":\"few {count}\",\"many\":\"many {count}\",\"other\":\"other {count}\"}}";
        var russian = JsonLocalizer.LoadJson("ru", catalog);
        Assert.Equal("one 21", russian.Plural("items", 21));
        Assert.Equal("few 4", russian.Plural("items", 4));
        Assert.Equal("many 12", russian.Plural("items", 12));
        Assert.Equal("other 1,5", russian.Plural("items", 1.5m));

        var french = JsonLocalizer.LoadJson("fr", catalog);
        Assert.Equal("one 0", french.Plural("items", 0));

        const string zeroCatalog = "{\"items\":{\"zero\":\"none\",\"one\":\"one\",\"other\":\"other\"}}";
        Assert.Equal("none", JsonLocalizer.LoadJson("fr", zeroCatalog).Plural("items", 0));
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "BoardroomTouchline.sln"))) directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Could not locate the repository root.");
    }
}
