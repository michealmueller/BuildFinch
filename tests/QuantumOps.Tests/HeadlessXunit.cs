using System.Runtime.CompilerServices;
using Xunit.Sdk;
using Xunit.v3;

// Avalonia 11's packaged xUnit adapter requires xUnit v2. Keep the same attributes
// until we can use the v3 adapter that ships with Avalonia 12.
namespace Avalonia.Headless.XUnit;

[XunitTestCaseDiscoverer(typeof(HeadlessDiscoverer))]
public sealed class AvaloniaFactAttribute([CallerFilePath] string? sourceFilePath = null,
    [CallerLineNumber] int sourceLineNumber = 0) : FactAttribute(sourceFilePath, sourceLineNumber);

[XunitTestCaseDiscoverer(typeof(HeadlessDiscoverer))]
public sealed class AvaloniaTheoryAttribute([CallerFilePath] string? sourceFilePath = null,
    [CallerLineNumber] int sourceLineNumber = 0) : TheoryAttribute(sourceFilePath, sourceLineNumber);

public sealed class HeadlessDiscoverer : IXunitTestCaseDiscoverer
{
    public async ValueTask<IReadOnlyCollection<IXunitTestCase>> Discover(
        ITestFrameworkDiscoveryOptions options, IXunitTestMethod method, IFactAttribute attribute)
    {
        IXunitTestCaseDiscoverer discoverer = attribute is ITheoryAttribute
            ? new TheoryDiscoverer() : new FactDiscoverer();
        var cases = await discoverer.Discover(options, method, attribute);
        return cases.Select<IXunitTestCase, IXunitTestCase>(test => test switch
        {
            ExecutionErrorTestCase => test,
            XunitDelayEnumeratedTheoryTestCase theory => new HeadlessTheory(theory),
            XunitTestCase row => new HeadlessCase(row),
            _ => test
        }).ToArray();
    }
}

// Let xUnit handle discovery, fixtures and reporting. Only move execution onto
// Avalonia's dispatcher, with a fresh application scope for each invocation.
public interface IHeadlessCase : ISelfExecutingXunitTestCase
{
    async ValueTask<RunSummary> ISelfExecutingXunitTestCase.Run(ExplicitOption explicitOption,
        IMessageBus messageBus, object?[] constructorArguments, ExceptionAggregator aggregator,
        CancellationTokenSource cancellation, ParallelMode parallelMode, ExecutionScheduler scheduler,
        FixtureMappingManager methodFixtures)
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(IHeadlessCase).Assembly);
        return await session.Dispatch<RunSummary>(() => XunitRunnerHelper.RunXunitTestCase(
            this, messageBus, cancellation, parallelMode, scheduler, aggregator, explicitOption,
            constructorArguments, methodFixtures).AsTask(), cancellation.Token);
    }
}

public sealed class HeadlessCase : XunitTestCase, IHeadlessCase
{
    [Obsolete("For xUnit deserialization only")]
    public HeadlessCase() { }

    public HeadlessCase(XunitTestCase test) : base(test.TestMethod, test.TestCaseDisplayName,
        test.UniqueID, test.Explicit, test.TestLabel, test.DisableParallelization, test.SkipExceptions,
        test.SkipReason, test.SkipType, test.SkipUnless, test.SkipWhen, test.Traits,
        test.TestMethodArguments, test.SourceFilePath, test.SourceLineNumber, test.Timeout) { }
}

public sealed class HeadlessTheory : XunitDelayEnumeratedTheoryTestCase, IHeadlessCase
{
    [Obsolete("For xUnit deserialization only")]
    public HeadlessTheory() { }

    public HeadlessTheory(XunitDelayEnumeratedTheoryTestCase test) : base(test.TestMethod,
        test.TestCaseDisplayName, test.UniqueID, test.Explicit, test.SkipTestWithoutData,
        test.SkipExceptions, test.SkipReason, test.SkipType, test.SkipUnless, test.SkipWhen,
        test.Traits, test.SourceFilePath, test.SourceLineNumber, test.Timeout) { }
}
