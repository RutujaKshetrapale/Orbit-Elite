using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace Orbit.BuildingBlocks.Correlation;

public static partial class CorrelationIdHeaders
{
    public const string HeaderName = "X-Correlation-ID";
    public const string MetadataKey = "x-correlation-id";
    public const string IdempotencyKeyHeader = "Idempotency-Key";
    public const string AuditStatusHeader = "X-Audit-Status";

    [GeneratedRegex("^[A-Za-z0-9._-]{8,64}$", RegexOptions.Compiled)]
    private static partial Regex ValidCorrelationPattern();

    public static bool TryNormalize(string? candidate, [NotNullWhen(true)] out string? normalized)
    {
        if (!string.IsNullOrWhiteSpace(candidate))
        {
            string trimmed = candidate.Trim();
            if (ValidCorrelationPattern().IsMatch(trimmed))
            {
                normalized = trimmed;
                return true;
            }
        }

        normalized = null;
        return false;
    }

    public static string ResolveOrCreate(string? candidate)
        => TryNormalize(candidate, out string? normalized)
            ? normalized
            : Guid.NewGuid().ToString("D");
}

public interface ICorrelationIdAccessor
{
    string CorrelationId { get; }
}

public sealed class CorrelationIdAccessor : ICorrelationIdAccessor
{
    private static readonly AsyncLocal<string?> CurrentId = new();

    public string CorrelationId => CurrentId.Value ?? Guid.NewGuid().ToString("D");

    public static IDisposable Push(string correlationId)
    {
        string? prior = CurrentId.Value;
        CurrentId.Value = correlationId;
        return new Scope(prior);
    }

    private sealed class Scope(string? prior) : IDisposable
    {
        public void Dispose() => CurrentId.Value = prior;
    }
}
