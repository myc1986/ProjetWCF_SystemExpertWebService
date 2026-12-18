using Expert.Domain;
using Npgsql;
using NpgsqlTypes;

namespace Expert.Server;

public sealed class InMemoryHumanReassessmentRepository : IHumanReassessmentRepository
{
    private readonly object gate = new();
    private readonly Dictionary<Guid, HumanReassessment> items = new();
    public HumanReassessment Create(Guid sourceId, Guid sourceRevision, string question)
    {
        lock (gate)
        {
            var existing = items.Values.FirstOrDefault(x => x.SourceId == sourceId && x.SourceRevision == sourceRevision && x.Request.State != QuestionState.Verified);
            if (existing is not null) return existing;
            var item = new HumanReassessment(sourceId, sourceRevision, Question.Create(question));
            items.Add(item.Request.Id, item);
            return item;
        }
    }
    public HumanReassessment? Find(Guid id) { lock (gate) return items.GetValueOrDefault(id); }
    public IReadOnlyList<HumanReassessment> Pending(int limit)
    {
        if (limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit));
        lock (gate) return items.Values.Where(x => x.Request.State != QuestionState.Verified).Take(limit).ToArray();
    }
    public AnswerResult TryAnswer(Guid id, string text)
    {
        lock (gate)
        {
            if (!items.TryGetValue(id, out var item)) return AnswerResult.Missing;
            if (item.Request.State != QuestionState.PendingHuman) return AnswerResult.AlreadyAnswered;
            try { items[id] = item with { Request = item.Request.WithHumanAnswer(text) }; }
            catch (ArgumentException) { return AnswerResult.Invalid; }
            return AnswerResult.Applied;
        }
    }
    public ReviewResult TryReview(Guid id, Guid revision, bool approve, DateTimeOffset now)
    {
        lock (gate)
        {
            if (!items.TryGetValue(id, out var item)) return ReviewResult.Missing;
            try { items[id] = item with { Request = approve ? item.Request.Verify(revision, now) : item.Request.Reject(revision) }; }
            catch (InvalidOperationException) { return ReviewResult.Conflict; }
            catch (ArgumentException) { return ReviewResult.Invalid; }
            return ReviewResult.Applied;
        }
    }
}

public sealed class PostgresHumanReassessmentRepository(NpgsqlDataSource data) : IHumanReassessmentRepository
{
    private const string Columns = "source_id,source_revision,id,question_text,candidate,revision,verified_at";
    public HumanReassessment Create(Guid sourceId, Guid sourceRevision, string question)
    {
        var q = Question.Create(question);
        using var cmd = data.CreateCommand("INSERT INTO expert_human_reassessment(source_id,source_revision,id,question_text) VALUES(@source,@sourceRevision,@id,@text) ON CONFLICT (source_id,source_revision) WHERE verified_at IS NULL DO UPDATE SET source_id=EXCLUDED.source_id RETURNING " + Columns);
        cmd.Parameters.AddWithValue("source", sourceId);
        cmd.Parameters.AddWithValue("sourceRevision", sourceRevision);
        cmd.Parameters.AddWithValue("id", q.Id);
        cmd.Parameters.AddWithValue("text", q.Text);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) throw new InvalidOperationException("missing_reassessment");
        return Read(reader);
    }
    public HumanReassessment? Find(Guid id)
    {
        using var c = data.OpenConnection();
        return Load(c, null, id, false);
    }
    public IReadOnlyList<HumanReassessment> Pending(int limit)
    {
        if (limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit));
        using var cmd = data.CreateCommand("SELECT " + Columns + " FROM expert_human_reassessment WHERE verified_at IS NULL ORDER BY created_at,id LIMIT @limit");
        cmd.Parameters.AddWithValue("limit", limit);
        using var reader = cmd.ExecuteReader();
        var result = new List<HumanReassessment>();
        while (reader.Read()) result.Add(Read(reader));
        return result;
    }
    public AnswerResult TryAnswer(Guid id, string text)
    {
        using var c = data.OpenConnection();
        using var tx = c.BeginTransaction();
        var item = Load(c, tx, id, true);
        if (item is null) return AnswerResult.Missing;
        if (item.Request.State != QuestionState.PendingHuman) return AnswerResult.AlreadyAnswered;
        Question changed;
        try { changed = item.Request.WithHumanAnswer(text); }
        catch (ArgumentException) { return AnswerResult.Invalid; }
        Save(c, tx, changed); tx.Commit(); return AnswerResult.Applied;
    }
    public ReviewResult TryReview(Guid id, Guid revision, bool approve, DateTimeOffset now)
    {
        using var c = data.OpenConnection();
        using var tx = c.BeginTransaction();
        var item = Load(c, tx, id, true);
        if (item is null) return ReviewResult.Missing;
        Question changed;
        try { changed = approve ? item.Request.Verify(revision, now) : item.Request.Reject(revision); }
        catch (InvalidOperationException) { return ReviewResult.Conflict; }
        catch (ArgumentException) { return ReviewResult.Invalid; }
        Save(c, tx, changed); tx.Commit(); return ReviewResult.Applied;
    }
    private static HumanReassessment? Load(NpgsqlConnection c, NpgsqlTransaction? tx, Guid id, bool lockRow)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT " + Columns + " FROM expert_human_reassessment WHERE id=@id" + (lockRow ? " FOR UPDATE" : "");
        cmd.Parameters.AddWithValue("id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }
    private static void Save(NpgsqlConnection c, NpgsqlTransaction tx, Question q)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE expert_human_reassessment SET candidate=@candidate,revision=@revision,verified_at=@verified WHERE id=@id";
        cmd.Parameters.AddWithValue("id", q.Id);
        cmd.Parameters.Add("candidate", NpgsqlDbType.Text).Value = (object?)q.Candidate ?? DBNull.Value;
        cmd.Parameters.Add("revision", NpgsqlDbType.Uuid).Value = (object?)q.AnswerRevision ?? DBNull.Value;
        cmd.Parameters.Add("verified", NpgsqlDbType.TimestampTz).Value = (object?)q.VerifiedAt ?? DBNull.Value;
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("reassessment_update_missing");
    }
    private static HumanReassessment Read(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetGuid(1),
        Question.Restore(r.GetGuid(2),r.GetString(3),r.IsDBNull(4)?null:r.GetString(4),r.IsDBNull(5)?null:r.GetGuid(5),r.IsDBNull(6)?null:r.GetFieldValue<DateTimeOffset>(6)));
}
