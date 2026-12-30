using System.Security.Cryptography;
using System.Text;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed class ContentHashService : IContentHashService
{
    public string CalculateHash(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
    }
}
