using Expert.Domain;
using Expert.Server;
using Npgsql;

var connection = Environment.GetEnvironmentVariable("EXPERT_TEST_DATABASE")
    ?? throw new InvalidOperationException("Synthetic isolated test database required.");
var scenario = "synthetic history " + Guid.NewGuid().ToString("N");
Guid id;
Guid reassessmentId;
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
    var queue = new PostgresHumanFallbackQueue(dataSource);
    var task = queue.GetOrCreate(id, "insufficient_credit", DateTimeOffset.UtcNow);
    Check(queue.GetOrCreate(id, "provider_quota", DateTimeOffset.UtcNow).Id == task.Id, "Durable pending deduplication");
    var reassess = new PostgresHumanReassessmentRepository(dataSource);
    var request = reassess.Create(id, rev, scenario);
    reassessmentId = request.Request.Id;
    Check(reassess.Create(id, rev, scenario).Request.Id == reassessmentId, "Durable reassessment deduplication");
    Check(reassess.TryAnswer(reassessmentId, "synthetic alternative human answer") == AnswerResult.Applied, "Human reassessment candidate");
    var budget = new PostgresAiBudgetLedger(dataSource);
    var month = new DateTimeOffset(2040, 1, 1, 0, 0, 0, TimeSpan.Zero);
    var reservations = new bool[16];
    Parallel.For(0, reservations.Length, i => reservations[i] = budget.TryReserve(month, 0.3m, 0.1m));
    Check(reservations.Count(x => x) == 3, "Durable atomic budget");
}
using (var dataSource = NpgsqlDataSource.Create(connection))
{
    var recovered = new HistoryAnswerService(new PostgresQuestionRepository(dataSource)).Ask(scenario);
    Check(recovered.QuestionId == id && recovered.Outcome == AskOutcome.VerifiedHistory, "New process-equivalent datasource restores source");
    Check(recovered.Answer == "synthetic verified fact" && recovered.VerifiedAt is not null, "Exact verified historical answer");
    var queue = new PostgresHumanFallbackQueue(dataSource);
    var task = queue.Pending(100).Single(x => x.QuestionId == id);
    var q = new PostgresQuestionRepository(dataSource).Find(id)!;
    var reassess = new PostgresHumanReassessmentRepository(dataSource);
    var request = reassess.Find(reassessmentId)!;
    Check(request.Request.VerifiedAnswer is null && request.Request.Candidate == "synthetic alternative human answer", "Pending candidate survives reopen and stays private");
    Check(reassess.TryReview(reassessmentId, Guid.NewGuid(), true, DateTimeOffset.UtcNow) == ReviewResult.Conflict, "Stale reassessment revision");
    Check(reassess.TryReview(reassessmentId, request.Request.AnswerRevision!.Value, true, DateTimeOffset.UtcNow) == ReviewResult.Applied, "Independent human review");
    Check(reassess.Find(reassessmentId)!.Request.VerifiedAnswer == "synthetic alternative human answer", "New human response stored");
    Check(queue.TryResolve(task.Id, q.AnswerRevision!.Value, DateTimeOffset.UtcNow), "Fallback survives datasource reopen and resolves");
    Check(new PostgresAiBudgetLedger(dataSource).TryReserve(new DateTimeOffset(2040, 1, 1, 0, 0, 0, TimeSpan.Zero), 0.3m, 0.1m) == false, "Budget survives datasource reopen");
    Check(new HistoryAnswerService(new PostgresQuestionRepository(dataSource)).Ask(scenario + " unrelated").Answer is null, "Unknown withheld");
}
Console.WriteLine("19 durable history, budget and reassessment checks passed.");

static void Check(bool condition, string name) { if (!condition) throw new Exception(name); }
