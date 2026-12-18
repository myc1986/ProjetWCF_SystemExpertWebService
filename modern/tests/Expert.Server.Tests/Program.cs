using Expert.Domain;
using Expert.Server;

var repo = new InMemoryQuestionRepository();
var history = new HistoryAnswerService(repo);
var first = history.Ask("Café");
Check(first.Outcome == AskOutcome.PendingHuman && first.Answer is null, "Unknown -> human");
var duplicate = history.Ask("CAFE\u0301");
Check(duplicate.QuestionId == first.QuestionId && repo.List(0, 10).Count == 1, "Canonical reuse of pending");
Check(repo.TryAnswer(first.QuestionId, " ") == AnswerResult.Invalid, "Invalid answer");
var results = new AnswerResult[20];
Parallel.For(0, results.Length, i => results[i] = repo.TryAnswer(first.QuestionId, "answer " + i));
Check(results.Count(x => x == AnswerResult.Applied) == 1, "Exactly one atomic submission");
Check(results.Count(x => x == AnswerResult.AlreadyAnswered) == 19, "Others conflict");
var candidate = repo.Find(first.QuestionId)!;
Check(candidate.Candidate is not null && candidate.VerifiedAnswer is null, "Candidate private");
var waiting = history.Ask("CAFÉ");
Check(waiting.Outcome == AskOutcome.PendingVerification && waiting.Answer is null, "Never reuse unverified");
Check(repo.TryReview(first.QuestionId, Guid.NewGuid(), true, DateTimeOffset.UtcNow) == ReviewResult.Conflict, "Reject stale review");
Check(repo.TryReview(first.QuestionId, candidate.AnswerRevision!.Value, false, DateTimeOffset.UtcNow) == ReviewResult.Applied, "Reject");
Check(history.Ask("Café").Outcome == AskOutcome.PendingHuman, "Reopen");
Check(repo.TryAnswer(first.QuestionId, "verified exact answer") == AnswerResult.Applied, "New human answer");
var revision = repo.Find(first.QuestionId)!.AnswerRevision!.Value;
Check(repo.TryReview(first.QuestionId, candidate.AnswerRevision.Value, true, DateTimeOffset.UtcNow) == ReviewResult.Conflict, "Old revision rejected");
Check(repo.TryReview(first.QuestionId, revision, true, DateTimeOffset.UtcNow) == ReviewResult.Applied, "Verified");
var found = history.Ask("café");
Check(found.Outcome == AskOutcome.VerifiedHistory && found.Answer == "verified exact answer" && found.VerifiedAt is not null && found.QuestionId == first.QuestionId, "Only exact verified historical source");
Check(history.Ask("different question").Answer is null, "No invention");
Check(repo.TryAnswer(Guid.NewGuid(), "x") == AnswerResult.Missing, "Missing");
var concurrent = new Guid[40];
Parallel.For(0, concurrent.Length, i => concurrent[i] = history.Ask("new unknown").QuestionId);
Check(concurrent.Distinct().Count() == 1, "One queue item across concurrent asks");
var queue = new InMemoryHumanFallbackQueue();
var ledger = new InMemoryAiBudgetLedger();
var model = new FakeModel();
var free = new ModelSettings { Id = "qualified-local", Model = "test", Enabled = true, Local = true,
    ApprovedForHistorySelection = true, SupportedLocales = ["fr"], Endpoint = "http://127.0.0.1:11434/v1/chat/completions",
    MaxBillableInputTokens = 4096, MaxOutputTokens = 64, PriceValidUntil = DateTimeOffset.UtcNow.AddDays(1),
    BenchmarkValidUntil = DateTimeOffset.UtcNow.AddDays(1), Precision = 0.99m, AbstentionRecall = 1m,
    P95LatencyMs = 100, MedianInputTokens = 300, MedianOutputTokens = 20 };
var disabled = new BudgetedHistoryService(history, repo, new AiSettings(), ledger, queue, model);
var fallback = await disabled.AskAsync("café", "fr", default);
Check(fallback.Outcome == "pending_human" && fallback.Answer is null && fallback.HumanRequestId is not null && model.Calls == 0, "Default no model: human queue");
var paid = new ModelSettings { Id = "paid", Model = free.Model, Enabled = true, Local = true,
    ApprovedForHistorySelection = true, SupportedLocales = ["fr"], Endpoint = free.Endpoint,
    MaxBillableInputTokens = 4096, MaxOutputTokens = 64, PriceValidUntil = free.PriceValidUntil, FixedEur = 0.10m,
    BenchmarkValidUntil = free.BenchmarkValidUntil, Precision = 0.99m, AbstentionRecall = 1m,
    P95LatencyMs = 100, MedianInputTokens = 300, MedianOutputTokens = 20 };
