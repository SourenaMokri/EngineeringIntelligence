using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class RetrievalQualityGatesOptionsTests
{
    private static ServiceProvider Provider(string recall = "0.80")
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RetrievalQualityGates:MinimumRecall"] = recall,
            ["RetrievalQualityGates:MinimumMrr"] = "0.75",
            ["RetrievalQualityGates:MinimumNdcg"] = "0.80",
            ["RetrievalQualityGates:MaximumP95LatencyMs"] = "500",
            ["RetrievalQualityGates:MaximumNdcgRegression"] = "0.03",
            ["RetrievalEvaluation:QualityGates:MinimumRecall"] = "0.1"
        }).Build();
        return new ServiceCollection().AddSingleton<IConfiguration>(configuration).AddApplication().BuildServiceProvider();
    }

    [Fact]
    public void TopLevelSection_BindsInitPropertiesAndIsUsedByEvaluation()
    {
        using var provider = Provider();
        var gates = provider.GetRequiredService<IOptions<RetrievalQualityGates>>().Value;
        Assert.Equal(0.80, gates.MinimumRecall);
        Assert.Equal(0.75, gates.MinimumMrr);
        Assert.Equal(0.80, gates.MinimumNdcg);
        Assert.Equal(500, gates.MaximumP95LatencyMs);
        Assert.Equal(0.03, gates.MaximumNdcgRegression);
        Assert.Same(gates, provider.GetRequiredService<IOptions<RetrievalEvaluationOptions>>().Value.QualityGates);
    }

    [Fact]
    public void InvalidTopLevelThreshold_IsRejected()
    {
        using var provider = Provider("1.1");
        Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<RetrievalEvaluationOptions>>().Value);
    }

    [Fact]
    public void ConfiguredThresholds_EnforceQualityAndLatencyLimits()
    {
        using var provider = Provider();
        var gates = provider.GetRequiredService<IOptions<RetrievalQualityGates>>().Value;
        var report = new EvaluationReport("semantic", 3, 1, new(1, 0.79, 1, 0.74, 0.79, 250, 501), []);
        var result = RetrievalQualityGateEvaluator.Evaluate(report, gates);
        Assert.Equal(new[] { "MinimumRecall", "MinimumMrr", "MinimumNdcg", "MaximumP95LatencyMs" }, result.Failures);
        Assert.False(result.Passed);
    }
}
