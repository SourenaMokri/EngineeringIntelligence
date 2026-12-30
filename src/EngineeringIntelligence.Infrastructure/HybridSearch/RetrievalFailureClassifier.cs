using EngineeringIntelligence.AI.Core;
using Npgsql;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace EngineeringIntelligence.Infrastructure;

internal static class RetrievalFailureClassifier
{
    internal static bool IsExpected(Exception exception) => exception switch
    {
        AiProviderException provider => provider.Failure is AiProviderFailure.Throttled or AiProviderFailure.Unavailable or AiProviderFailure.InvalidResponse,
        PostgresException postgres => postgres.SqlState.StartsWith("08", StringComparison.Ordinal)
            || postgres.SqlState.StartsWith("53", StringComparison.Ordinal)
            || postgres.SqlState is "57P01" or "57P02" or "57P03" or "57014" or "40001" or "40P01",
        NpgsqlException npgsql => npgsql.IsTransient,
        TimeoutException or AiCapacityExceededException or TimeoutRejectedException or BrokenCircuitException => true,
        _ => false
    };
}
