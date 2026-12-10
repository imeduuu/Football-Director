using System;

namespace BT.Core.Sim;

/// <summary>Daily injury exposure with the applied difficulty multiplier available to the UI.</summary>
public sealed class DailyInjuryRisk
{
    private DailyInjuryRisk(double probability, double difficultyMultiplier, double lesMultiplier,
        double historyMultiplier)
    {
        Probability = probability;
        DifficultyMultiplier = difficultyMultiplier;
        LesMultiplier = lesMultiplier;
        HistoryMultiplier = historyMultiplier;
    }

    /// <summary>Probability in [0, injuries.maxDailyProbability]; never certain.</summary>
    public double Probability { get; }
    /// <summary>Public difficulty setting applied to this player's risk.</summary>
    public double DifficultyMultiplier { get; }
    public double LesMultiplier { get; }
    /// <summary>Injury-history multiplier applied (GDD 22.1); neutral 1.0 until E12 supplies it.</summary>
    public double HistoryMultiplier { get; }

    public static DailyInjuryRisk Calculate(InjuryParams parameters, double baseRisk, double loadMultiplier,
        double fatigueMultiplier, double contactMultiplier, int injuryProneness,
        double difficultyMultiplier, double historyMultiplier = 1.0)
    {
        if (parameters is null) throw new ArgumentNullException(nameof(parameters));
        ValidateFactor(baseRisk, nameof(baseRisk));
        ValidateFactor(loadMultiplier, nameof(loadMultiplier));
        ValidateFactor(fatigueMultiplier, nameof(fatigueMultiplier));
        ValidateFactor(contactMultiplier, nameof(contactMultiplier));
        if (injuryProneness is < 1 or > 99) throw new ArgumentOutOfRangeException(nameof(injuryProneness));
        if (!double.IsFinite(difficultyMultiplier) || difficultyMultiplier <= 0)
            throw new ArgumentOutOfRangeException(nameof(difficultyMultiplier));
        ValidateFactor(historyMultiplier, nameof(historyMultiplier));

        // LES is bounded around neutral, preventing hidden susceptibility from dominating.
        var lesMultiplier = 1.0 + (injuryProneness - parameters.LesNeutral) * parameters.LesSlopePerPoint;
        if (lesMultiplier < parameters.LesMultiplierMinimum) lesMultiplier = parameters.LesMultiplierMinimum;
        if (lesMultiplier > parameters.LesMultiplierMaximum) lesMultiplier = parameters.LesMultiplierMaximum;
        var probability = baseRisk * loadMultiplier * fatigueMultiplier * contactMultiplier * lesMultiplier * difficultyMultiplier * historyMultiplier;
        // A finite-input product can still overflow to Infinity, and Infinity x 0 gives NaN: neither escapes the cap.
        if (!double.IsFinite(probability)) probability = parameters.MaxDailyProbability;
        if (probability < 0) probability = 0;
        if (probability > parameters.MaxDailyProbability) probability = parameters.MaxDailyProbability;
        return new DailyInjuryRisk(probability, difficultyMultiplier, lesMultiplier, historyMultiplier);
    }

    /// <summary>
    /// GDD 22.1 fatigue multiplier from FIT: 1 + max(0, threshold - FIT) * slope. Pure; provisional parameters.
    /// </summary>
    public static double FatigueMultiplier(InjuryParams parameters, double fitness)
    {
        if (parameters is null) throw new ArgumentNullException(nameof(parameters));
        // 0-100 is the FIT scale.
        if (!double.IsFinite(fitness) || fitness < 0 || fitness > 100) throw new ArgumentOutOfRangeException(nameof(fitness));
        var deficit = parameters.FatigueThreshold - fitness;
        return 1.0 + (deficit > 0 ? deficit : 0.0) * parameters.FatigueSlopePerPoint;
    }

    private static void ValidateFactor(double value, string name)
    {
        if (!double.IsFinite(value) || value < 0) throw new ArgumentOutOfRangeException(name);
    }
}
