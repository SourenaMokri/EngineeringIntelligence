namespace EngineeringIntelligence.Api.Services;

public sealed class NoEligibleModelException(
    string message) : Exception(message);
