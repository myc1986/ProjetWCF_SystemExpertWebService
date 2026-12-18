using Expert.Domain;

namespace Expert.Server;

// Demonstration only. Replace with shared durable storage before production.
public sealed class InMemoryQuestionRepository : IQuestionRepository
{
    private readonly object gate = new();
    private readonly Dictionary<Guid, Question> byId = new();
    private readonly Dictionary<string, Guid> byKey = new(StringComparer.Ordinal);

    public Question GetOrAdd(Question proposed)
    {
        lock (gate)
        {
            if (byKey.TryGetValue(proposed.Key, out var existing)) return byId[existing];
            if (!TryAdd(proposed)) throw new InvalidOperationException("question_identity_collision");
            return proposed;
        }
    }

    public bool TryAdd(Question question)
    {
        lock (gate)
        {
            if (byId.ContainsKey(question.Id) || byKey.ContainsKey(question.Key)) return false;
            byKey.Add(question.Key, question.Id);
            byId.Add(question.Id, question);
            return true;
        }
    }

    public Question? Find(Guid id)
    {
        lock (gate) return byId.GetValueOrDefault(id);
    }

    public IReadOnlyList<Question> List(int offset, int limit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        if (limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit));
        lock (gate) return byId.Values.OrderBy(q => q.Id).Skip(offset).Take(limit).ToArray();
    }

    public AnswerResult TryAnswer(Guid id, string answer)
    {
        lock (gate)
        {
            if (!byId.TryGetValue(id, out var question)) return AnswerResult.Missing;
            if (question.State != QuestionState.PendingHuman) return AnswerResult.AlreadyAnswered;
            try { byId[id] = question.WithHumanAnswer(answer); }
            catch (ArgumentException) { return AnswerResult.Invalid; }
            return AnswerResult.Applied;
        }
    }

    public ReviewResult TryReview(Guid id, Guid revision, bool approve, DateTimeOffset now)
    {
        lock (gate)
        {
            if (!byId.TryGetValue(id, out var question)) return ReviewResult.Missing;
            try { byId[id] = approve ? question.Verify(revision, now) : question.Reject(revision); }
            catch (InvalidOperationException) { return ReviewResult.Conflict; }
            catch (ArgumentException) { return ReviewResult.Invalid; }
            return ReviewResult.Applied;
        }
    }
}
