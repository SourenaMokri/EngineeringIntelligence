namespace EngineeringIntelligence.Application;

public interface IRagContextBuilder
{
    RagContext Build(IReadOnlyList<RagEvidence> evidence);
}
