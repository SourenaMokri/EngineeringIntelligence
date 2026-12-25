namespace EngineeringIntelligence.AI.Core;

public sealed class NoEligibleModelException(
    string message) : Exception(message);
