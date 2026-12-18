using Expert.Domain;

namespace Expert.Server;

public sealed class AiSettings
{
    public decimal MonthlyBudgetEur { get; set; }
    public bool AllowExternal { get; set; }
    public int MaximumProcessingMilliseconds { get; set; } = 5000;
    public RoutingCriteria Criteria { get; set; } = new();
    public ModelSettings[] Models { get; set; } = [];
}

public sealed class ModelSettings
{
    public string Id { get; set; } = "";
    public string Model { get; set; } = "";
    public string Endpoint { get; set; } = "";
    public string CredentialEnvironmentVariable { get; set; } = "";
    public bool Enabled { get; set; }
    public bool Local { get; set; }
    public bool ApprovedForHistorySelection { get; set; }
    public string[] SupportedLocales { get; set; } = [];
    public int MaxBillableInputTokens { get; set; }
    public int MaxOutputTokens { get; set; }
    public decimal InputEurPerMillion { get; set; }
    public decimal OutputEurPerMillion { get; set; }
    public decimal FixedEur { get; set; }
    public DateTimeOffset PriceValidUntil { get; set; }
    public decimal Precision { get; set; }
    public decimal AbstentionRecall { get; set; }
    public int P95LatencyMs { get; set; }
    public int MedianInputTokens { get; set; }
    public int MedianOutputTokens { get; set; }
    public DateTimeOffset BenchmarkValidUntil { get; set; }
    public bool UseMaxTokensCompatibility { get; set; }
    public HistoryModel Policy => new(Id, Enabled, Local, ApprovedForHistorySelection,
        SupportedLocales, MaxBillableInputTokens, MaxOutputTokens, InputEurPerMillion,
        OutputEurPerMillion, FixedEur, PriceValidUntil, new ModelBenchmark(Precision, AbstentionRecall,
            P95LatencyMs, MedianInputTokens, MedianOutputTokens, BenchmarkValidUntil));

    public bool TryEndpoint(out Uri? uri)
    {
        if (!Uri.TryCreate(Endpoint, UriKind.Absolute, out uri) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment) || !uri.AbsolutePath.EndsWith("/chat/completions", StringComparison.Ordinal))
            return false;
        return Local ? uri.IsLoopback && (uri.Scheme is "http" or "https") : uri.Scheme == "https";
    }
}
