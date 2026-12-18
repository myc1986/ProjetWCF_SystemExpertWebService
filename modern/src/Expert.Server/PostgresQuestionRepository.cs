using System.Security.Cryptography;
using System.Text;
using Expert.Domain;
using Npgsql;
using NpgsqlTypes;

namespace Expert.Server;

// Durable history adapter. Schema is applied separately; credentials are supplied out of band.
public sealed class PostgresQuestionRepository(NpgsqlDataSource dataSource) : IQuestionRepository
{
    public Question GetOrAdd(Question proposed)
    {
        var existing = FindByKey(proposed.Key);
        if (existing is not null) return existing;
        if (TryAdd(proposed)) return proposed;
        return FindByKey(proposed.Key) ?? throw new InvalidOperationException("question_identity_collision");
    }

    private Question? FindByKey(string key)
    {
        using var c = dataSource.OpenConnection();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, question_text, candidate, revision, verified_at FROM expert_question WHERE key_hash = @key";
        cmd.Parameters.AddWithValue("key", Hash(key));
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;
        var q = Read(reader);
        if (!string.Equals(q.Key, key, StringComparison.Ordinal))
            throw new InvalidOperationException("question_identity_collision");
        return q;
    }

    public bool TryAdd(Question question)
    {
        if (question.State != QuestionState.PendingHuman)
            throw new ArgumentException("only_new_question", nameof(question));
        using var c = dataSource.OpenConnection();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO expert_question(id,key_hash,question_text) VALUES(@id,@key,@text) ON CONFLICT DO NOTHING";
        cmd.Parameters.AddWithValue("id", question.Id);
        cmd.Parameters.AddWithValue("key", Hash(question.Key));
        cmd.Parameters.AddWithValue("text", question.Text);
        return cmd.ExecuteNonQuery() == 1;
    }

    public Question? Find(Guid id)
    {
        using var c = dataSource.OpenConnection();
        return Load(c, null, id, false);
    }

    public IReadOnlyList<Question> List(int offset, int limit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        if (limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit));
        using var c = dataSource.OpenConnection();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, question_text, candidate, revision, verified_at FROM expert_question ORDER BY id LIMIT @limit OFFSET @offset";
        cmd.Parameters.AddWithValue("limit", limit);
        cmd.Parameters.AddWithValue("offset", offset);
        using var reader = cmd.ExecuteReader();
        var result = new List<Question>();
        while (reader.Read()) result.Add(Read(reader));
        return result;
    }

    public AnswerResult TryAnswer(Guid id, string answer)
    {
        using var c = dataSource.OpenConnection();
        using var tx = c.BeginTransaction();
        var q = Load(c, tx, id, true);
        if (q is null) return AnswerResult.Missing;
        if (q.State != QuestionState.PendingHuman) return AnswerResult.AlreadyAnswered;
        Question changed;
        try { changed = q.WithHumanAnswer(answer); }
        catch (ArgumentException) { return AnswerResult.Invalid; }
        Save(c, tx, changed);
        tx.Commit();
        return AnswerResult.Applied;
    }

    public ReviewResult TryReview(Guid id, Guid revision, bool approve, DateTimeOffset now)
    {
        using var c = dataSource.OpenConnection();
        using var tx = c.BeginTransaction();
        var q = Load(c, tx, id, true);
        if (q is null) return ReviewResult.Missing;
        Question changed;
        try { changed = approve ? q.Verify(revision, now) : q.Reject(revision); }
        catch (InvalidOperationException) { return ReviewResult.Conflict; }
        catch (ArgumentException) { return ReviewResult.Invalid; }
        Save(c, tx, changed);
        tx.Commit();
        return ReviewResult.Applied;
    }

    private static Question? Load(NpgsqlConnection c, NpgsqlTransaction? tx, Guid id, bool lockRow)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = lockRow
            ? "SELECT id, question_text, candidate, revision, verified_at FROM expert_question WHERE id = @id FOR UPDATE"
            : "SELECT id, question_text, candidate, revision, verified_at FROM expert_question WHERE id = @id";
        cmd.Parameters.AddWithValue("id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    private static void Save(NpgsqlConnection c, NpgsqlTransaction tx, Question q)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE expert_question SET candidate=@candidate, revision=@rev, verified_at=@verified WHERE id=@id";
        cmd.Parameters.AddWithValue("id", q.Id);
        cmd.Parameters.Add("candidate", NpgsqlDbType.Text).Value = (object?)q.Candidate ?? DBNull.Value;
        cmd.Parameters.Add("rev", NpgsqlDbType.Uuid).Value = (object?)q.AnswerRevision ?? DBNull.Value;
        cmd.Parameters.Add("verified", NpgsqlDbType.TimestampTz).Value = (object?)q.VerifiedAt ?? DBNull.Value;
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("question_update_missing");
    }

    private static Question Read(NpgsqlDataReader reader) => Question.Restore(
        reader.GetGuid(0), reader.GetString(1),
        reader.IsDBNull(2) ? null : reader.GetString(2),
        reader.IsDBNull(3) ? null : reader.GetGuid(3),
        reader.IsDBNull(4) ? null : reader.GetFieldValue<DateTimeOffset>(4));

    private static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));
}
