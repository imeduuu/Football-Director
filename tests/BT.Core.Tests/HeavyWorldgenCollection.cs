using Xunit;

namespace BT.Core.Tests;

/// <summary>
/// CPU-heavy worldgen tests run in this non-parallel collection, after the parallel collections finish,
/// so they do not starve timing-sensitive tests (such as the concurrent SQLite closure) of CPU or pool threads.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class HeavyWorldgenCollection
{
    public const string Name = "Heavy worldgen";
}
