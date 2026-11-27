using NUnit.Framework;

namespace SplatCollision.Tests
{
    public sealed class SvoDifferentialTests
    {
        [Test] public void OptimizedQueriesMatchScalarOnDeepSparsePeriodicAndBoundaryCases() => SvoDifferentialCases.Run();
    }
}
