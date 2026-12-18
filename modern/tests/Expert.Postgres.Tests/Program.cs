using Expert.Domain;
using Expert.Server;
using Npgsql;

var connection = Environment.GetEnvironmentVariable("EXPERT_TEST_DATABASE")
    ?? throw new InvalidOperationException("Synthetic isolated test database required.");
var scenario = "synthetic history " + Guid.NewGuid().ToString("N");
Guid id;
using (var dataSource = NpgsqlDataSource.Create(connection))
{
    using var migration = dataSource.CreateCommand(File.ReadAllText("modern/db/001_history.sql"));
    migration.ExecuteNonQuery();
    var repo = new PostgresQuestionRepository(dataSource);
    var history = new HistoryAnswerService(repo);
    var first = history.Ask(scenario);
    id = first.QuestionId;
    Check(first.Outcome == AskOutcome.PendingHuman, "Unknown");
    var ids = new Guid[16];
    Parallel.For(0, ids.Length, i => ids[i] = history.Ask(scenario.ToUpperInvariant()).QuestionId);
    Check(ids.All(x => x == id), "Unique queue record");
    Check(repo.TryAnswer(id, "synthetic verified fact") == AnswerResult.Applied, "Human answer");
    Check(history.Ask(scenario).Answer is null, "Candidate withheld");
    var rev = repo.Find(id)!.AnswerRevision!.Value;
    Check(repo.TryReview(id, Guid.NewGuid(), true, DateTimeOffset.UtcNow) == ReviewResult.Conflict, "Stale validation");
    Check(repo.TryReview(id, rev, true, DateTimeOffset.UtcNow) == ReviewResult.Applied, "Approval");
}
using (var dataSource = NpgsqlDataSource.Create(connection))
{
    var recovered = new HistoryAnswerService(new PostgresQuestionRepository(dataSource)).Ask(scenario);
    Check(recovered.QuestionId == id && recovered.Outcome == AskOutcome.VerifiedHistory, "New process-equivalent datasource restores source");
    Check(recovered.Answer == "synthetic verified fact" && recovered.VerifiedAt is not null, "Exact verified historical answer");
    Check(new HistoryAnswerService(new PostgresQuestionRepository(dataSource)).Ask(scenario + " unrelated").Answer is null, "Unknown withheld");
}
Console.WriteLine("9 durable history checks passed.");

static void Check(bool condition, string name) { if (!condition) throw new Exception(name); }
