using System.Globalization;
using EngineeringIntelligence.Api.Contracts;

namespace EngineeringIntelligence.Api.Services;

public sealed class MeetingSummaryValidator
{
    public IReadOnlyList<string> Validate(
        StructuredMeetingSummary result)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(result.Summary))
        {
            errors.Add("Summary cannot be empty.");
        }

        if (result.Decisions.Any(string.IsNullOrWhiteSpace))
        {
            errors.Add("Decisions cannot contain empty values.");
        }

        if (result.Risks.Any(string.IsNullOrWhiteSpace))
        {
            errors.Add("Risks cannot contain empty values.");
        }

        for (var i = 0; i < result.ActionItems.Count; i++)
        {
            var item = result.ActionItems[i];

            if (item is null)
            {
                errors.Add($"Action item {i} cannot be null.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(item.Description))
            {
                errors.Add(
                    $"Action item {i} requires a description.");
            }

            if (item.Owner is not null &&
                string.IsNullOrWhiteSpace(item.Owner))
            {
                errors.Add(
                    $"Action item {i} owner must be a name or null.");
            }

            if (item.DueDate is not null &&
                !DateOnly.TryParseExact(
                    item.DueDate,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out _))
            {
                errors.Add(
                    $"Action item {i} has an invalid due date.");
            }
        }

        return errors;
    }
}