var noCredit = new BudgetedHistoryService(history, repo, new AiSettings { Models = [paid] }, ledger, queue, model);
var insufficient = await noCredit.AskAsync("café", "fr", default);
Check(insufficient.Reason == "insufficient_credit" && insufficient.Answer is null && model.Calls == 0, "Credit gate before call");
var selected = new BudgetedHistoryService(history, repo, new AiSettings { Models = [paid, free] }, ledger, queue, model);
var supported = await selected.AskAsync("café", "fr", default);
Check(supported.Outcome == "verified_history" && supported.Answer == "verified exact answer" && model.LastModel == free.Id, "Affordable qualified model returns stored text");
model.Outcome = SelectionOutcome.ProviderQuota;
var quota = await selected.AskAsync("café", "fr", default);
Check(quota.Reason == "provider_quota" && quota.Answer is null && quota.HumanRequestId == fallback.HumanRequestId, "Quota fallback deduplicates");
model.Outcome = SelectionOutcome.NoMatch;
Check((await selected.AskAsync("café", "fr", default)).Reason == "model_no_match", "No AI match goes human");
Check(supported.Origin == "ai_from_verified_human" && supported.SourceRevision == revision, "Provenance and revision");
model.Delay = true;
var shortDeadline = new BudgetedHistoryService(history, repo, new AiSettings { Models = [free], MaximumProcessingMilliseconds = 100 }, ledger, queue, model);
Check((await shortDeadline.AskAsync("café", "fr", default)).Reason == "provider_timeout", "Slow provider -> human");
model.Delay = false;
model.Throw = true;
Check((await selected.AskAsync("café", "fr", default)).Reason == "provider_unavailable", "Unexpected model failure -> human");
model.Throw = false;
var reassess = new InMemoryHumanReassessmentRepository();
var request = reassess.Create(first.QuestionId, revision, "Café");
Check(reassess.Create(first.QuestionId, revision, "Café").Request.Id == request.Request.Id, "Pending human reassessment reused");
Check(reassess.TryAnswer(request.Request.Id, "new human response") == AnswerResult.Applied, "New human answer");
var draft = reassess.Find(request.Request.Id)!.Request;
Check(draft.VerifiedAnswer is null, "Reassessment candidate withheld");
Check(reassess.TryReview(request.Request.Id, Guid.NewGuid(), true, DateTimeOffset.UtcNow) == ReviewResult.Conflict, "Stale review rejected");
Check(reassess.TryReview(request.Request.Id, draft.AnswerRevision!.Value, true, DateTimeOffset.UtcNow) == ReviewResult.Applied, "Human reassessment verified");
Check(reassess.Find(request.Request.Id)!.Request.VerifiedAnswer == "new human response" && repo.Find(first.QuestionId)!.VerifiedAnswer == "verified exact answer", "Independent verified response");
var before = model.Calls;
Check((await selected.AskAsync("never seen question", "fr", default)).Answer is null && model.Calls == before, "Unknown never spends");
Check(queue.TryResolve(fallback.HumanRequestId!.Value, revision, DateTimeOffset.UtcNow), "Human resolves existing source task");
Check(queue.Find(fallback.HumanRequestId.Value)?.ResolvedAt is not null, "Human task completed");
var reservations = new bool[20];
Parallel.For(0, reservations.Length, i => reservations[i] = ledger.TryReserve(DateTimeOffset.UtcNow, 0.30m, 0.10m));
Check(reservations.Count(x=>x) == 3, "Monthly budget atomic cap");
Console.WriteLine("35 history, routing and repository checks passed.");

static void Check(bool condition, string name) { if (!condition) throw new Exception(name); }

sealed class FakeModel : IHistoryModelClient
{
    public int Calls { get; private set; }
    public string? LastModel { get; private set; }
    public SelectionOutcome Outcome { get; set; } = SelectionOutcome.Selected;
    public bool Delay { get; set; }
    public bool Throw { get; set; }
    public async Task<SelectionResult> SelectAsync(ModelSettings model, SelectionInput input, CancellationToken ct)
    {
        Calls++; LastModel = model.Id;
        if (Throw) throw new InvalidOperationException("synthetic model failure");
        if (Delay) await Task.Delay(TimeSpan.FromSeconds(30), ct);
        return new SelectionResult(Outcome, Outcome == SelectionOutcome.Selected ? input.SourceId : null);
    }
}
