using Anastasya.Metaheuristics.Experiments.Execution;

namespace Anastasya.Metaheuristics.Tests.Experiments;

public sealed class ExperimentOutputContractTests
{
    [Xunit.Fact]
    public void RunAsyncReturnsTaskWithoutAnInMemoryResult()
    {
        var method = typeof(ExperimentRunner).GetMethod(nameof(ExperimentRunner.RunAsync));

        Xunit.Assert.NotNull(method);
        Xunit.Assert.Equal(typeof(Task), method!.ReturnType);
    }
}
