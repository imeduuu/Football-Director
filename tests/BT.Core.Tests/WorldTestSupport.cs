using System;
using System.IO;
using BT.Core.Domain;

namespace BT.Core.Tests;

/// <summary>Loads the production worldgen inputs from the test output directory and generates worlds from them.</summary>
internal static class WorldTestSupport
{
    private static readonly Lazy<ClubPool> ClubPool = new(() => Domain.ClubPool.Load(Path.Combine(AppContext.BaseDirectory, "data", "clubs", "lumenia.v1.json")));
    private static readonly Lazy<NamePool> NamePool = new(() => Domain.NamePool.Load(Path.Combine(AppContext.BaseDirectory, "data", "names", "lumenia.v2.json")));
    private static readonly Lazy<string> ParamsJson = new(() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "config", "params.json")));

    public static string ProductionParamsJson => ParamsJson.Value;

    public static ParamsConfig ProductionParams => ParamsConfig.LoadJson(ParamsJson.Value);

    /// <summary>Generates a world with the production parameters and pools, optionally with other parameter JSON.</summary>
    public static GeneratedWorld Generate(int clubs, ulong seed, string? paramsJson = null)
    {
        var parameters = ParamsConfig.LoadJson(paramsJson ?? ParamsJson.Value);
        var roles = RoleProfiles.Load(Path.Combine(AppContext.BaseDirectory, "config", "roles.json"));
        return new WorldGenerator(seed, parameters.WorldGeneration.GeneratorVersion)
            .Generate(clubs, parameters, roles, ClubPool.Value, NamePool.Value);
    }
}
