namespace EngineeringIntelligence.AI.Core;

public sealed class InvalidMetadataException() : Exception(
    "Metadata values must be nonblank, at most 100 characters, with at most 20 nonblank tags.");
