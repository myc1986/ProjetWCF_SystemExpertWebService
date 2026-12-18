using Expert.Domain;

namespace Expert.Server;

// Demonstration only. Never use as a production database.
public sealed class InMemoryQuestionRepository : IQuestionRepository
{
    private readonly object gate = new();
    private readonly Dictionary<Guid, Question> byId = new();
    private readonly HashSet<string> keys = new(StringComparer.Ordinal);

    public bool TryAdd(Question question)
    {
        lock (gate)
        {
            if (byId.ContainsKey(question.Id) || !keys.Add(question.Key)) return false;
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
            if (question.Answer is not null) return AnswerResult.AlreadyAnswered;
            try { byId[id] = question.WithAnswer(answer); }
            catch (ArgumentException) { return AnswerResult.Invalid; }
            return AnswerResult.Applied;
        }
    }
}
