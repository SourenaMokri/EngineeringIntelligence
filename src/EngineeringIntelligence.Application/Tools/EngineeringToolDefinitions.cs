using System.Text.Json;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public static class EngineeringToolDefinitions
{
    public static IReadOnlyList<ModelToolDefinition> Create()
    {
        return [
                CreateTool(
                    "get_service_status",
                    """
                    Retrieves the current health, error rate,
                    latency, instance availability and active
                    incident of an engineering service.

                    Use this tool when the user asks about
                    service health, availability or performance.
                    """,
                    "serviceName",
                    "The service name, for example payment-service."
                ),

                CreateTool(
                    "get_recent_deployments",
                    """
                    Retrieves recent deployments for a service,
                    including deployment timestamps, versions
                    and descriptions of changes.

                    Use this tool when investigating recent
                    releases or possible deployment-related issues.
                    """,
                    "serviceName",
                    "The service name, for example payment-service."
                ),

                CreateTool(
                    "get_incident_details",
                    """
                    Retrieves details of an engineering incident,
                    including severity, status, affected service,
                    description and root cause.

                    Use this tool when the user asks about an
                    incident or when a relevant incident ID
                    has been returned by another tool.
                    """,
                    "incidentId",
                    "The incident identifier, for example INC-1001."
                )
        ];
    }

    private static ModelToolDefinition CreateTool(
        string name, string description, string parameterName, string parameterDescription)
        => new(name, description, JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties = new Dictionary<string, object>
            {
                [parameterName] = new { type = "string", description = parameterDescription }
            },
            required = new[] { parameterName }
        }));
}
