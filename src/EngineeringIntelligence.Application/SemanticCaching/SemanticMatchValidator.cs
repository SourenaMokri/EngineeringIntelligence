using System.Text.RegularExpressions;

namespace EngineeringIntelligence.Application;

// Conservative lexical vetoes complement similarity; they do not prove equivalence.
public sealed class SemanticMatchValidator : ISemanticMatchValidator
{
    private static readonly string[][] Groups =
    [
        ["not", "no", "never", "without", "cannot", "can't", "don't", "doesn't", "isn't", "shouldn't", "won't"],
        ["production", "prod", "staging", "stage", "development", "dev", "test", "testing", "qa", "sandbox", "local"],
        ["enable", "disable", "enabled", "disabled"], ["start", "stop", "restart"],
        ["create", "delete", "drop", "remove", "add"], ["increase", "decrease", "reduce"],
        ["allow", "deny", "permit", "block"], ["read", "write"], ["encrypt", "decrypt"],
        ["scale up", "scale down"], ["commit", "rollback"], ["lock", "unlock"], ["install", "uninstall"]
    ];
    public bool IsMatch(string question, string candidate, double similarity, double threshold)
    {
        if (!double.IsFinite(similarity) || similarity < threshold || similarity > 1.000001) return false;
        var a = question.ToLowerInvariant().Replace('’', '\'');
        var b = candidate.ToLowerInvariant().Replace('’', '\'');
        if (!Numbers(a).SetEquals(Numbers(b))) return false;
        foreach (var group in Groups)
        {
            var left = group.Where(x => Has(a, x)).ToHashSet();
            var right = group.Where(x => Has(b, x)).ToHashSet();
            if (!left.SetEquals(right)) return false;
        }
        return true;
    }
    private static HashSet<string> Numbers(string text) => Regex.Matches(text, @"\d+(?:[.:-]\d+)*(?:[a-z]+)?")
        .Select(x => x.Value).ToHashSet(StringComparer.Ordinal);
    private static bool Has(string text, string word) => Regex.IsMatch(text, @"(?<!\w)" + Regex.Escape(word) + @"(?!\w)");
}
