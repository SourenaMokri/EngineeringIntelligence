namespace EngineeringIntelligence.Infrastructure;

public sealed class EngineeringTools
{
    public object GetServiceStatus(string serviceName)
    {
        return serviceName.Trim().ToLowerInvariant() switch
        {
            "payment-service" => new
            {
                ServiceName = "payment-service",
                Status = "Degraded",
                ErrorRatePercentage = 12.4,
                AverageLatencyMs = 1850,
                ActiveInstances = 4,
                TotalInstances = 6,
                ActiveIncident = "INC-1001"
            },

            "order-service" => new
            {
                ServiceName = "order-service",
                Status = "Healthy",
                ErrorRatePercentage = 0.1,
                AverageLatencyMs = 120,
                ActiveInstances = 6,
                TotalInstances = 6,
                ActiveIncident = (string?)null
            },

            "inventory-service" => new
            {
                ServiceName = "inventory-service",
                Status = "Healthy",
                ErrorRatePercentage = 0.2,
                AverageLatencyMs = 95,
                ActiveInstances = 3,
                TotalInstances = 3,
                ActiveIncident = (string?)null
            },

            _ => new
            {
                Found = false,
                Message = "Service does not exist."
            }
        };
    }

    public object GetRecentDeployments(string serviceName)
    {
        return serviceName.Trim().ToLowerInvariant() switch
        {
            "payment-service" => new
            {
                ServiceName = "payment-service",
                Deployments = new[]
                {
                    new
                    {
                        Version = "2.4.1",
                        DeployedAt = "2026-12-24T09:30:00Z",
                        Status = "Successful",
                        Changes = "Updated database connection pooling"
                    },
                    new
                    {
                        Version = "2.4.0",
                        DeployedAt = "2026-12-22T08:00:00Z",
                        Status = "Successful",
                        Changes = "Added payment retry functionality"
                    }
                }
            },

            "order-service" => new
            {
                ServiceName = "order-service",
                Deployments = new[]
                {
                    new
                    {
                        Version = "3.1.0",
                        DeployedAt = "2026-12-23T10:00:00Z",
                        Status = "Successful",
                        Changes = "Improved order validation"
                    }
                }
            },

            "inventory-service" => new
            {
                ServiceName = "inventory-service",
                Deployments = Array.Empty<object>()
            },

            _ => new
            {
                Found = false,
                Message = "Service does not exist."
            }
        };
    }

    public object GetIncidentDetails(string incidentId)
    {
        return incidentId.Trim().ToUpperInvariant() switch
        {
            "INC-1001" => new
            {
                IncidentId = "INC-1001",
                Title = "Elevated payment failures",
                Severity = "P1",
                Status = "Investigating",
                AffectedService = "payment-service",
                StartedAt = "2026-12-24T09:45:00Z",
                Description =
                    "Database connection timeouts increased.",
                AssignedTeam = "Payments Engineering",
                RootCause = "Not confirmed"
            },

            "INC-1002" => new
            {
                IncidentId = "INC-1002",
                Title = "Inventory synchronisation delay",
                Severity = "P3",
                Status = "Resolved",
                AffectedService = "inventory-service",
                StartedAt = "2026-12-20T07:00:00Z",
                Description =
                    "Delayed processing of inventory events.",
                AssignedTeam = "Inventory Engineering",
                RootCause = "Consumer processing backlog"
            },

            _ => new
            {
                Found = false,
                Message = "Incident does not exist."
            }
        };
    }
}
