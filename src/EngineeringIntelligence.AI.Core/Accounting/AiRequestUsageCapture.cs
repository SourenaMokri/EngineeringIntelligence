namespace EngineeringIntelligence.AI.Core;

// Optional request-local observation of existing physical attempts. The ledger
// remains responsible for budgets and records; no cost is charged a second time.
public sealed class AiRequestUsageCapture : IDisposable
{
    private static readonly AsyncLocal<AiRequestUsageCapture?> Ambient = new();
    private readonly AiRequestUsageCapture? _previous;
    private readonly object _gate = new();
    private readonly List<(string ModelId, int Input, int Output, bool Embedding)> _known = [];
    private int _unknownGeneration;
    private int _unknownEmbedding;
    public static AiRequestUsageCapture? Current => Ambient.Value;
    public AiRequestUsageCapture() { _previous = Ambient.Value; Ambient.Value = this; }
    public void Record(string modelId, int input, int output, bool embedding = false) { lock (_gate) _known.Add((modelId, input, output, embedding)); }
    public void RecordUnknown(bool embedding = false) { lock (_gate) { if (embedding) _unknownEmbedding++; else _unknownGeneration++; } }
    public (int GenerationAttempts, int EmbeddingAttempts, int Input, int Output, int EmbeddingInput, decimal GenerationCost, decimal EmbeddingCost, int Unknown) Snapshot(AiCostCalculator costs)
    {
        lock (_gate)
        {
            var generation = _known.Where(x => !x.Embedding).ToArray();
            var embedding = _known.Where(x => x.Embedding).ToArray();
            return (generation.Length + _unknownGeneration, embedding.Length + _unknownEmbedding,
                generation.Sum(x => x.Input), generation.Sum(x => x.Output), embedding.Sum(x => x.Input),
                generation.Sum(x => costs.Calculate(x.ModelId, x.Input, x.Output)),
                embedding.Sum(x => costs.Calculate(x.ModelId, x.Input, x.Output)), _unknownGeneration + _unknownEmbedding);
        }
    }
    public void Dispose() => Ambient.Value = _previous;
}
