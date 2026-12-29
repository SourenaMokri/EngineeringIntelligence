namespace EngineeringIntelligence.Application;

public static class EngineeringAnalysisValidator
{
    public static Dictionary<string, string[]> Validate(EngineeringAnalysisRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Transcript))
            errors["transcript"] = ["Transcript is required."];
        else if (request.Transcript.Length > 50_000)
            errors["transcript"] = ["Transcript exceeds the maximum allowed length."];
        if (!Enum.IsDefined(request.Mode))
            errors["mode"] = ["Unsupported analysis mode."];
        return errors;
    }
}
