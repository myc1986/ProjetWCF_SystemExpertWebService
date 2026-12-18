using Expert.Domain;
using Npgsql;

namespace Expert.Server;

public sealed class InMemoryAiBudgetLedger : IAiBudgetLedger
{
    private readonly object gate = new();
    private readonly Dictionary<DateOnly, decimal> reserved = new();
    public bool TryReserve(DateTimeOffset now, decimal monthlyLimitEur, decimal maximumChargeEur)
    {
        if (monthlyLimitEur < 0 || maximumChargeEur < 0 || maximumChargeEur > monthlyLimitEur) return false;
        var utc = now.UtcDateTime;
        var month = new DateOnly(utc.Year, utc.Month, 1);
        lock (gate)
        {
            var total = reserved.GetValueOrDefault(month);
            if (total + maximumChargeEur > monthlyLimitEur) return false;
            reserved[month] = total + maximumChargeEur;
            return true;
        }
    }
}

public sealed class InMemoryHumanFallbackQueue : IHumanFallbackQueue
{
    private readonly object gate = new();
    private readonly Dictionary<Guid, HumanFallbackRequest> requests = new();

    public HumanFallbackRequest GetOrCreate(Guid questionId, string reason, DateTimeOffset now)
    {
        lock (gate)
        {
            var existing = requests.Values.FirstOrDefault(x => x.QuestionId == questionId && x.ResolvedAt is null);
            if (existing is not null) return existing;
            var task = new HumanFallbackRequest(Guid.NewGuid(), questionId, reason, now, null, null);
            requests.Add(task.Id, task);
            return task;
        }
    }

    public HumanFallbackRequest? Find(Guid requestId) { lock (gate) return requests.GetValueOrDefault(requestId); }

    public IReadOnlyList<HumanFallbackRequest> Pending(int limit)
    {
        if (limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit));
        lock (gate) return requests.Values.Where(t => t.ResolvedAt is null).OrderBy(t => t.CreatedAt).Take(limit).ToArray();
    }

    public bool TryResolveOriginalQuestion(Guid questionId, Guid verifiedRevision, DateTimeOffset now)
    {
        lock (gate)
        {
            var item = requests.Values.FirstOrDefault(x => x.QuestionId == questionId &&
                x.ResolvedAt is null && x.Reason == "no_verified_source");
            return item is not null && TryResolve(item.Id, verifiedRevision, now);
        }
    }

    public bool TryResolve(Guid requestId, Guid verifiedRevision, DateTimeOffset now)
    {
        if (verifiedRevision == Guid.Empty) return false;
        lock (gate)
        {
            if (!requests.TryGetValue(requestId, out var item) || item.ResolvedAt is not null) return false;
            requests[requestId] = item with { VerifiedRevision = verifiedRevision, ResolvedAt = now };
            return true;
        }
    }
}

public sealed class PostgresAiBudgetLedger(NpgsqlDataSource dataSource) : IAiBudgetLedger
{
    public bool TryReserve(DateTimeOffset now, decimal monthlyLimitEur, decimal maximumChargeEur)
    {
        if (monthlyLimitEur < 0 || maximumChargeEur < 0 || maximumChargeEur > monthlyLimitEur) return false;
        var utc = now.UtcDateTime;
        using var cmd = dataSource.CreateCommand("""
            INSERT INTO expert_ai_budget(month_start, reserved_eur) VALUES(@month,@charge)
            ON CONFLICT (month_start) DO UPDATE SET reserved_eur=expert_ai_budget.reserved_eur+EXCLUDED.reserved_eur
            WHERE expert_ai_budget.reserved_eur+EXCLUDED.reserved_eur<=@limit RETURNING reserved_eur
            """);
        cmd.Parameters.AddWithValue("month", new DateOnly(utc.Year, utc.Month, 1));
        cmd.Parameters.AddWithValue("charge", maximumChargeEur);
        cmd.Parameters.AddWithValue("limit", monthlyLimitEur);
        return cmd.ExecuteScalar() is not null;
    }
}

public sealed class PostgresHumanFallbackQueue(NpgsqlDataSource dataSource) : IHumanFallbackQueue
{
    public HumanFallbackRequest GetOrCreate(Guid questionId, string reason, DateTimeOffset now)
    {
        using var cmd = dataSource.CreateCommand("""
            INSERT INTO expert_human_fallback(id,question_id,reason,created_at) VALUES(@id,@question,@reason,@created)
            ON CONFLICT (question_id) WHERE resolved_at IS NULL DO UPDATE SET question_id=EXCLUDED.question_id
            RETURNING id,question_id,reason,created_at,resolved_at,verified_revision
            """);
        cmd.Parameters.AddWithValue("id", Guid.NewGuid());
        cmd.Parameters.AddWithValue("question", questionId);
        cmd.Parameters.AddWithValue("reason", reason);
        cmd.Parameters.AddWithValue("created", now.ToUniversalTime());
        using var r = cmd.ExecuteReader();
        if (!r.Read()) throw new InvalidOperationException("missing_fallback");
        return Read(r);
    }

    public HumanFallbackRequest? Find(Guid requestId)
    {
        using var cmd = dataSource.CreateCommand("SELECT id,question_id,reason,created_at,resolved_at,verified_revision FROM expert_human_fallback WHERE id=@id");
        cmd.Parameters.AddWithValue("id", requestId);
        using var r = cmd.ExecuteReader();
        return r.Read() ? Read(r) : null;
    }

    public IReadOnlyList<HumanFallbackRequest> Pending(int limit)
    {
        if (limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit));
        using var cmd = dataSource.CreateCommand("SELECT id,question_id,reason,created_at,resolved_at,verified_revision FROM expert_human_fallback WHERE resolved_at IS NULL ORDER BY created_at,id LIMIT @limit");
        cmd.Parameters.AddWithValue("limit", limit);
        using var r = cmd.ExecuteReader();
        var result = new List<HumanFallbackRequest>();
        while (r.Read()) result.Add(Read(r));
        return result;
    }

    public bool TryResolve(Guid requestId, Guid verifiedRevision, DateTimeOffset now)
    {
        if (verifiedRevision == Guid.Empty) return false;
        using var cmd = dataSource.CreateCommand("UPDATE expert_human_fallback SET resolved_at=@now,verified_revision=@revision WHERE id=@id AND resolved_at IS NULL");
        cmd.Parameters.AddWithValue("id", requestId);
        cmd.Parameters.AddWithValue("revision", verifiedRevision);
        cmd.Parameters.AddWithValue("now", now.ToUniversalTime());
        return cmd.ExecuteNonQuery() == 1;
    }

    public bool TryResolveOriginalQuestion(Guid questionId, Guid verifiedRevision, DateTimeOffset now)
    {
        if (verifiedRevision == Guid.Empty) return false;
        using var cmd = dataSource.CreateCommand("UPDATE expert_human_fallback SET resolved_at=@now,verified_revision=@revision WHERE question_id=@question AND resolved_at IS NULL AND reason='no_verified_source'");
        cmd.Parameters.AddWithValue("question", questionId);
        cmd.Parameters.AddWithValue("revision", verifiedRevision);
        cmd.Parameters.AddWithValue("now", now.ToUniversalTime());
        return cmd.ExecuteNonQuery() == 1;
    }

    private static HumanFallbackRequest Read(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetGuid(1), r.GetString(2),
        r.GetFieldValue<DateTimeOffset>(3), r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4),
        r.IsDBNull(5) ? null : r.GetGuid(5));
}
