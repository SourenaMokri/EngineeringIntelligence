namespace EngineeringIntelligence.AI.Core;

public sealed class InvalidMetadataException() : Exception(
    "Metadata values must be nonblank and at most 100 characters, with at most 20 tags/canonical error codes and a source of at most 1000 characters.");
