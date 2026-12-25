using EngineeringIntelligence.Application;

namespace EngineeringIntelligence.Tests;

public sealed class EngineeringAnalysisValidatorTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(50_000)]
    public void Validate_AllowsValidTranscriptIncludingMaximumLength(int length)
        => Assert.Empty(EngineeringAnalysisValidator.Validate(new EngineeringAnalysisRequest(new string('x', length))));

    [Theory]
    [InlineData(null, "Transcript is required.")]
    [InlineData("", "Transcript is required.")]
    [InlineData(" ", "Transcript is required.")]
    public void Validate_ReportsMissingTranscript(string? transcript, string expected)
    {
        var errors = EngineeringAnalysisValidator.Validate(new EngineeringAnalysisRequest(transcript!));
        Assert.Equal(new[] { expected }, errors["transcript"]);
    }

    [Fact]
    public void Validate_ReportsBothLengthAndModeErrors()
    {
        var errors = EngineeringAnalysisValidator.Validate(new EngineeringAnalysisRequest(new string('x', 50_001), (AnalysisMode)99));
        Assert.Equal(2, errors.Count);
        Assert.Equal(new[] { "Transcript exceeds the maximum allowed length." }, errors["transcript"]);
        Assert.Equal(new[] { "Unsupported analysis mode." }, errors["mode"]);
    }
}
