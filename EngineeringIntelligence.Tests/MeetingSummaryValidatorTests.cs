using EngineeringIntelligence.Api.Contracts;
using EngineeringIntelligence.Api.Services;
using Xunit;

namespace EngineeringIntelligence.Tests;

public sealed class MeetingSummaryValidatorTests
{
    private readonly MeetingSummaryValidator _validator = new();

    [Fact]
    public void Validate_ValidSummary_ReturnsNoErrors()
    {
        var summary = new StructuredMeetingSummary(
            "Deployment meeting",
            [],
            [
                new MeetingActionItem(
                    "Investigate timeout",
                    "David",
                    "2027-01-12")
            ],
            []);

        var errors = _validator.Validate(summary);

        Assert.Empty(errors);
    }

    [Fact]
    public void Validate_InvalidDate_ReturnsError()
    {
        var summary = new StructuredMeetingSummary(
            "Deployment meeting",
            [],
            [
                new MeetingActionItem(
                    "Investigate timeout",
                    "David",
                    "Tomorrow")
            ],
            []);

        var errors = _validator.Validate(summary);

        Assert.Single(errors);
    }

    [Fact]
    public void Validate_EmptySummary_ReturnsError()
    {
        var summary = new StructuredMeetingSummary(
            "",
            [],
            [],
            []);

        var errors = _validator.Validate(summary);

        Assert.Single(errors);
    }

    [Fact]
    public void Validate_NullOwner_IsAllowed()
    {
        var summary = new StructuredMeetingSummary(
            "Deployment meeting",
            [],
            [
                new MeetingActionItem(
                    "Investigate timeout",
                    null,
                    null)
            ],
            []);

        var errors = _validator.Validate(summary);

        Assert.Empty(errors);
    }
}
